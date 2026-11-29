using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;
using TS = Microsoft.Win32.TaskScheduler;

namespace Snello.Core;

/// <summary>Disinstallatore con ricerca dei residui (sostituisce Bulk Crap Uninstaller / DeepPurge).</summary>
public static class Uninstaller
{
    static readonly (RegistryHive hive, string sub)[] UninstallRoots =
    [
        (RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
        (RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
        (RegistryHive.CurrentUser, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
    ];

    static readonly Regex GuidRx = new(@"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}", RegexOptions.Compiled);

    // =====================================================================
    // ELENCO
    // =====================================================================

    public static List<InstalledApp> List(bool includeStoreApps = true, bool includeSystemComponents = false)
    {
        var sw = Stopwatch.StartNew();
        var raw = new List<InstalledApp>();
        foreach (var (hive, sub) in UninstallRoots)
        {
            try
            {
                using var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var root = b.OpenSubKey(sub);
                if (root is null) continue;
                foreach (var name in root.GetSubKeyNames())
                {
                    try
                    {
                        using var k = root.OpenSubKey(name);
                        if (k is null) continue;
                        var app = ReadEntry(k, RegX.Join(root, name), name, includeSystemComponents);
                        if (app is not null) raw.Add(app);
                    }
                    catch (Exception ex) { Log.Warn($"Uninstall: voce illeggibile {sub}\\{name}: {ex.Message}"); }
                }
            }
            catch (Exception ex) { Log.Warn($"Uninstall: impossibile leggere {hive}\\{sub}: {ex.Message}"); }
        }

        var list = MergeDuplicates(raw);

        // dimensione dalla cartella quando EstimatedSize manca (con limiti di tempo)
        var global = Stopwatch.StartNew();
        Parallel.ForEach(list.Where(a => a.SizeBytes == 0 && !string.IsNullOrEmpty(a.InstallLocation)),
            new ParallelOptions { MaxDegreeOfParallelism = 4 }, a =>
            {
                if (global.Elapsed > TimeSpan.FromSeconds(6)) return;
                if (PathX.State(a.InstallLocation) != PathState.Exists || PathX.IsProtectedFsPath(a.InstallLocation!)) return;
                a.SizeBytes = PathX.FolderSize(a.InstallLocation!, 20_000, TimeSpan.FromMilliseconds(600), out _);
            });

        if (includeStoreApps)
        {
            try { list.AddRange(ListStoreApps(includeSystemComponents)); }
            catch (Exception ex) { Log.Warn("Elenco app dello Store non disponibile: " + ex.Message); }
        }

        list.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase));
        Log.Info($"Uninstaller.List: {list.Count} programmi ({list.Count(a => a.IsStoreApp)} dallo Store) in {sw.ElapsedMilliseconds} ms");
        return list;
    }

    static InstalledApp? ReadEntry(RegistryKey k, string fullKey, string keyName, bool includeSystem)
    {
        var name = RegX.GetString(k, "DisplayName")?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        if (!string.IsNullOrEmpty(RegX.GetString(k, "ParentKeyName"))) return null; // aggiornamenti/patch (KB...)
        var rt = RegX.GetString(k, "ReleaseType") ?? "";
        if (rt.Contains("Update", StringComparison.OrdinalIgnoreCase) || rt.Contains("Hotfix", StringComparison.OrdinalIgnoreCase)) return null;
        if (Regex.IsMatch(keyName, @"^KB\d{6,}$", RegexOptions.IgnoreCase)) return null;

        bool sysComp = RegX.GetInt(k, "SystemComponent") == 1;
        if (sysComp && !includeSystem) return null;

        var us = RegX.GetString(k, "UninstallString")?.Trim();
        var qus = RegX.GetString(k, "QuietUninstallString")?.Trim();
        bool msiFlag = RegX.GetInt(k, "WindowsInstaller") == 1;
        if (string.IsNullOrEmpty(us) && !msiFlag) return null; // come "App installate": senza comando di rimozione non compare

        var app = new InstalledApp
        {
            Id = fullKey,
            RegistryKey = fullKey,
            Name = name,
            Publisher = NullIfEmpty(RegX.GetString(k, "Publisher")?.Trim()),
            Version = NullIfEmpty(RegX.GetString(k, "DisplayVersion")?.Trim()),
            UninstallString = NullIfEmpty(us),
            QuietUninstallString = NullIfEmpty(qus),
            IsSystemComponent = sysComp,
        };

        var loc = RegX.GetString(k, "InstallLocation");
        if (!string.IsNullOrWhiteSpace(loc))
        {
            var p = PathX.CleanPath(loc.Trim().Trim('"'));
            if (p is not null) app.InstallLocation = p.TrimEnd('\\');
        }

        var icon = PathX.CleanPath(RegX.GetString(k, "DisplayIcon"));
        if (icon is not null && PathX.State(icon) == PathState.Exists) app.IconPath = icon;

        var d = RegX.GetString(k, "InstallDate");
        if (d is not null && DateTime.TryParseExact(d.Trim(), "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var dt)) app.InstallDate = dt;

        var est = RegX.GetInt(k, "EstimatedSize");
        if (est is > 0) app.SizeBytes = (long)est.Value * 1024;

        // MSI?
        bool usIsMsi = us is not null && us.Contains("msiexec", StringComparison.OrdinalIgnoreCase);
        if (msiFlag || usIsMsi)
        {
            var g = GuidRx.Match(keyName);
            if (!g.Success && us is not null) g = GuidRx.Match(us);
            if (g.Success) { app.IsMsi = true; app.MsiProductCode = g.Value.ToUpperInvariant(); }
        }
        return app;
    }

    static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    static List<InstalledApp> MergeDuplicates(List<InstalledApp> raw)
    {
        var res = new List<InstalledApp>();
        foreach (var g in raw.GroupBy(a => Norm(a.Name) + "|" + Norm(a.Version) + "|" + Norm(a.Publisher)))
        {
            // preferisci la voce con più informazioni (comando silenzioso, cartella, dimensione)
            var ordered = g.OrderByDescending(a => (a.QuietUninstallString is null ? 0 : 4) + (a.InstallLocation is null ? 0 : 2) + (a.SizeBytes > 0 ? 1 : 0)).ToList();
            var main = ordered[0];
            foreach (var o in ordered.Skip(1))
            {
                main.MergedKeys.Add(o.RegistryKey!);
                main.InstallLocation ??= o.InstallLocation;
                main.IconPath ??= o.IconPath;
                main.InstallDate ??= o.InstallDate;
                main.QuietUninstallString ??= o.QuietUninstallString;
                main.UninstallString ??= o.UninstallString;
                if (main.SizeBytes == 0) main.SizeBytes = o.SizeBytes;
                main.IsSystemComponent &= o.IsSystemComponent;
            }
            res.Add(main);
        }
        return res;
    }

    // ---------------- app dello Store ----------------

    sealed class AppxRow
    {
        public string? N { get; set; }
        public string? F { get; set; }
        public string? V { get; set; }
        public string? L { get; set; }
        public string? S { get; set; }
        public bool R { get; set; }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);

    static List<InstalledApp> ListStoreApps(bool includeSystem)
    {
        var r = Sys.Ps(@"
$l = @(Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.IsResourcePackage } | ForEach-Object {
  [pscustomobject]@{ N=$_.Name; F=$_.PackageFullName; V=[string]$_.Version; L=$_.InstallLocation; S=[string]$_.SignatureKind; R=($_.NonRemovable -eq $true) } })
ConvertTo-Json -InputObject $l -Compress", 120_000);
        if (!r.Ok) throw new InvalidOperationException(r.Err.Trim());
        var json = r.Out.Trim();
        if (json.Length == 0) return [];
        var rows = JsonSerializer.Deserialize<List<AppxRow>>(json) ?? [];
        var res = new List<InstalledApp>();
        foreach (var row in rows)
        {
            if (row.F is null || row.N is null) continue;
            if (row.R) continue; // non rimovibile
            bool system = string.Equals(row.S, "System", StringComparison.OrdinalIgnoreCase);
            if (system && !includeSystem) continue;

            string? display = null, pubDisplay = null, logo = null;
            bool hasApp = false;
            try
            {
                var mf = row.L is null ? null : Path.Combine(row.L, "AppxManifest.xml");
                if (mf is not null && File.Exists(mf))
                {
                    var x = XDocument.Load(mf);
                    var props = x.Descendants().FirstOrDefault(e => e.Name.LocalName == "Properties");
                    display = props?.Elements().FirstOrDefault(e => e.Name.LocalName == "DisplayName")?.Value;
                    pubDisplay = props?.Elements().FirstOrDefault(e => e.Name.LocalName == "PublisherDisplayName")?.Value;
                    logo = props?.Elements().FirstOrDefault(e => e.Name.LocalName == "Logo")?.Value;
                    hasApp = x.Descendants().Any(e => e.Name.LocalName == "Application");
                    // pacchetti "sparse" (identità per i menu di programmi desktop, es. Notepad++, WinRAR): non sono app vere
                    if (!includeSystem && props?.Elements().Any(e => e.Name.LocalName == "AllowExternalContent" && e.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)) == true)
                        continue;
                }
                else hasApp = true;
            }
            catch { hasApp = true; }
            if (!hasApp) continue; // pacchetti di servizio senza applicazioni (estensioni, componenti)

            display = ResolveRes(display, row.N, row.F) ?? row.N;
            pubDisplay = ResolveRes(pubDisplay, row.N, row.F);
            res.Add(new InstalledApp
            {
                Id = "appx:" + row.F,
                Name = display,
                Publisher = pubDisplay,
                Version = row.V,
                InstallLocation = row.L,
                IsStoreApp = true,
                PackageFullName = row.F,
                IsSystemComponent = system,
                IconPath = ResolveLogo(row.L, logo),
            });
        }

        var global = Stopwatch.StartNew();
        Parallel.ForEach(res, new ParallelOptions { MaxDegreeOfParallelism = 4 }, a =>
        {
            if (global.Elapsed > TimeSpan.FromSeconds(6) || a.InstallLocation is null) return;
            a.SizeBytes = PathX.FolderSize(a.InstallLocation, 20_000, TimeSpan.FromMilliseconds(500), out _);
        });
        return res;
    }

    static string? ResolveRes(string? value, string pkgName, string fullName)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!value.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return value;
        var key = value["ms-resource:".Length..];
        var candidates = new List<string>();
        if (key.StartsWith("//")) candidates.Add("ms-resource:" + key);
        else
        {
            key = key.TrimStart('/');
            if (key.Contains('/')) candidates.Add($"ms-resource://{pkgName}/{key}");
            candidates.Add($"ms-resource://{pkgName}/resources/{key}");
            candidates.Add($"ms-resource://{pkgName}/{key}");
            candidates.Add($"ms-resource:///resources/{key}");
        }
        foreach (var c in candidates)
        {
            var sb = new StringBuilder(1024);
            try
            {
                if (SHLoadIndirectString($"@{{{fullName}? {c}}}", sb, sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0 && !sb.ToString().StartsWith("ms-resource:"))
                    return sb.ToString();
            }
            catch { }
        }
        return null;
    }

    static string? ResolveLogo(string? dir, string? logo)
    {
        if (dir is null || string.IsNullOrEmpty(logo)) return null;
        try
        {
            var p = Path.Combine(dir, logo);
            if (File.Exists(p)) return p;
            var d = Path.GetDirectoryName(p)!;
            if (!Directory.Exists(d)) return null;
            var stem = Path.GetFileNameWithoutExtension(p);
            var ext = Path.GetExtension(p);
            var files = Directory.GetFiles(d, stem + ".*" + ext);
            return files.FirstOrDefault(f => f.Contains("scale-100", StringComparison.OrdinalIgnoreCase))
                ?? files.FirstOrDefault(f => f.Contains("scale-200", StringComparison.OrdinalIgnoreCase))
                ?? files.FirstOrDefault();
        }
        catch { return null; }
    }

    // =====================================================================
    // DISINSTALLAZIONE
    // =====================================================================

    public static UninstallResult Uninstall(InstalledApp app, bool quiet)
    {
        Log.Info($"Disinstallazione di \"{app.Name}\" (silenziosa={quiet})");
        try
        {
            var r = app.IsStoreApp ? UninstallStore(app) : UninstallWin32(app, quiet);
            if (r.Success) Log.Info($"Disinstallato \"{app.Name}\": {r.Message}");
            else Log.Warn($"Disinstallazione di \"{app.Name}\" non riuscita: exit={r.ExitCode} {r.Message}");
            return r;
        }
        catch (Exception ex)
        {
            Log.Error($"Disinstallazione di \"{app.Name}\": {ex}");
            return new UninstallResult(false, -1, L.T("Errore: ") + ex.Message);
        }
    }

    static UninstallResult UninstallStore(InstalledApp app)
    {
        if (string.IsNullOrEmpty(app.PackageFullName)) return new(false, -1, "Pacchetto dello Store sconosciuto.");
        var pfn = app.PackageFullName.Replace("'", "''");
        var r = Sys.Ps($"Remove-AppxPackage -Package '{pfn}'; 'ok'", 600_000);
        if (!r.Ok) return new(false, r.ExitCode, L.T("Rimozione dell'app non riuscita: ") + FirstLine(r.Err));
        var chk = Sys.Ps($"@(Get-AppxPackage | Where-Object {{ $_.PackageFullName -eq '{pfn}' }}).Count");
        bool gone = chk.Ok && chk.Out.Trim() == "0";
        return gone ? new(true, 0, "App rimossa.") : new(false, 0, "Il comando è terminato ma l'app risulta ancora installata.");
    }

    static string FirstLine(string s) => s.Trim().Split('\n').FirstOrDefault()?.Trim() ?? "";

    static UninstallResult UninstallWin32(InstalledApp app, bool quiet)
    {
        string exe, args;
        bool usedSilent = false;
        if (app.IsMsi && app.MsiProductCode is not null)
        {
            exe = Path.Combine(Sys.System32, "msiexec.exe");
            if (!quiet) args = $"/x {app.MsiProductCode}";
            else
            {
                usedSilent = true;
                // /qn non può chiedere l'elevazione: se non siamo admin e l'MSI è per tutto il PC usiamo l'interfaccia minima
                bool perMachine = app.RegistryKey?.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase) == true;
                args = $"/x {app.MsiProductCode} " + (perMachine && !Sys.IsAdmin ? "/qb!- /norestart" : "/qn /norestart");
            }
        }
        else
        {
            string? cmd = null;
            if (quiet && !string.IsNullOrEmpty(app.QuietUninstallString)) { cmd = app.QuietUninstallString; usedSilent = true; }
            cmd ??= app.UninstallString;
            var sp = PathX.SplitCommand(cmd);
            if (sp is null) return new(false, -1, "Questo programma non ha un comando di disinstallazione.");
            (exe, args) = sp.Value;
            if (!exe.Contains('\\')) exe = PathX.Resolve(exe) ?? exe;
            if (exe.Contains('\\') && PathX.State(exe) == PathState.Missing)
                return new(false, -1, L.F("Il programma di disinstallazione non esiste più ({0}). Puoi rimuovere la voce e i residui con \"Cerca residui\".", exe));
            if (quiet && !usedSilent)
            {
                var sw = SilentSwitches(app, exe);
                if (sw is not null && !args.Contains(sw.Split(' ')[0], StringComparison.OrdinalIgnoreCase))
                { args = (args + " " + sw).Trim(); usedSilent = true; }
            }
        }

        Log.Info($"Eseguo: \"{exe}\" {args}");
        int code = RunAndWait(exe, args, hidden: quiet && usedSilent, out var note);

        // codici di uscita comuni (MSI e la maggior parte degli installer)
        bool reboot = code is 3010 or 1641;
        if (code == 1602 || code == 1223) return new(false, code, "Disinstallazione annullata.");
        if (code == 1605) return new(true, code, "Il programma era già stato rimosso.");
        bool exitOk = code == 0 || reboot;

        // il programma risulta ancora registrato?
        bool stillThere = false;
        for (int i = 0; i < 10; i++)
        {
            stillThere = app.RegistryKey is not null && RegX.KeyExists(app.RegistryKey);
            if (!stillThere) break;
            Thread.Sleep(300);
        }
        string extra = (reboot ? L.T(" Serve un riavvio per completare.") : "") + (note is null ? "" : " " + L.T(note))
            + (quiet && !usedSilent ? L.T(" (Non conosco un modo silenzioso per questo programma: è stata aperta la sua finestra di disinstallazione.)") : "");

        if (!stillThere) return new(exitOk || code != -1, code, (exitOk ? L.T("Disinstallazione completata.") : L.F("Il programma è stato rimosso (codice di uscita {0}).", code)) + extra);

        // la voce è rimasta: è un residuo (programma rimosso) o la disinstallazione non è avvenuta?
        bool uninstallerGone = false;
        if (!app.IsMsi)
        {
            var t = PathX.CommandTarget(app.UninstallString);
            uninstallerGone = t is not null && PathX.State(t) == PathState.Missing;
        }
        if (exitOk && uninstallerGone)
            return new(true, code, L.T("Disinstallazione completata; è rimasta la voce nell'elenco dei programmi (verrà proposta tra i residui).") + extra);
        if (exitOk)
            return new(false, code, L.T("Il programma di disinstallazione è terminato ma il programma risulta ancora installato (forse è stata annullata o serve un riavvio).") + extra);
        return new(false, code, L.F("Disinstallazione non riuscita (codice {0}).", code) + extra);
    }

    /// <summary>Riconosce NSIS e Inno Setup e restituisce i parametri silenziosi.</summary>
    static string? SilentSwitches(InstalledApp app, string exe)
    {
        var fn = Path.GetFileName(exe);
        bool inno = (app.RegistryKey?.EndsWith("_is1", StringComparison.OrdinalIgnoreCase) ?? false)
                    || Regex.IsMatch(fn, @"^unins\d{3}\.exe$", RegexOptions.IgnoreCase);
        if (!inno && app.RegistryKey is not null)
        {
            using var k = RegX.Open(app.RegistryKey);
            inno = k?.GetValueNames().Any(n => n.StartsWith("Inno Setup", StringComparison.OrdinalIgnoreCase)) == true;
        }
        if (inno) return "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
        if (FileContainsAscii(exe, "Nullsoft", 8 * 1024 * 1024)) return "/S";
        return null;
    }

    static bool FileContainsAscii(string path, string needle, int maxBytes)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var buf = new byte[Math.Min(maxBytes, fs.Length)];
            int n = fs.Read(buf, 0, buf.Length);
            var pat = Encoding.ASCII.GetBytes(needle);
            return buf.AsSpan(0, n).IndexOf(pat) >= 0;
        }
        catch { return false; }
    }

    // ---- esecuzione con attesa anche dei processi figli (job object) ----

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(IntPtr a, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern bool QueryInformationJobObject(IntPtr job, int cls, out JOBOBJECT_BASIC_ACCOUNTING_INFORMATION info, int size, IntPtr ret);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_ACCOUNTING_INFORMATION
    {
        public long TotalUserTime, TotalKernelTime, ThisPeriodTotalUserTime, ThisPeriodTotalKernelTime;
        public uint TotalPageFaultCount, TotalProcesses, ActiveProcesses, TotalTerminatedProcesses;
    }

    static int RunAndWait(string exe, string args, bool hidden, out string? note)
    {
        note = null;
        var timeout = TimeSpan.FromHours(2);
        var ext = Path.GetExtension(exe).ToLowerInvariant();
        if (ext is ".cmd" or ".bat")
        {
            args = $"/c \"\"{exe}\" {args}\"";
            exe = Path.Combine(Sys.System32, "cmd.exe");
        }
        var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = hidden };
        try { var wd = Path.GetDirectoryName(exe); if (wd is not null && Directory.Exists(wd)) psi.WorkingDirectory = wd; } catch { }

        var started = DateTime.Now;
        Process? p;
        IntPtr job = IntPtr.Zero;
        bool inJob = false;
        try { p = Process.Start(psi); }
        catch (Win32Exception w) when (w.NativeErrorCode == 740) // serve l'elevazione
        {
            psi.UseShellExecute = true; psi.Verb = "runas";
            if (hidden) psi.WindowStyle = ProcessWindowStyle.Hidden;
            try { p = Process.Start(psi); }
            catch (Win32Exception w2) when (w2.NativeErrorCode == 1223) { return 1223; } // UAC rifiutato
        }
        if (p is null) return -1;
        try
        {
            job = CreateJobObjectW(IntPtr.Zero, null);
            inJob = job != IntPtr.Zero && AssignProcessToJobObject(job, p.Handle);
        }
        catch { inJob = false; }

        try
        {
            if (!p.WaitForExit(timeout)) { note = "Tempo scaduto in attesa del programma di disinstallazione."; return -1; }
            int code = p.ExitCode;
            var sw = Stopwatch.StartNew();
            if (inJob)
            {
                // NSIS/Inno si copiano in %TEMP% e rilanciano: aspetta che tutti i processi figli finiscano
                while (sw.Elapsed < timeout)
                {
                    if (!QueryInformationJobObject(job, 1, out var info, Marshal.SizeOf<JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>(), IntPtr.Zero)) break;
                    if (info.ActiveProcesses == 0) break;
                    Thread.Sleep(300);
                }
            }
            else
            {
                // senza job (processo elevato): attendi le copie temporanee note degli uninstaller
                Thread.Sleep(1500);
                while (sw.Elapsed < timeout)
                {
                    var pending = Process.GetProcesses().Where(x =>
                    {
                        var n = x.ProcessName;
                        if (!(n.StartsWith("Au_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("_iu", StringComparison.OrdinalIgnoreCase)
                              || n.StartsWith("un_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("unins", StringComparison.OrdinalIgnoreCase)))
                            return false;
                        try { return x.StartTime >= started.AddSeconds(-2); } catch { return true; }
                    }).ToList();
                    if (pending.Count == 0) break;
                    Thread.Sleep(500);
                }
            }
            return code;
        }
        finally
        {
            if (job != IntPtr.Zero) CloseHandle(job);
            p.Dispose();
        }
    }

    // =====================================================================
    // RESIDUI
    // =====================================================================

    static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "windows", "common", "commonfiles", "temp", "tmp", "update", "updater", "data", "cache", "packages", "programs",
        "tools", "app", "apps", "driver", "drivers", "shared", "runtime", "system", "user", "users", "config", "settings", "setup",
        "installer", "install", "uninstall", "bin", "lib", "logs", "log", "plugins", "default", "software", "classes", "policies",
        "wow6432node", "clients", "help", "documents", "games", "launcher", "service", "services", "client", "desktop", "mobile",
        "home", "pro", "free", "the", "and", "for", "net", "web", "browser", "player", "studio", "suite", "manager",
    };

    static readonly HashSet<string> NoDeletePublishers = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "microsoftcorporation", "windows", "intel", "intelcorporation", "amd", "advancedmicrodevicesinc", "nvidia", "nvidiacorporation",
        "realtek", "classes", "policies", "wow6432node", "clients", "google", "apple",
    };

    internal static string Norm(string? s) => new((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    static readonly Regex NoiseRx = new(@"\(.*?\)|\[.*?\]|\bv?\d+(\.\d+)+[a-z]?\b|\b(x64|x86|amd64|arm64|64-bit|32-bit|64 bit|32 bit|version)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex PubNoiseRx = new(@"\b(inc|llc|ltd|limited|gmbh|corp|corporation|co|company|srl|s\.r\.l|spa|s\.p\.a|ag|bv|b\.v|sa|sas|oy|ab|pty|plc|software|technologies|technology|systems|the|group)\b\.?", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static string CleanName(string name) => Regex.Replace(NoiseRx.Replace(name, " "), @"\s+", " ").Trim(' ', '-', '_', ',', '.');

    /// <summary>Nomi normalizzati con cui cercare cartelle e chiavi (es. "Mozilla Firefox (x64 it)" → mozillafirefox, firefox).</summary>
    static HashSet<string> NameCandidates(InstalledApp app, string? pubClean)
    {
        var set = new HashSet<string>();
        var clean = CleanName(app.Name);
        void Add(string s) { var n = Norm(s); if (n.Length >= 3 && !GenericNames.Contains(n)) set.Add(n); }
        Add(clean);
        Add(app.Name);
        if (pubClean is not null)
        {
            foreach (var p in new[] { pubClean, pubClean.Split(' ')[0] })
                if (p.Length >= 3 && clean.StartsWith(p + " ", StringComparison.OrdinalIgnoreCase)) Add(clean[(p.Length + 1)..]);
        }
        if (app.IsStoreApp && app.PackageFullName is not null) Add(app.PackageFullName.Split('_')[0].Split('.').Last());
        return set;
    }

    static string? PublisherClean(string? pub)
    {
        if (string.IsNullOrWhiteSpace(pub)) return null;
        var s = Regex.Replace(PubNoiseRx.Replace(pub, " "), @"[,\s]+", " ").Trim(' ', '.', ',');
        return s.Length >= 2 ? s : null;
    }

    static HashSet<string> PublisherCandidates(string? pubClean)
    {
        var set = new HashSet<string>();
        if (pubClean is null) return set;
        var full = Norm(pubClean);
        if (full.Length >= 3 && !GenericNames.Contains(full)) set.Add(full);
        var first = Norm(pubClean.Split(' ')[0]);
        if (first.Length >= 5 && !GenericNames.Contains(first)) set.Add(first);
        return set;
    }

    sealed class ScanCtx
    {
        public required InstalledApp App;
        public required HashSet<string> Names;
        public required HashSet<string> Pubs;
        public bool PubIsVendor;     // pubblicatore "di sistema" (Microsoft ecc.): confidenza più bassa
        public List<string> OtherLocations = new();
        public HashSet<string> OtherNames = new();
        public List<Leftover> Res = new();
        public HashSet<string> Seen = new(StringComparer.OrdinalIgnoreCase);
        public List<string> RemovedDirs = new(); // cartelle considerate "del programma rimosso"

        public void Add(Leftover l)
        {
            var key = l.Kind + "|" + l.Path + "|" + l.ValueName;
            if (!Seen.Add(key)) return;
            Res.Add(l);
        }
    }

    public static List<Leftover> ScanLeftovers(InstalledApp app)
    {
        var sw = Stopwatch.StartNew();
        var pubClean = PublisherClean(app.Publisher);
        var ctx = new ScanCtx
        {
            App = app,
            Names = NameCandidates(app, pubClean),
            Pubs = PublisherCandidates(pubClean),
        };
        ctx.PubIsVendor = ctx.Pubs.Any(NoDeletePublishers.Contains);

        // gli altri programmi ancora installati: non toccare mai le loro cartelle
        try
        {
            var mine = new HashSet<string>(app.MergedKeys.Append(app.RegistryKey ?? "").Append(app.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var o in List(includeStoreApps: false, includeSystemComponents: true))
            {
                if (mine.Contains(o.Id) || (o.RegistryKey is not null && mine.Contains(o.RegistryKey))) continue;
                if (!string.IsNullOrEmpty(o.InstallLocation)) ctx.OtherLocations.Add(o.InstallLocation);
                var t = PathX.CommandTarget(o.UninstallString);
                if (t is not null && !o.IsMsi) { var d = Path.GetDirectoryName(t); if (d is not null && !PathX.IsProtectedFsPath(d)) ctx.OtherLocations.Add(d); }
                ctx.OtherNames.Add(Norm(CleanName(o.Name)));
            }
        }
        catch (Exception ex) { Log.Warn("ScanLeftovers: elenco programmi non disponibile: " + ex.Message); }

        bool stillInstalled = IsStillInstalled(app);

        try { ScanKnownFolders(ctx); } catch (Exception ex) { Log.Warn("Residui (cartelle note): " + ex.Message); }
        try { ScanNamedFolders(ctx); } catch (Exception ex) { Log.Warn("Residui (cartelle per nome): " + ex.Message); }
        try { ScanRegistry(ctx); } catch (Exception ex) { Log.Warn("Residui (registro): " + ex.Message); }
        try { ScanRunEntries(ctx); } catch (Exception ex) { Log.Warn("Residui (avvio automatico): " + ex.Message); }
        try { ScanShortcuts(ctx); } catch (Exception ex) { Log.Warn("Residui (collegamenti): " + ex.Message); }
        try { ScanTasks(ctx); } catch (Exception ex) { Log.Warn("Residui (attività pianificate): " + ex.Message); }
        try { ScanServices(ctx); } catch (Exception ex) { Log.Warn("Residui (servizi): " + ex.Message); }

        foreach (var l in ctx.Res)
        {
            if (stillInstalled)
            {
                l.Confidence = Math.Min(l.Confidence, 40);
                l.Reason = L.T("ATTENZIONE: il programma risulta ancora installato. ") + L.T(l.Reason);
            }
            l.Selected = l.Confidence >= 80;
        }

        // dimensioni
        foreach (var l in ctx.Res)
        {
            try
            {
                if (l.Kind == LeftoverKind.Folder) l.SizeBytes = PathX.FolderSize(l.Path, 200_000, TimeSpan.FromSeconds(3), out _);
                else if (l.Kind is LeftoverKind.File or LeftoverKind.StartupEntry && l.ValueName is null && File.Exists(l.Path)) l.SizeBytes = new FileInfo(l.Path).Length;
            }
            catch { }
        }

        var res = ctx.Res.OrderByDescending(l => l.Confidence).ThenBy(l => l.Kind).ThenBy(l => l.Path).ToList();
        Log.Info($"ScanLeftovers \"{app.Name}\": {res.Count} residui ({res.Count(l => l.Selected)} preselezionati) in {sw.ElapsedMilliseconds} ms{(stillInstalled ? " [ancora installato]" : "")}");
        return res;
    }

    static bool IsStillInstalled(InstalledApp app)
    {
        if (app.IsStoreApp)
        {
            if (app.PackageFullName is null) return false;
            var chk = Sys.Ps($"@(Get-AppxPackage | Where-Object {{ $_.PackageFullName -eq '{app.PackageFullName.Replace("'", "''")}' }}).Count");
            return chk.Ok && chk.Out.Trim() != "0";
        }
        if (app.RegistryKey is null || !RegX.KeyExists(app.RegistryKey)) return false;
        if (app.IsMsi) return true;
        var t = PathX.CommandTarget(app.UninstallString);
        return t is null || PathX.State(t) != PathState.Missing;
    }

    /// <summary>La cartella appartiene (o contiene) un altro programma ancora installato?</summary>
    static bool BelongsToOther(ScanCtx ctx, string dir)
        => ctx.OtherLocations.Any(o => PathX.IsUnder(o, dir) || PathX.IsUnder(dir, o));

    static void AddFolder(ScanCtx ctx, string dir, int conf, string reason, bool isAppDir = true)
    {
        dir = dir.TrimEnd('\\');
        if (PathX.State(dir) != PathState.Exists || !Directory.Exists(dir)) return;
        if (PathX.IsProtectedFsPath(dir) || BelongsToOther(ctx, dir)) return;
        if (ctx.RemovedDirs.Any(r => PathX.IsUnder(dir, r) && !dir.Equals(r, StringComparison.OrdinalIgnoreCase))) return; // già coperta dalla cartella madre
        ctx.Add(new Leftover { Kind = LeftoverKind.Folder, Path = dir, Confidence = conf, Reason = reason });
        if (isAppDir && conf >= 80) ctx.RemovedDirs.Add(dir);
    }

    static void ScanKnownFolders(ScanCtx ctx)
    {
        var app = ctx.App;
        if (!string.IsNullOrEmpty(app.InstallLocation) && !app.IsStoreApp)
        {
            var n = Norm(Path.GetFileName(app.InstallLocation.TrimEnd('\\')));
            if (ctx.Names.Contains(n))
                AddFolder(ctx, app.InstallLocation, 95, "Cartella di installazione del programma, ancora presente dopo la disinstallazione.");
            else if (ctx.Pubs.Contains(n) || GenericNames.Contains(n))
                // es. "C:\Program Files\Epic Games": può contenere anche altri programmi/giochi dello stesso produttore
                AddFolder(ctx, app.InstallLocation, 60, "Cartella di installazione indicata dal programma, ma ha il nome del produttore: potrebbe contenere anche altri programmi. Controlla prima di eliminarla.", isAppDir: false);
            else
                AddFolder(ctx, app.InstallLocation, 80, "Cartella di installazione del programma, ancora presente dopo la disinstallazione.");
        }

        if (app.IsStoreApp && app.PackageFullName is not null)
        {
            var parts = app.PackageFullName.Split('_');
            if (parts.Length >= 2)
            {
                var family = parts[0] + "_" + parts[^1];
                var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                AddFolder(ctx, Path.Combine(la, "Packages", family), 90, "Dati dell'app dello Store rimasti dopo la rimozione.");
            }
        }

        // cartella del programma di disinstallazione / dell'icona, se il nome corrisponde al programma
        foreach (var src in new[] { app.IsMsi ? null : PathX.CommandTarget(app.UninstallString), app.IconPath })
        {
            if (src is null || app.IsStoreApp) continue;
            var d = Path.GetDirectoryName(src);
            while (d is not null && !PathX.IsProtectedFsPath(d))
            {
                var n = Norm(Path.GetFileName(d));
                if (ctx.Names.Contains(n)) { AddFolder(ctx, d, 90, "Cartella del programma (contiene il suo programma di disinstallazione o la sua icona)."); break; }
                // sottocartelle tipo "\uninstall" o "\bin": risali
                if (!GenericNames.Contains(n)) break;
                d = Path.GetDirectoryName(d);
            }
        }
    }

    static IEnumerable<(string root, string label)> NamedRoots()
    {
        var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var ra = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<(string, string)>
        {
            (Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Programmi"),
            (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Programmi (x86)"),
            (Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Common Files"), "File comuni"),
            (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Common Files"), "File comuni (x86)"),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ProgramData"),
            (ra, "AppData\\Roaming"),
            (la, "AppData\\Local"),
            (Path.Combine(la, "Programs"), "AppData\\Local\\Programs"),
            (Path.Combine(prof, "AppData", "LocalLow"), "AppData\\LocalLow"),
            (Environment.GetFolderPath(Environment.SpecialFolder.Programs), "menu Start"),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "menu Start (tutti gli utenti)"),
        };
        foreach (var (r, l) in list)
            if (!string.IsNullOrEmpty(r) && Directory.Exists(r) && seen.Add(r)) yield return (r, l);
    }

    static void ScanNamedFolders(ScanCtx ctx)
    {
        foreach (var (root, label) in NamedRoots())
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); } catch { continue; }
            foreach (var d in dirs)
            {
                var n = Norm(Path.GetFileName(d));
                if (n.Length == 0) continue;
                if (ctx.Names.Contains(n))
                {
                    int conf = n.Length < 5 ? 70 : 85;
                    if (ctx.OtherNames.Contains(n)) conf = 40;
                    AddFolder(ctx, d, conf, L.F("Cartella in {0} con lo stesso nome del programma.", L.T(label)));
                }
                else if (ctx.Pubs.Contains(n))
                {
                    // cartella del produttore: cerca dentro la cartella del programma
                    string[] sub;
                    try { sub = Directory.GetFileSystemEntries(d); } catch { continue; }
                    var matched = new List<string>();
                    foreach (var s in sub.Where(Directory.Exists))
                    {
                        var sn = Norm(Path.GetFileName(s));
                        if (ctx.Names.Contains(sn))
                        {
                            AddFolder(ctx, s, ctx.OtherNames.Contains(sn) ? 40 : 90, L.F("Cartella del programma in {0}.", L.T(label) + "\\" + Path.GetFileName(d)));
                            matched.Add(s);
                        }
                    }
                    // la cartella del produttore resterebbe vuota?
                    bool onlyOurs = sub.Length == 0 || (matched.Count > 0 && sub.All(s => matched.Contains(s)));
                    if (onlyOurs && !ctx.PubIsVendor && !BelongsToOther(ctx, d))
                        AddFolder(ctx, d, sub.Length == 0 ? 80 : 85, L.F("Cartella del produttore in {0}: conteneva solo i dati di questo programma.", L.T(label)), isAppDir: false);
                }
                else if (ctx.Names.Any(x => x.Length >= 6 && n.StartsWith(x) && n.Length - x.Length <= 12) && !ctx.OtherNames.Contains(n))
                {
                    AddFolder(ctx, d, 50, L.F("Cartella in {0} con un nome simile al programma (controlla prima di eliminarla).", L.T(label)), isAppDir: false);
                }
            }
            // collegamenti diretti nel menu Start
            if (label.StartsWith("menu Start"))
            {
                try
                {
                    foreach (var f in Directory.GetFiles(root, "*.lnk"))
                    {
                        var n = Norm(Path.GetFileNameWithoutExtension(f));
                        if (ctx.Names.Contains(n) && !ctx.OtherNames.Contains(n))
                            ctx.Add(new Leftover { Kind = LeftoverKind.File, Path = f, Confidence = 85, Reason = "Collegamento nel menu Start con il nome del programma." });
                    }
                }
                catch { }
            }
        }
    }

    static void ScanRegistry(ScanCtx ctx)
    {
        var app = ctx.App;
        // voce di disinstallazione rimasta
        foreach (var k in app.MergedKeys.Append(app.RegistryKey))
        {
            if (k is null || !RegX.KeyExists(k)) continue;
            ctx.Add(new Leftover { Kind = LeftoverKind.RegistryKey, Path = k, Confidence = 95, Reason = "Voce rimasta nell'elenco dei programmi installati." });
        }

        var roots = new (RegistryHive hive, string sub)[]
        {
            (RegistryHive.CurrentUser, "Software"),
            (RegistryHive.CurrentUser, @"Software\WOW6432Node"),
            (RegistryHive.LocalMachine, "SOFTWARE"),
            (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node"),
        };
        foreach (var (hive, sub) in roots)
        {
            using var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var root = b.OpenSubKey(sub);
            if (root is null) continue;
            foreach (var name in root.GetSubKeyNames())
            {
                var n = Norm(name);
                var full = RegX.Join(root, name);
                if (RegSafety.IsProtectedKey(full)) continue;
                if (ctx.Names.Contains(n))
                {
                    int conf = n.Length < 5 ? 70 : 85;
                    if (ctx.OtherNames.Contains(n)) conf = 40;
                    ctx.Add(new Leftover { Kind = LeftoverKind.RegistryKey, Path = full, Confidence = conf, Reason = "Chiave di impostazioni con lo stesso nome del programma." });
                }
                else if (ctx.Pubs.Contains(n) || (ctx.PubIsVendor && n == "microsoft"))
                {
                    try
                    {
                        using var pk = root.OpenSubKey(name);
                        if (pk is null) continue;
                        var subs = pk.GetSubKeyNames();
                        var matched = subs.Where(s => ctx.Names.Contains(Norm(s))).ToList();
                        foreach (var m in matched)
                        {
                            var mf = RegX.Join(pk, m);
                            if (RegSafety.IsProtectedKey(mf)) continue;
                            int conf = ctx.PubIsVendor ? 60 : (ctx.OtherNames.Contains(Norm(m)) ? 40 : 90);
                            ctx.Add(new Leftover { Kind = LeftoverKind.RegistryKey, Path = mf, Confidence = conf, Reason = L.F("Chiave di impostazioni del programma sotto {0}.", name) });
                        }
                        if (!ctx.PubIsVendor && matched.Count > 0 && matched.Count == subs.Length && pk.GetValueNames().Length == 0)
                        {
                            // la chiave del produttore resterebbe vuota: proponi quella al posto delle sottochiavi
                            ctx.Add(new Leftover { Kind = LeftoverKind.RegistryKey, Path = full, Confidence = 85, Reason = "Chiave del produttore: conteneva solo le impostazioni di questo programma." });
                        }
                    }
                    catch { }
                }
            }
        }
    }

    static readonly string[] RunKeys =
    [
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run",
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\RunOnce",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce",
    ];

    static bool PointsIntoRemoved(ScanCtx ctx, string? target)
        => target is not null && ctx.RemovedDirs.Any(d => PathX.IsUnder(target, d));

    static void ScanRunEntries(ScanCtx ctx)
    {
        foreach (var rk in RunKeys)
        {
            using var k = RegX.Open(rk);
            if (k is null) continue;
            foreach (var vn in k.GetValueNames())
            {
                var cmd = RegX.GetString(k, vn);
                var t = PathX.CommandTarget(cmd);
                bool into = PointsIntoRemoved(ctx, t);
                bool nameMissing = !into && t is not null && ctx.Names.Contains(Norm(vn)) && PathX.State(t) == PathState.Missing;
                if (!into && !nameMissing) continue;
                ctx.Add(new Leftover
                {
                    Kind = LeftoverKind.StartupEntry, Path = rk, ValueName = vn, Confidence = 90,
                    Reason = into ? L.F("Avvio automatico che punta alla cartella del programma rimosso ({0}).", t) : L.F("Avvio automatico del programma verso un file che non esiste più ({0}).", t),
                });
                // stato abilitato/disabilitato memorizzato da Gestione attività
                var approved = rk.Replace(@"\CurrentVersion\Run", @"\CurrentVersion\Explorer\StartupApproved\Run").Replace("RunOnce", "Run");
                if (rk.Contains("WOW6432Node")) approved = approved.Replace(@"Explorer\StartupApproved\Run", @"Explorer\StartupApproved\Run32").Replace(@"WOW6432Node\", "");
                if (RegX.ValueExists(approved, vn))
                    ctx.Add(new Leftover { Kind = LeftoverKind.RegistryValue, Path = approved, ValueName = vn, Confidence = 90, Reason = "Stato di avvio automatico (Gestione attività) del programma rimosso." });
            }
        }
    }

    static string? LnkTarget(string lnk)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t is null) return null;
            dynamic sh = Activator.CreateInstance(t)!;
            try
            {
                dynamic sc = sh.CreateShortcut(lnk);
                string target = sc.TargetPath;
                Marshal.FinalReleaseComObject(sc);
                return string.IsNullOrWhiteSpace(target) ? null : PathX.CleanPath(target);
            }
            finally { Marshal.FinalReleaseComObject(sh); }
        }
        catch { return null; }
    }

    static void ScanShortcuts(ScanCtx ctx)
    {
        if (ctx.RemovedDirs.Count == 0 && ctx.Names.Count == 0) return;
        var dirs = new[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), false),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), false),
            (Environment.GetFolderPath(Environment.SpecialFolder.Programs), true),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), true),
            (Environment.GetFolderPath(Environment.SpecialFolder.Startup), false),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), false),
            (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"), false),
        };
        foreach (var (dir, recurse) in dirs)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.lnk", new EnumerationOptions { RecurseSubdirectories = recurse, IgnoreInaccessible = true }).ToList(); }
            catch { continue; }
            foreach (var f in files)
            {
                if (ctx.RemovedDirs.Any(r => PathX.IsUnder(f, r))) continue; // già dentro una cartella da eliminare
                var t = LnkTarget(f);
                if (t is null || PathX.UnderWindows(t)) continue;
                bool into = PointsIntoRemoved(ctx, t);
                bool named = !into && ctx.Names.Contains(Norm(Path.GetFileNameWithoutExtension(f))) && PathX.State(t) == PathState.Missing;
                if (!into && !named) continue;
                bool startup = dir.EndsWith("Startup", StringComparison.OrdinalIgnoreCase);
                ctx.Add(new Leftover
                {
                    Kind = startup ? LeftoverKind.StartupEntry : LeftoverKind.File, Path = f, Confidence = 90,
                    Reason = startup ? "Collegamento di avvio automatico verso il programma rimosso." : "Collegamento verso il programma rimosso.",
                });
            }
        }
    }

    static IEnumerable<TS.Task> AllTasks(TS.TaskFolder f)
    {
        var list = new List<TS.Task>();
        try { list.AddRange(f.Tasks); } catch { }
        TS.TaskFolder[] subs = [];
        try { subs = f.SubFolders.ToArray(); } catch { }
        foreach (var s in subs)
        {
            if (s.Path.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase)) continue; // attività di Windows
            list.AddRange(AllTasks(s));
        }
        return list;
    }

    static void ScanTasks(ScanCtx ctx)
    {
        using var ts = new TS.TaskService();
        foreach (var t in AllTasks(ts.RootFolder))
        {
            try
            {
                var targets = t.Definition.Actions.OfType<TS.ExecAction>().Select(a => PathX.CommandTarget(a.Path.Contains(' ') && !a.Path.StartsWith('"') ? $"\"{a.Path}\"" : a.Path)).ToList();
                if (targets.Count == 0) continue;
                bool into = targets.Any(x => PointsIntoRemoved(ctx, x));
                bool named = !into && ctx.Names.Any(n => n.Length >= 5 && Norm(t.Name).Contains(n)) && targets.All(x => x is not null && PathX.State(x) == PathState.Missing);
                if (!into && !named) continue;
                ctx.Add(new Leftover
                {
                    Kind = LeftoverKind.ScheduledTask, Path = t.Path, Confidence = into ? 85 : 80,
                    Reason = into ? "Attività pianificata che avvia un file del programma rimosso." : "Attività pianificata del programma che avvia un file che non esiste più.",
                });
            }
            catch { }
            finally { t.Dispose(); }
        }
    }

    static void ScanServices(ScanCtx ctx)
    {
        using var root = RegX.Open(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services");
        if (root is null) return;
        foreach (var name in root.GetSubKeyNames())
        {
            try
            {
                using var k = root.OpenSubKey(name);
                var img = k is null ? null : RegX.GetString(k, "ImagePath");
                if (string.IsNullOrWhiteSpace(img)) continue;
                img = img.Trim();
                if (img.StartsWith(@"\??\")) img = img[4..];
                var t = PathX.CommandTarget(img);
                if (t is null || PathX.UnderWindows(t)) continue;
                if (!PointsIntoRemoved(ctx, t)) continue;
                bool missing = PathX.State(t) == PathState.Missing;
                ctx.Add(new Leftover
                {
                    Kind = LeftoverKind.Service, Path = name, Confidence = missing ? 85 : 80,
                    Reason = L.F("Servizio di Windows che avvia un file del programma rimosso ({0}).", t),
                });
            }
            catch { }
        }
    }

    // ---------------- eliminazione ----------------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);

    /// <summary>Sposta file o cartella nel Cestino. Restituisce null se OK, altrimenti l'errore.</summary>
    internal static string? Recycle(string path)
    {
        const uint FO_DELETE = 3;
        const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = path + "\0\0",
            fFlags = (ushort)(FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI),
        };
        int rc = SHFileOperationW(ref op);
        if (rc != 0) return rc is 5 or 0x78 ? "accesso negato (servono i diritti di amministratore o il file è in uso)" : L.F("errore 0x{0:X}", rc);
        if (op.fAnyOperationsAborted != 0) return "operazione annullata";
        if (File.Exists(path) || Directory.Exists(path)) return "alcuni file non sono stati eliminati (forse in uso)";
        return null;
    }

    public static void DeleteLeftovers(IEnumerable<Leftover> items)
    {
        var list = items.ToList();
        if (list.Count == 0) return;
        Log.Info($"Eliminazione di {list.Count} residui");
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

        // 1) servizi e attività pianificate (prima, così non tengono file aperti)
        foreach (var l in list.Where(l => l.Kind == LeftoverKind.Service)) Try(l, () => DeleteService(l, stamp));
        foreach (var l in list.Where(l => l.Kind == LeftoverKind.ScheduledTask)) Try(l, () => DeleteTask(l, stamp));

        // 2) registro: prima il backup .reg di tutto, poi l'eliminazione
        var reg = list.Where(l => l.Kind is LeftoverKind.RegistryKey or LeftoverKind.RegistryValue
                                  || (l.Kind == LeftoverKind.StartupEntry && l.ValueName is not null)).ToList();
        if (reg.Count > 0)
        {
            var sb = new StringBuilder();
            var toDelete = new List<Leftover>();
            foreach (var l in reg)
            {
                bool isKey = l.Kind == LeftoverKind.RegistryKey;
                if (isKey ? RegSafety.IsProtectedKey(l.Path) : !RegSafety.IsDeletableValueLocation(l.Path))
                { l.Error = "percorso di sistema protetto: non eliminato"; continue; }
                bool present = isKey ? RegX.AppendKey(sb, l.Path) : RegX.AppendValue(sb, l.Path, l.ValueName!);
                if (!present) { l.Deleted = true; continue; } // già sparito
                toDelete.Add(l);
            }
            if (toDelete.Count > 0)
            {
                string? backup = null;
                try { backup = RegX.NewBackupPath("residui"); RegX.WriteRegFile(backup, sb); Log.Info("Backup registro residui: " + backup); }
                catch (Exception ex)
                {
                    foreach (var l in toDelete) l.Error = L.T("backup del registro non riuscito, nulla eliminato: ") + ex.Message;
                    toDelete.Clear();
                }
                foreach (var l in toDelete)
                {
                    var err = RegX.Delete(l.Path, l.Kind == LeftoverKind.RegistryKey ? null : l.ValueName);
                    if (err is null) { l.Deleted = true; Log.Info($"Eliminato dal registro: {l.DisplayPath}"); }
                    else { l.Error = err; Log.Warn($"Non eliminato {l.DisplayPath}: {err}"); }
                }
            }
        }

        // 3) file e cartelle → Cestino (le cartelle più profonde prima)
        foreach (var l in list.Where(l => l.Kind is LeftoverKind.Folder or LeftoverKind.File || (l.Kind == LeftoverKind.StartupEntry && l.ValueName is null))
                              .OrderByDescending(l => l.Path.Length))
        {
            Try(l, () =>
            {
                if (!File.Exists(l.Path) && !Directory.Exists(l.Path)) { l.Deleted = true; return; }
                if (PathX.IsProtectedFsPath(l.Path)) throw new InvalidOperationException("cartella di sistema protetta: non eliminata");
                var err = Recycle(l.Path);
                if (err is not null) throw new InvalidOperationException(err);
                l.Deleted = true;
                Log.Info($"Spostato nel Cestino: {l.Path}");
            });
        }
        Log.Info($"Residui eliminati: {list.Count(l => l.Deleted)}/{list.Count}");
    }

    static void Try(Leftover l, Action a)
    {
        try { a(); }
        catch (Exception ex) { l.Error = ex.Message; Log.Warn($"Residuo non eliminato {l.DisplayPath}: {ex.Message}"); }
    }

    static void DeleteService(Leftover l, string stamp)
    {
        var key = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + l.Path;
        if (!RegX.KeyExists(key)) { l.Deleted = true; return; }
        var sb = new StringBuilder();
        RegX.AppendKey(sb, key);
        var backup = RegX.NewBackupPath("servizio_" + l.Path);
        RegX.WriteRegFile(backup, sb);
        var sc = Path.Combine(Sys.System32, "sc.exe");
        Sys.Run(sc, $"stop \"{l.Path}\"", 60_000);
        var r = Sys.Run(sc, $"delete \"{l.Path}\"", 60_000);
        if (!r.Ok) throw new InvalidOperationException(r.ExitCode == 5 ? "accesso negato (servono i diritti di amministratore)" : FirstLine(r.Out + " " + r.Err));
        l.Deleted = true;
        Log.Info($"Servizio eliminato: {l.Path} (backup {backup})");
    }

    static void DeleteTask(Leftover l, string stamp)
    {
        using var ts = new TS.TaskService();
        using var t = ts.GetTask(l.Path);
        if (t is null) { l.Deleted = true; return; }
        var dir = Path.Combine(RegX.BackupDir, "Attivita_" + stamp);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, string.Concat(t.Name.Split(Path.GetInvalidFileNameChars())) + ".xml"), t.Xml, Encoding.Unicode);
        t.Folder.DeleteTask(t.Name, false);
        l.Deleted = true;
        Log.Info($"Attività pianificata eliminata: {l.Path}");
    }
}

