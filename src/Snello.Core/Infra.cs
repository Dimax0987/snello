using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Snello.Core;

/// <summary>Risultato di un comando esterno.</summary>
public sealed record CmdResult(int ExitCode, string Out, string Err)
{
    public bool Ok => ExitCode == 0;
    public override string ToString() => $"exit={ExitCode} out={Out.Trim()} err={Err.Trim()}";
}

public static class Log
{
    static readonly object Gate = new();
    public static string Dir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Snello");
    public static string FilePath => Path.Combine(Dir, "snello.log");
    public static event Action<string>? Line;

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg) => Write("ERR ", msg);

    static void Write(string lvl, string msg)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {lvl} {msg}";
        lock (Gate)
        {
            try { Directory.CreateDirectory(Dir); File.AppendAllText(FilePath, line + Environment.NewLine); } catch { }
        }
        Line?.Invoke(line);
    }
}

public static class Sys
{
    public static bool IsAdmin =>
        new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public static string Windir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public static string System32 => Path.Combine(Windir, "System32");

    /// <summary>Esegue un programma e ne cattura l'output.</summary>
    public static CmdResult Run(string exe, string args, int timeoutMs = 600_000, Encoding? enc = null)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = enc ?? Encoding.UTF8,
            StandardErrorEncoding = enc ?? Encoding.UTF8,
        };
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return new CmdResult(-1, o.Result, "timeout"); }
        p.WaitForExit();
        return new CmdResult(p.ExitCode, o.Result, e.Result);
    }

    /// <summary>Esegue uno script in Windows PowerShell 5.1 (dove ci sono i cmdlet Defender/Appx/DISM).</summary>
    public static CmdResult Ps(string script, int timeoutMs = 600_000)
    {
        var full = "$ProgressPreference='SilentlyContinue';$ErrorActionPreference='Stop';[Console]::OutputEncoding=[Text.Encoding]::UTF8;\n" + script;
        var b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
        var ps = Path.Combine(System32, @"WindowsPowerShell\v1.0\powershell.exe");
        return Run(ps, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {b64}", timeoutMs);
    }

    /// <summary>Esegue uno script PowerShell come SYSTEM (per chiavi protette, es. WaaSMedicSvc).</summary>
    public static CmdResult PsAsSystem(string script, int timeoutMs = 300_000)
    {
        Directory.CreateDirectory(Log.Dir);
        var id = Guid.NewGuid().ToString("N")[..8];
        var ps1 = Path.Combine(Log.Dir, $"sys_{id}.ps1");
        var outF = Path.Combine(Log.Dir, $"sys_{id}.out");
        var done = Path.Combine(Log.Dir, $"sys_{id}.done");
        File.WriteAllText(ps1,
            "$ErrorActionPreference='Continue'\n" +
            $"try {{ & {{\n{script}\n}} *>&1 | Out-File -Encoding utf8 '{outF}'; $c=0 }} catch {{ $_ | Out-File -Append -Encoding utf8 '{outF}'; $c=1 }}\n" +
            $"Set-Content -Path '{done}' -Value $c\n", Encoding.UTF8);
        var task = $"Snello_{id}";
        var ps = Path.Combine(System32, @"WindowsPowerShell\v1.0\powershell.exe");
        try
        {
            var c = Run("schtasks.exe", $"/Create /TN \"{task}\" /SC ONCE /ST 00:00 /RU SYSTEM /RL HIGHEST /F /TR \"'{ps}' -NoProfile -ExecutionPolicy Bypass -File '{ps1}'\"");
            if (!c.Ok) return c;
            var r = Run("schtasks.exe", $"/Run /TN \"{task}\"");
            if (!r.Ok) return r;
            var sw = Stopwatch.StartNew();
            while (!File.Exists(done) && sw.ElapsedMilliseconds < timeoutMs) Thread.Sleep(250);
            if (!File.Exists(done)) return new CmdResult(-1, "", "timeout SYSTEM task");
            Thread.Sleep(100);
            var code = int.TryParse(File.ReadAllText(done).Trim(), out var x) ? x : 1;
            return new CmdResult(code, File.Exists(outF) ? File.ReadAllText(outF) : "", "");
        }
        finally
        {
            Run("schtasks.exe", $"/Delete /TN \"{task}\" /F");
            foreach (var f in new[] { ps1, outF, done }) try { File.Delete(f); } catch { }
        }
    }

    /// <summary>Crea un punto di ripristino del sistema (ignora il limite di 24 ore).</summary>
    public static CmdResult CreateRestorePoint(string description)
    {
        return Ps($@"
New-Item -Path 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore' -Force | Out-Null
Set-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore' -Name SystemRestorePointCreationFrequency -Value 0 -Type DWord
Enable-ComputerRestore -Drive ""$env:SystemDrive\"" -ErrorAction SilentlyContinue
Checkpoint-Computer -Description '{description.Replace("'", "''")}' -RestorePointType MODIFY_SETTINGS
'ok'");
    }

    public static string FormatSize(long bytes)
    {
        string[] u = ["B", "KB", "MB", "GB", "TB"];
        double v = bytes; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{bytes} B" : $"{v:0.##} {u[i]}";
    }
}

/// <summary>Memorizza i valori originali prima di ogni modifica, per poterli ripristinare.</summary>
public sealed class BackupStore
{
    public static BackupStore Instance { get; } = Load();
    static string FilePath => Path.Combine(Log.Dir, "backup.json");

    public Dictionary<string, Dictionary<string, string?>> Originals { get; set; } = new();
    /// <summary>Modifiche applicate da Snello (le altre "già applicate" sono state fatte a mano o da altri tool).</summary>
    public HashSet<string> AppliedBySnello { get; set; } = new();

    static BackupStore Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<BackupStore>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception ex) { Log.Warn("backup.json illeggibile: " + ex.Message); }
        return new();
    }

    public void Save()
    {
        lock (this)
        {
            Directory.CreateDirectory(Log.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    /// <summary>Salva il valore originale solo la prima volta (non sovrascrive mai l'originale vero).</summary>
    public void Remember(string tweakId, string key, string? value)
    {
        lock (this)
        {
            if (!Originals.TryGetValue(tweakId, out var d)) Originals[tweakId] = d = new();
            if (!d.ContainsKey(key)) d[key] = value;
        }
    }

    public bool TryGet(string tweakId, string key, out string? value)
    {
        value = null;
        lock (this) return Originals.TryGetValue(tweakId, out var d) && d.TryGetValue(key, out value);
    }

    public void Forget(string tweakId) { lock (this) { Originals.Remove(tweakId); AppliedBySnello.Remove(tweakId); } }
}
