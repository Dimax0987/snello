using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.TaskScheduler;

namespace Snello.Core;

public enum Risk { Safe, Caution, Risky }

public enum TweakState
{
    Unknown,
    NotApplied,
    Applied,
    Partial,
    /// <summary>Il componente non esiste su questo PC (es. app già assente): niente da fare.</summary>
    NotPresent,
}

/// <summary>Una modifica al sistema con descrizione, rischio, controllo dello stato, applicazione e ripristino.</summary>
public sealed class Tweak
{
    public required string Id { get; init; }
    public required string Category { get; init; }
    public string Group { get; init; } = "";
    public required string Title { get; init; }
    public required string Description { get; init; }
    public Risk Risk { get; init; } = Risk.Safe;
    public string? Warning { get; init; }
    public bool NeedsReboot { get; init; }
    /// <summary>Profili che includono questa modifica (leggero, bilanciato, aggressivo).</summary>
    public string[] Profiles { get; init; } = [];
    public required TweakAction[] Actions { get; init; }

    public bool CanRevert => Actions.All(a => a.CanRevert);

    public TweakState Check(SystemSnapshot s)
    {
        var results = new List<bool?>();
        foreach (var a in Actions)
        {
            try { results.Add(a.IsApplied(s)); }
            catch (Exception ex) { Log.Warn($"check {Id}/{a.Key}: {ex.Message}"); return TweakState.Unknown; }
        }
        var rel = results.Where(r => r.HasValue).Select(r => r!.Value).ToList();
        if (rel.Count == 0) return TweakState.NotPresent;
        if (rel.All(x => x)) return TweakState.Applied;
        if (rel.All(x => !x)) return TweakState.NotApplied;
        return TweakState.Partial;
    }

    public void Apply(SystemSnapshot s)
    {
        var b = BackupStore.Instance;
        foreach (var a in Actions)
        {
            if (a.IsApplied(s) != false) continue; // già a posto o componente assente
            Log.Info($"APPLY {Id}: {a.Describe()}");
            a.Apply(b, Id);
        }
        b.AppliedBySnello.Add(Id);
        b.Save();
        s.Invalidate();
    }

    public void Revert(SystemSnapshot s)
    {
        var b = BackupStore.Instance;
        // Se l'ha applicata Snello ripristino solo ciò che Snello ha cambiato (le parti già fatte
        // dall'utente restano come le aveva messe). Se era stata fatta a mano, torno ai valori di Windows.
        var mine = b.AppliedBySnello.Contains(Id);
        foreach (var a in Actions.Reverse())
        {
            if (!a.CanRevert) continue;
            if (mine && !b.TryGet(Id, a.Key, out _)) continue;
            if (a.IsApplied(s) is null) continue; // componente assente
            Log.Info($"REVERT {Id}: {a.Describe()}");
            a.Revert(b, Id);
        }
        b.Forget(Id);
        b.Save();
        s.Invalidate();
    }
}

public abstract class TweakAction
{
    public abstract string Key { get; }
    public abstract string Describe();
    /// <summary>true = già applicato, false = da applicare, null = componente assente.</summary>
    public abstract bool? IsApplied(SystemSnapshot s);
    public abstract void Apply(BackupStore b, string tweakId);
    public abstract void Revert(BackupStore b, string tweakId);
    public virtual bool CanRevert => true;
}

// ───────────────────────── Registro ─────────────────────────

public sealed class RegAction : TweakAction
{
    public string Path { get; }
    public string Name { get; }
    public RegistryValueKind Kind { get; }
    public object Value { get; }
    /// <summary>Valore di Windows "di fabbrica": null = valore assente.</summary>
    public object? Default { get; }

    public RegAction(string path, string name, object value, object? def = null, RegistryValueKind kind = RegistryValueKind.DWord)
    { Path = path; Name = name; Value = value; Default = def; Kind = kind; }

    public static RegAction Dword(string path, string name, int value, int? def = null) => new(path, name, value, def, RegistryValueKind.DWord);
    public static RegAction Str(string path, string name, string value, string? def = null) => new(path, name, value, def, RegistryValueKind.String);