/// <summary>Regole di sicurezza per il registro: cosa non va mai toccato.</summary>
internal static class RegSafety
{
    static readonly string[] DenyExact =
    [
        "software", "software\\microsoft", "software\\classes", "software\\policies", "software\\wow6432node",
        "software\\wow6432node\\microsoft", "software\\wow6432node\\classes", "software\\wow6432node\\policies",
        "software\\clients", "software\\registeredapplications", "software\\odbc", "software\\intel", "software\\nvidia corporation",
        "software\\appdatalow", "software\\system", "software\\wow6432node\\clients", "software\\wow6432node\\registeredapplications",
    ];

    static readonly string[] DenyTrees =
    [
        "system", "sam", "security", "bcd00000000", "hardware",
        "software\\classes", "software\\policies", "software\\wow6432node\\classes", "software\\wow6432node\\policies",
        "software\\microsoft\\windows", "software\\microsoft\\windows nt", "software\\microsoft\\windows defender",
        "software\\wow6432node\\microsoft\\windows", "software\\wow6432node\\microsoft\\windows nt",
        "software\\microsoft\\cryptography", "software\\microsoft\\ole", "software\\microsoft\\rpc", "software\\microsoft\\com3",
        "software\\microsoft\\.netframework", "software\\microsoft\\net framework setup", "software\\microsoft\\active setup",
    ];

