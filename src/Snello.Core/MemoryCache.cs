using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.TaskScheduler;

namespace Snello.Core;

public enum PurgeMode { Delicate, Full }

/// <summary>Stato della RAM e svuotamento della cache (liste di memoria del kernel). Serve l'amministratore per svuotare.</summary>
public static class MemoryCache
{
    const int SystemMemoryListInformation = 80;
    const int MemoryFlushModifiedList = 3;
    const int MemoryPurgeStandbyList = 4;
    const int MemoryPurgeLowPriorityStandbyList = 5;
    const int SeProfileSingleProcessPrivilege = 13;

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryListInfo
    {
        public nuint ZeroPageCount, FreePageCount, ModifiedPageCount, ModifiedNoWritePageCount, BadPageCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public nuint[] PageCountByPriority;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public nuint[] RepurposedPagesByPriority;
        public nuint ModifiedPageCountPageFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    sealed class MemStatus
    {
        public uint dwLength = 64; public uint dwMemoryLoad; public ulong ullTotalPhys; public ulong ullAvailPhys;
        public ulong ullTotalPageFile; public ulong ullAvailPageFile; public ulong ullTotalVirtual; public ulong ullAvailVirtual; public ulong ullAvailExtendedVirtual;
    }

    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr info, int len, out int retLen);
    [DllImport("ntdll.dll")] static extern int NtSetSystemInformation(int cls, ref int info, int len);
    [DllImport("ntdll.dll")] static extern int RtlAdjustPrivilege(int privilege, bool enable, bool currentThread, out bool wasEnabled);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MemStatus m);

    /// <summary>Fotografia della memoria, in byte.</summary>
    public sealed record Stats(long Total, long InUse, long Compressed, long Standby, long StandbyLow, long Modified, long Free, long Available)
    {
        public double FreePercent => Total == 0 ? 0 : 100.0 * Available / Total;
    }

    public static Stats Read()
    {
        var ms = new MemStatus(); GlobalMemoryStatusEx(ms);
        long page = Environment.SystemPageSize;
        long standby = 0, low = 0, modified = 0, free = 0;
        var size = Marshal.SizeOf<MemoryListInfo>();
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (NtQuerySystemInformation(SystemMemoryListInformation, buf, size, out _) == 0)
            {
                var i = Marshal.PtrToStructure<MemoryListInfo>(buf);
                for (int p = 0; p < 8; p++)
                {
                    var b = (long)i.PageCountByPriority[p] * page;
                    standby += b;
                    if (p <= 4) low += b; // priorità 0-4: file vecchi o letti una volta sola
                }
                modified = ((long)i.ModifiedPageCount + (long)i.ModifiedNoWritePageCount) * page;
                free = ((long)i.FreePageCount + (long)i.ZeroPageCount) * page;
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        long compressed = 0;
        try { foreach (var p in Process.GetProcessesByName("Memory Compression")) { compressed += p.WorkingSet64; p.Dispose(); } } catch { }
        var total = (long)ms.ullTotalPhys;
        var inUse = Math.Max(0, total - (long)ms.ullAvailPhys - modified);
        return new(total, inUse, compressed, standby, low, modified, free, (long)ms.ullAvailPhys);
    }

    public static long StandbyBytes() => Read().Standby;

    static void Command(int cmd)
    {
        if (RtlAdjustPrivilege(SeProfileSingleProcessPrivilege, true, false, out _) != 0)
            throw new Win32Exception("Serve avviare Snello come amministratore per svuotare la memoria.");
        var r = NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int));
        if (r != 0) throw new Win32Exception(L.F("Windows ha rifiutato l'operazione (codice 0x{0:X8}).", r));
    }

    /// <summary>Svuota la cache. Delicato = solo la cache a bassa priorità. Restituisce i byte liberati.</summary>
    public static long Purge(PurgeMode mode = PurgeMode.Full, string reason = "manuale")
    {
        var before = Read();
        Command(mode == PurgeMode.Delicate ? MemoryPurgeLowPriorityStandbyList : MemoryPurgeStandbyList);
        var after = Read();
        var freed = Math.Max(0, before.Standby - after.Standby);
        History.Add(mode, freed, reason);
        Log.Info($"Cache RAM ({(mode == PurgeMode.Delicate ? "delicato" : "completo")}, {reason}): {Sys.FormatSize(before.Standby)} → {Sys.FormatSize(after.Standby)}");
        return freed;
    }

    /// <summary>Scrive su disco la memoria "modificata" (dati in attesa di scrittura).</summary>
    public static long FlushModified()
    {
        var before = Read().Modified;
        Command(MemoryFlushModifiedList);
        var freed = Math.Max(0, before - Read().Modified);
        Log.Info($"Memoria modificata scritta su disco: {Sys.FormatSize(freed)}");
        return freed;
    }

    /// <summary>Ultimi svuotamenti (per la pagina Memoria).</summary>
    public static class History
    {
        static string FilePath => Path.Combine(Log.Dir, "memoria.log");
        public static void Add(PurgeMode mode, long freed, string reason)
        {
            try
            {
                Directory.CreateDirectory(Log.Dir);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{(mode == PurgeMode.Delicate ? "delicato" : "completo")}\t{freed}\t{reason}{Environment.NewLine}");
                var lines = File.ReadAllLines(FilePath);
                if (lines.Length > 500) File.WriteAllLines(FilePath, lines[^300..]);
            }
            catch { }
        }
        public static List<(DateTime when, string mode, long freed, string reason)> Last(int n)
        {
            var res = new List<(DateTime, string, long, string)>();
            try
            {
                if (!File.Exists(FilePath)) return res;
                foreach (var l in File.ReadAllLines(FilePath).Reverse().Take(n))
                {
                    var p = l.Split('\t');
                    if (p.Length >= 4 && DateTime.TryParse(p[0], out var d) && long.TryParse(p[2], out var f)) res.Add((d, p[1], f, p[3]));
                }
            }
            catch { }
            return res;
        }
    }
}