    public override string Key => $"reg:{Path}\\{Name}";
    public override string Describe() => $"{Path}\\{Name} = {(Value is string[] a ? string.Join(" | ", a) : Value)}";

    public static (RegistryKey root, string sub) Split(string path)
    {
        var i = path.IndexOf('\\');
        var hive = path[..i].ToUpperInvariant();
        var sub = path[(i + 1)..];
        var root = hive switch
        {
            "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64),
            "HKCU" or "HKEY_CURRENT_USER" => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64),
            "HKCR" => RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64),
            "HKU" => RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64),
            _ => throw new ArgumentException("hive " + hive),
        };
        return (root, sub);
    }

    public static object? Read(string path, string name)
    {
        var (root, sub) = Split(path);
        using (root)
        using (var k = root.OpenSubKey(sub, false))
            return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    static string Norm(object? v) => v switch
    {
        null => "<null>",
        byte[] b => Convert.ToHexString(b),
        string[] a => string.Join("|", a),
        int i => unchecked((uint)i).ToString(),
        long l => unchecked((ulong)l).ToString(),
        _ => v.ToString() ?? "",
    };

    public override bool? IsApplied(SystemSnapshot s) => Norm(Read(Path, Name)) == Norm(Value);

    void Write(object? v, RegistryValueKind kind)
    {
        var (root, sub) = Split(Path);
        using (root)
        {
            if (v is null)
            {
                using var k = root.OpenSubKey(sub, true);
                k?.DeleteValue(Name, false);
            }
            else
            {
                using var k = root.CreateSubKey(sub, true);
                k.SetValue(Name, v, kind);
            }
        }
    }

    /// <summary>Valore attuale in forma salvabile per il ripristino (null = valore assente). Funziona con qualsiasi percorso, anche un hive caricato.</summary>
    public static string? Snapshot(string path, string name)
    {
        var cur = Read(path, name);
        if (cur is null) return null;
        var (root, sub) = Split(path);
        using (root) using (var k = root.OpenSubKey(sub)) return JsonSerializer.Serialize(new SavedReg(k!.GetValueKind(name), Norm(cur), cur is string s ? s : null));
    }

    public override void Apply(BackupStore b, string tweakId)
    {
        b.Remember(tweakId, Key, Snapshot(Path, Name));
        Write(Value, Kind);
    }

    public override void Revert(BackupStore b, string tweakId)
    {
        if (b.TryGet(tweakId, Key, out var saved))
        {
            if (saved is null) { Write(null, Kind); return; }
            var r = JsonSerializer.Deserialize<SavedReg>(saved)!;
            object v = r.Kind switch
            {
                RegistryValueKind.DWord => unchecked((int)uint.Parse(r.Text)),
                RegistryValueKind.QWord => unchecked((long)ulong.Parse(r.Text)),
                RegistryValueKind.Binary => Convert.FromHexString(r.Text),
                RegistryValueKind.MultiString => r.Text.Split('|'),
                _ => r.Str ?? r.Text,
            };
            Write(v, r.Kind);
        }
        else Write(Default, Kind);
    }

    sealed record SavedReg(RegistryValueKind Kind, string Text, string? Str);
}

// ───────────────────────── Servizi ─────────────────────────

/// <summary>Tipo di avvio di un servizio: 2 automatico, 3 manuale, 4 disabilitato.</summary>
public sealed class ServiceAction : TweakAction
{
    public string Service { get; }
    public int Start { get; }
    public int DefaultStart { get; }
    public ServiceAction(string service, int start, int defaultStart) { Service = service; Start = start; DefaultStart = defaultStart; }

    string RegPath => $@"HKLM\SYSTEM\CurrentControlSet\Services\{Service}";
    public override string Key => "svc:" + Service;
    public override string Describe() => $"servizio {Service} → {StartName(Start)}";
    public static string StartName(int s) => s switch { 0 => "boot", 1 => "sistema", 2 => "automatico", 3 => "manuale", 4 => "disabilitato", _ => s.ToString() };

    public static int? ReadStart(string svc)
    {
        var v = RegAction.Read($@"HKLM\SYSTEM\CurrentControlSet\Services\{svc}", "Start");
        return v is int i ? i : null;
    }