    // eccezioni dentro gli alberi negati: singole voci di programmi
    static readonly string[] AllowChildOf =
    [
        "software\\microsoft\\windows\\currentversion\\uninstall",
        "software\\wow6432node\\microsoft\\windows\\currentversion\\uninstall",
        "software\\microsoft\\windows\\currentversion\\app paths",
        "software\\wow6432node\\microsoft\\windows\\currentversion\\app paths",
    ];

    static string? Sub(string full)
    {
        var s = RegX.Split(full);
        if (s is null) return null;
        var sub = s.Value.sub.Trim('\\').ToLowerInvariant();
        if (s.Value.hive == RegistryHive.Users) // HKU\<SID>\... → come HKCU
        {
            var i = sub.IndexOf('\\');
            sub = i < 0 ? "" : sub[(i + 1)..];
        }
        return sub;
    }

    /// <summary>True se la chiave NON deve essere eliminata.</summary>
    public static bool IsProtectedKey(string full)
    {
        var sub = Sub(full);
        if (string.IsNullOrEmpty(sub)) return true;
        if (sub.Count(c => c == '\\') < 1) return true; // primo livello (es. HKCU\Software)
        if (DenyExact.Contains(sub)) return true;
        foreach (var a in AllowChildOf)
            if (sub.StartsWith(a + "\\") && sub.Length > a.Length + 1) return false;
        foreach (var d in DenyTrees)
            if (sub == d || sub.StartsWith(d + "\\")) return true;
        return false;
    }