/// <summary>Svuotamento automatico: un'attività di Windows controlla ogni N minuti e svuota solo se serve.</summary>
public sealed class MemorySettings
{
    public bool Enabled { get; set; }
    public int IntervalMinutes { get; set; } = 10;
    public bool UseCacheLimit { get; set; } = true;
    public double CacheLimitGb { get; set; } = 1;
    public bool UseFreeLimit { get; set; }
    public int FreeLimitPercent { get; set; } = 15;
    public PurgeMode Mode { get; set; } = PurgeMode.Delicate;
    public bool OnlyWhenIdle { get; set; } = true;

    public const string TaskPath = @"\Snello\Gestione memoria";
    static string FilePath => Path.Combine(Log.Dir, "memoria.json");

    public static MemorySettings Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<MemorySettings>(File.ReadAllText(FilePath)) ?? new(); } catch { }
        return new();
    }

    /// <summary>Salva e crea/aggiorna/elimina l'attività pianificata.</summary>
    public void Save(string cliPath)
    {
        Directory.CreateDirectory(Log.Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        var ts = TaskService.Instance;
        if (!Enabled) { ts.RootFolder.DeleteTask(TaskPath.TrimStart('\\'), false); Log.Info("Svuotamento automatico della RAM spento"); return; }

        var td = ts.NewTask();
        td.RegistrationInfo.Description = "Snello: controlla la RAM in cache e la svuota secondo le impostazioni della pagina Memoria.";
        td.Principal.UserId = "SYSTEM";
        td.Principal.LogonType = TaskLogonType.ServiceAccount;
        td.Principal.RunLevel = TaskRunLevel.Highest;
        td.Settings.MultipleInstances = TaskInstancesPolicy.IgnoreNew;
        td.Settings.DisallowStartIfOnBatteries = false;
        td.Settings.StopIfGoingOnBatteries = false;
        td.Settings.ExecutionTimeLimit = TimeSpan.FromMinutes(2);
        td.Settings.Priority = System.Diagnostics.ProcessPriorityClass.BelowNormal;
        td.Settings.StartWhenAvailable = false;
        if (OnlyWhenIdle)
        {
            td.Settings.RunOnlyIfIdle = true;
            td.Settings.IdleSettings.IdleDuration = TimeSpan.FromMinutes(5);
            td.Settings.IdleSettings.WaitTimeout = TimeSpan.FromMinutes(1);
            td.Settings.IdleSettings.StopOnIdleEnd = false;
        }
        var trig = new TimeTrigger(DateTime.Today.AddMinutes(1));
        trig.Repetition.Interval = TimeSpan.FromMinutes(Math.Clamp(IntervalMinutes, 1, 1440));
        trig.Repetition.Duration = TimeSpan.Zero; // per sempre
        td.Triggers.Add(trig);
        td.Actions.Add(new ExecAction(cliPath, "ram auto", Path.GetDirectoryName(cliPath)));
        ts.RootFolder.RegisterTaskDefinition(TaskPath.TrimStart('\\'), td);
        Log.Info($"Svuotamento automatico della RAM: ogni {IntervalMinutes} min, {Describe()}");
    }

    public string Describe()
    {
        var cond = new List<string>();
        if (UseCacheLimit) cond.Add(L.F("cache oltre {0:0.##} GB", CacheLimitGb));
        if (UseFreeLimit) cond.Add(L.F("RAM libera sotto il {0}%", FreeLimitPercent));
        return (cond.Count == 0 ? L.T("nessuna condizione") : string.Join(L.T(" oppure "), cond))
               + L.F(", modalità {0}", L.T(Mode == PurgeMode.Delicate ? "delicata" : "completa")) + (OnlyWhenIdle ? L.T(", solo a PC inattivo") : "");
    }

    /// <summary>Eseguito dall'attività: controlla le condizioni e svuota se serve.</summary>
    public static string RunAuto()
    {
        var s = Load();
        if (!s.Enabled) return "spento";
        var st = MemoryCache.Read();
        string? why = null;
        if (s.UseCacheLimit && st.Standby > s.CacheLimitGb * 1073741824) why = $"cache {Sys.FormatSize(st.Standby)} > {s.CacheLimitGb:0.##} GB";
        else if (s.UseFreeLimit && st.FreePercent < s.FreeLimitPercent) why = $"RAM libera {st.FreePercent:0}% < {s.FreeLimitPercent}%";
        if (why is null) return $"niente da fare (cache {Sys.FormatSize(st.Standby)}, libera {st.FreePercent:0}%)";
        var freed = MemoryCache.Purge(s.Mode, "automatico: " + why);
        return $"svuotato {Sys.FormatSize(freed)} ({why})";
    }
}