    public override bool? IsApplied(SystemSnapshot s)
    {
        var cur = ReadStart(Service);
        if (cur is null) return null;
        return Start == 4 ? cur == 4 : cur == Start;
    }

    public static void SetStart(string svc, int start)
    {
        var mode = start switch { 2 => "auto", 3 => "demand", 4 => "disabled", _ => null };
        CmdResult r = mode is null ? new CmdResult(1, "", "") : Sys.Run("sc.exe", $"config \"{svc}\" start= {mode}", 30_000, System.Text.Encoding.Default);
        if (!r.Ok || ReadStart(svc) != start)
        {
            // Alcuni servizi rifiutano sc config: scrivo direttamente il registro, poi come SYSTEM.
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{svc}", true);
                k?.SetValue("Start", start, RegistryValueKind.DWord);
            }
            catch
            {
                Sys.PsAsSystem($"Set-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Services\\{svc}' -Name Start -Value {start} -Type DWord");
            }
            if (ReadStart(svc) != start) throw new InvalidOperationException(L.F("Impossibile impostare {0}: {1}", svc, r));
        }
        if (start == 4)
            Sys.Run("sc.exe", $"stop \"{svc}\"", 30_000, System.Text.Encoding.Default);
    }

    static bool IsRunning(string svc)
    {
        try { using var sc = new System.ServiceProcess.ServiceController(svc); return sc.Status == System.ServiceProcess.ServiceControllerStatus.Running; }
        catch { return false; }
    }

    public override void Apply(BackupStore b, string tweakId)
    {
        b.Remember(tweakId, Key, ReadStart(Service)?.ToString());
        b.Remember(tweakId, Key + ":running", IsRunning(Service) ? "1" : "0");
        SetStart(Service, Start);
    }

    public override void Revert(BackupStore b, string tweakId)
    {
        var target = b.TryGet(tweakId, Key, out var v) && int.TryParse(v, out var i) ? i : DefaultStart;
        if (ReadStart(Service) is null) return;
        SetStart(Service, target);
        // se era in esecuzione prima della modifica, lo riavvio (o se è automatico)
        var wasRunning = b.TryGet(tweakId, Key + ":running", out var r) ? r == "1" : target == 2;
        if (wasRunning && !IsRunning(Service))
            Sys.Run("sc.exe", $"start \"{Service}\"", 30_000, System.Text.Encoding.Default);
    }
}

// ───────────────────────── Attività pianificate ─────────────────────────

public sealed class TaskAction : TweakAction
{
    public string TaskPath { get; }
    public TaskAction(string path) { TaskPath = path; }
    public override string Key => "task:" + TaskPath;
    public override string Describe() => $"disattiva attività {TaskPath}";

    public override bool? IsApplied(SystemSnapshot s)
    {
        var t = s.GetTask(TaskPath);
        return t is null ? null : !t.Value;
    }

    static void SetEnabled(string path, bool en)
    {
        var r = Sys.Run("schtasks.exe", $"/Change /TN \"{path}\" /{(en ? "ENABLE" : "DISABLE")}", 30_000, System.Text.Encoding.Default);
        if (!r.Ok)
        {
            var r2 = Sys.PsAsSystem($"schtasks.exe /Change /TN '{path}' /{(en ? "ENABLE" : "DISABLE")}");
            if (!r2.Ok || r2.Out.Contains("ERRORE") || r2.Out.Contains("ERROR")) throw new InvalidOperationException(L.F("attività {0}: {1} {2}", path, r.Err.Trim(), r2.Out.Trim()));
        }
    }

    public override void Apply(BackupStore b, string tweakId) { b.Remember(tweakId, Key, "enabled"); SetEnabled(TaskPath, false); }
    public override void Revert(BackupStore b, string tweakId) => SetEnabled(TaskPath, true);
}

// ───────────────────────── App Appx ─────────────────────────

public sealed class AppxAction : TweakAction
{
    public string Package { get; }
    public AppxAction(string package) { Package = package; }
    public override string Key => "appx:" + Package;
    public override string Describe() => $"rimuovi app {Package}";
    public override bool CanRevert => false;