    /// <summary>True se è una voce (figlia diretta) di Uninstall o App Paths.</summary>
    public static bool IsDeletableUninstallOrAppPath(string full)
    {
        var sub = Sub(full);
        if (sub is null) return false;
        foreach (var a in AllowChildOf)
            if (sub.StartsWith(a + "\\") && sub.Length > a.Length + 1 && !sub[(a.Length + 1)..].Contains('\\')) return true;
        return false;
    }

    static readonly string[] ValueLocations =
    [
        "software\\microsoft\\windows\\currentversion\\run",
        "software\\microsoft\\windows\\currentversion\\runonce",
        "software\\wow6432node\\microsoft\\windows\\currentversion\\run",
        "software\\wow6432node\\microsoft\\windows\\currentversion\\runonce",
        "software\\microsoft\\windows\\currentversion\\explorer\\startupapproved\\run",
        "software\\microsoft\\windows\\currentversion\\explorer\\startupapproved\\run32",
        "software\\classes\\local settings\\software\\microsoft\\windows\\shell\\muicache",
        "local settings\\software\\microsoft\\windows\\shell\\muicache",
        "software\\microsoft\\windows nt\\currentversion\\appcompatflags\\compatibility assistant\\store",
        "software\\microsoft\\windows\\currentversion\\shareddlls",
        "software\\wow6432node\\microsoft\\windows\\currentversion\\shareddlls",
        "software\\microsoft\\windows\\currentversion\\installer\\folders",
    ];

    /// <summary>True se è consentito eliminare singoli valori da questa chiave.</summary>
    public static bool IsDeletableValueLocation(string full)
    {
        var sub = Sub(full);
        if (sub is null) return false;
        if (ValueLocations.Contains(sub)) return true;
        // UsrClass.dat montato come HKU\<SID>_Classes
        var s = RegX.Split(full);
        return s?.hive == RegistryHive.Users && full.Contains("_Classes\\", StringComparison.OrdinalIgnoreCase) && sub.EndsWith("shell\\muicache");
    }
}