    public override bool? IsApplied(SystemSnapshot s) => !s.AppxPresent(Package);

    public override void Apply(BackupStore b, string tweakId)
    {
        var p = Package.Replace("'", "''");
        var r = Sys.Ps($@"
$ErrorActionPreference='Continue'
Get-AppxPackage -AllUsers -Name '{p}' | ForEach-Object {{ try {{ Remove-AppxPackage -Package $_.PackageFullName -AllUsers -ErrorAction Stop }} catch {{ Remove-AppxPackage -Package $_.PackageFullName -ErrorAction SilentlyContinue }} }}
Get-AppxProvisionedPackage -Online | Where-Object DisplayName -like '{p}' | ForEach-Object {{ Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName -AllUsers -ErrorAction SilentlyContinue | Out-Null }}
if (Get-AppxPackage -AllUsers -Name '{p}') {{ 'STILL' }} else {{ 'GONE' }}");
        if (!r.Out.Contains("GONE")) throw new InvalidOperationException(L.F("{0} non rimosso: {1}", Package, r.Err.Trim()));
    }

    public override void Revert(BackupStore b, string tweakId) { }
}

// ───────────────────────── Capability e funzionalità opzionali ─────────────────────────

public sealed class CapabilityAction : TweakAction
{
    public string Prefix { get; }
    public CapabilityAction(string prefix) { Prefix = prefix; }
    public override string Key => "cap:" + Prefix;
    public override string Describe() => $"rimuovi funzionalità facoltativa {Prefix}";

    public override bool? IsApplied(SystemSnapshot s)
    {
        var st = s.CapabilityState(Prefix);
        return st is null ? null : st != "Installed";
    }

    public override void Apply(BackupStore b, string tweakId)
    {
        b.Remember(tweakId, Key, "Installed");
        var r = Sys.Ps($"Get-WindowsCapability -Online | Where-Object {{ $_.Name -like '{Prefix}*' -and $_.State -eq 'Installed' }} | Remove-WindowsCapability -Online | Out-Null; 'ok'");
        if (!r.Ok) throw new InvalidOperationException(r.Err);
    }

    public override void Revert(BackupStore b, string tweakId)
    {
        var r = Sys.Ps($"Get-WindowsCapability -Online | Where-Object {{ $_.Name -like '{Prefix}*' }} | Add-WindowsCapability -Online | Out-Null; 'ok'");
        if (!r.Ok) throw new InvalidOperationException(L.T("Reinstallazione non riuscita (serve Windows Update attivo): ") + r.Err);
    }
}

public sealed class FeatureAction : TweakAction
{
    public string Feature { get; }
    public FeatureAction(string f) { Feature = f; }
    public override string Key => "feat:" + Feature;
    public override string Describe() => $"disattiva funzionalità Windows {Feature}";

    public override bool? IsApplied(SystemSnapshot s)
    {
        var st = s.FeatureState(Feature);
        return st is null ? null : !st.StartsWith("Enable", StringComparison.OrdinalIgnoreCase);
    }

    public override void Apply(BackupStore b, string tweakId)
    {
        b.Remember(tweakId, Key, "Enabled");
        var r = Sys.Ps($"Disable-WindowsOptionalFeature -Online -FeatureName '{Feature}' -NoRestart | Out-Null; 'ok'");
        if (!r.Ok) throw new InvalidOperationException(r.Err);
    }

    public override void Revert(BackupStore b, string tweakId)
    {
        var r = Sys.Ps($"Enable-WindowsOptionalFeature -Online -FeatureName '{Feature}' -All -NoRestart | Out-Null; 'ok'");
        if (!r.Ok) throw new InvalidOperationException(r.Err);
    }
}

// ───────────────────────── Script personalizzato ─────────────────────────

/// <summary>Azione con script PowerShell: check deve stampare 1 (applicato), 0 (no) o NA (assente).</summary>
public sealed class ScriptAction : TweakAction
{
    readonly string _id, _desc, _check, _apply;
    readonly string? _revert;
    public ScriptAction(string id, string desc, string check, string apply, string? revert = null)
    { _id = id; _desc = desc; _check = check; _apply = apply; _revert = revert; }

    public override string Key => "ps:" + _id;
    public override string Describe() => _desc;
    public override bool CanRevert => _revert is not null;

    public override bool? IsApplied(SystemSnapshot s)
    {
        var r = Sys.Ps(_check, 120_000);
        var o = r.Out.Trim();
        if (o.EndsWith("NA")) return null;
        return o.EndsWith("1");
    }

    public override void Apply(BackupStore b, string tweakId)
    {
        b.Remember(tweakId, Key, "0");
        var r = Sys.Ps(_apply);
        if (!r.Ok) throw new InvalidOperationException(r.Err.Trim());
    }

    public override void Revert(BackupStore b, string tweakId)
    {
        if (_revert is null) return;
        var r = Sys.Ps(_revert);
        if (!r.Ok) throw new InvalidOperationException(r.Err.Trim());
    }
}

// ───────────────────────── Fotografia dello stato del sistema ─────────────────────────

/// <summary>Legge in blocco le informazioni lente (app, funzionalità, attività) una volta sola per scansione.</summary>
public sealed class SystemSnapshot
{
    Lazy<HashSet<string>> _appx = new(LoadAppx);
    Lazy<Dictionary<string, string>> _caps = new(() => LoadKv("Get-WindowsCapability -Online | % { $_.Name + '=' + $_.State }"));
    Lazy<Dictionary<string, string>> _feats = new(() => LoadKv("Get-WindowsOptionalFeature -Online | % { $_.FeatureName + '=' + $_.State }"));
    readonly Dictionary<string, bool?> _tasks = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();

    public void Invalidate()
    {
        _appx = new(LoadAppx);
        _caps = new(() => LoadKv("Get-WindowsCapability -Online | % { $_.Name + '=' + $_.State }"));
        _feats = new(() => LoadKv("Get-WindowsOptionalFeature -Online | % { $_.FeatureName + '=' + $_.State }"));
        lock (_gate) _tasks.Clear();
    }

    public bool AppxPresent(string pattern)
    {
        var set = _appx.Value;
        if (pattern.Contains('*'))
        {
            var rx = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return set.Any(rx.IsMatch);
        }
        return set.Contains(pattern);
    }

    static HashSet<string> LoadAppx()
    {
        var script = Sys.IsAdmin
            ? "$a=@(Get-AppxPackage -AllUsers | % Name); $b=@(Get-AppxProvisionedPackage -Online | % DisplayName); ($a+$b) | Sort-Object -Unique"
            : "Get-AppxPackage | % Name";
        var r = Sys.Ps(script);
        return new HashSet<string>(r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
    }

    public string? CapabilityState(string prefix)
    {
        var caps = _caps.Value;
        var m = caps.FirstOrDefault(kv => kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (m.Key is null) return null;
        // se una qualsiasi variante è installata la consideriamo installata
        return caps.Any(kv => kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && kv.Value == "Installed") ? "Installed" : m.Value;
    }

    public string? FeatureState(string name) => _feats.Value.TryGetValue(name, out var v) ? v : null;

    static Dictionary<string, string> LoadKv(string script)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Sys.IsAdmin) return d;
        var r = Sys.Ps(script);
        foreach (var line in r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = line.LastIndexOf('=');
            if (i > 0) d[line[..i]] = line[(i + 1)..];
        }
        return d;
    }

    /// <summary>true = attività abilitata, false = disabilitata, null = non esiste.</summary>
    public bool? GetTask(string path)
    {
        lock (_gate)
        {
            if (_tasks.TryGetValue(path, out var v)) return v;
            try
            {
                using var t = TaskService.Instance.GetTask(path);
                v = t?.Enabled;
            }
            catch { v = null; }
            _tasks[path] = v;
            return v;
        }
    }

    /// <summary>Precarica in parallelo le parti lente.</summary>
    public void Warmup()
    {
        Parallel.Invoke(
            () => AppxPresent("__warm__"),
            () => CapabilityState("__warm__"),
            () => FeatureState("__warm__"));
    }
}
