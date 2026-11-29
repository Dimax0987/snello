using System.Text.Json;

namespace Snello.Core;

/// <summary>Preferenze del programma, salvate in %ProgramData%\Snello\settings.json.</summary>
public sealed class AppSettings
{
    public bool CreateRestorePoint { get; set; } = true;
    public bool FirstRunDone { get; set; }
    public string Theme { get; set; } = "system"; // system | light | dark
    /// <summary>Lingua dell'interfaccia: auto (quella di Windows) | it | en.</summary>
    public string Language { get; set; } = "auto";
    /// <summary>Windows Update acceso con "Aggiorna adesso" e da rispegnere.</summary>
    public bool WuTemporarilyOn { get; set; }

    static string FilePath => Path.Combine(Log.Dir, "settings.json");
    public static AppSettings Current { get; } = Load();

    static AppSettings Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new(); } catch { }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Log.Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

/// <summary>
/// Configurazione esportabile: si imposta tutto una volta e si riapplica su un altro PC
/// (snello-cli import config.json al primo avvio).
/// </summary>
public sealed class SnelloConfig
{
    public int Version { get; set; } = 1;
    public DateTime Created { get; set; } = DateTime.Now;
    /// <summary>Id modifica → true (applicata) / false (non applicata).</summary>
    public Dictionary<string, bool> Tweaks { get; set; } = new();
    /// <summary>Id impostazione Defender → valore.</summary>
    public Dictionary<string, JsonElement> Defender { get; set; } = new();
    public string? WindowsUpdate { get; set; } // "on" | "off" | null = non toccare

    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    public static SnelloConfig Capture(bool includeDefender = true)
    {
        var snap = new SystemSnapshot();
        snap.Warmup();
        var c = new SnelloConfig();
        foreach (var t in Catalog.All)
        {
            var st = t.Check(snap);
            if (st is TweakState.Applied or TweakState.NotApplied) c.Tweaks[t.Id] = st == TweakState.Applied;
        }
        if (includeDefender)
        {
            try
            {
                foreach (var kv in Core.Defender.Read())
                    if (kv.Value is not null) c.Defender[kv.Key] = JsonSerializer.SerializeToElement(kv.Value);
            }
            catch (Exception ex) { Log.Warn("export Defender: " + ex.Message); }
        }
        c.WindowsUpdate = Core.WindowsUpdate.GetState() == WuState.Off ? "off" : "on";
        return c;
    }

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Opt));
    public static SnelloConfig Load(string path) => JsonSerializer.Deserialize<SnelloConfig>(File.ReadAllText(path))
        ?? throw new InvalidDataException("file di configurazione non valido");

    /// <summary>Applica la configurazione. Restituisce l'elenco degli errori (vuoto = tutto ok).</summary>
    /// <summary>
    /// Solo le impostazioni dell'utente corrente (HKCU): eseguito al primo accesso di ogni utente (Active Setup),
    /// perché le modifiche fatte come SYSTEM non arrivano nei profili nuovi.
    /// </summary>
    public List<string> ApplyUserOnly()
    {
        var errors = new List<string>();
        var scratch = new BackupStore();
        foreach (var (id, want) in Tweaks)
        {
            if (!want || Catalog.Find(id) is not { } t) continue;
            foreach (var a in t.Actions)
            {
                try
                {
                    // HKCU\Software\Policies è scrivibile solo dagli amministratori: lo imposta ApplyDefaultUser
                    if (a is RegAction r && r.Path.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase)
                        && (Sys.IsAdmin || !r.Path.Contains(@"\Policies\", StringComparison.OrdinalIgnoreCase)) && r.IsApplied(null!) != true)
                        r.Apply(scratch, id);
                    else if (a is ScriptAction && a.Key == "ps:classic_menu" && a.IsApplied(null!) != true)
                        a.Apply(scratch, id);
                }
                catch (Exception ex) { errors.Add($"{id}: {ex.Message}"); }
            }
        }
        Log.Info($"Impostazioni utente applicate per {Environment.UserName} ({errors.Count} errori)");
        return errors;
    }

    /// <summary>
    /// Scrive le impostazioni HKCU nel profilo predefinito (C:\Users\Default\NTUSER.DAT), così ogni utente creato dopo
    /// le trova già attive, comprese quelle di criterio. Da eseguire come amministratore/SYSTEM.
    /// </summary>
    public List<string> ApplyDefaultUser(string ntuser = @"C:\Users\Default\NTUSER.DAT")
    {
        var errors = new List<string>();
        const string hive = "SN_DEFUSER";
        var load = Sys.Run("reg.exe", $"load HKLM\\{hive} \"{ntuser}\"", 60_000, System.Text.Encoding.Default);
        if (!load.Ok) { errors.Add("profilo predefinito non caricato: " + (load.Out + load.Err).Trim()); return errors; }
        try
        {
            foreach (var (id, want) in Tweaks)
            {
                if (!want || Catalog.Find(id) is not { } t) continue;
                foreach (var a in t.Actions)
                {
                    try
                    {
                        if (a is RegAction r && r.Path.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase))
                        {
                            var (root, sub) = RegAction.Split($@"HKLM\{hive}\" + r.Path[5..]);
                            using (root) using (var k = root.CreateSubKey(sub, true)) k.SetValue(r.Name, r.Value, r.Kind);
                        }
                        else if (a.Key == "ps:classic_menu")
                        {
                            var (root, sub) = RegAction.Split($@"HKLM\{hive}\Software\Classes\CLSID\{{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}}\InprocServer32");
                            using (root) using (var k = root.CreateSubKey(sub, true)) k.SetValue("", "", Microsoft.Win32.RegistryValueKind.String);
                        }
                    }
                    catch (Exception ex) { errors.Add($"{id}: {ex.Message}"); }
                }
            }
        }
        finally
        {
            GC.Collect(); GC.WaitForPendingFinalizers();
            for (int i = 0; i < 5 && !Sys.Run("reg.exe", $"unload HKLM\\{hive}", 60_000, System.Text.Encoding.Default).Ok; i++) Thread.Sleep(1000);
        }
        Log.Info($"Profilo predefinito aggiornato ({errors.Count} errori)");
        return errors;
    }

    public List<string> Apply(IProgress<string>? progress = null)
    {
        var errors = new List<string>();
        var snap = new SystemSnapshot();
        snap.Warmup();
        foreach (var (id, want) in Tweaks)
        {
            var t = Catalog.Find(id);
            if (t is null) { errors.Add(L.F("{0}: sconosciuta", id)); continue; }
            var st = t.Check(snap);
            if (st == TweakState.NotPresent) continue;
            var on = st == TweakState.Applied;
            if (on == want) continue;
            if (!want && !t.CanRevert) continue;
            progress?.Report(L.T(want ? "Applico: " : "Ripristino: ") + L.T(t.Title));
            try { if (want) t.Apply(snap); else t.Revert(snap); }
            catch (Exception ex) { errors.Add($"{L.T(t.Title)}: {L.T(ex.Message)}"); }
        }
        if (Defender.Count > 0)
        {
            progress?.Report(L.T("Imposto Microsoft Defender"));
            var vals = new Dictionary<string, object>();
            foreach (var (id, el) in Defender)
            {
                if (Core.Defender.Get(id) is null) continue;
                vals[id] = el.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number => el.GetInt32(),
                    _ => el.ToString(),
                };
            }
            try
            {
                var rej = Core.Defender.Apply(vals);
                if (rej.Count > 0) errors.Add(L.F("Defender: alcune impostazioni sono bloccate dalla Protezione dalle manomissioni ({0})", rej.Count));
            }
            catch (Exception ex) { errors.Add("Defender: " + ex.Message); }
        }
        if (WindowsUpdate is "on" or "off")
        {
            var cur = Core.WindowsUpdate.GetState();
            if (WindowsUpdate == "off" && cur != WuState.Off) { progress?.Report(L.T("Spengo Windows Update")); errors.AddRange(Core.WindowsUpdate.TurnOff()); }
            if (WindowsUpdate == "on" && cur != WuState.On) { progress?.Report(L.T("Accendo Windows Update")); errors.AddRange(Core.WindowsUpdate.TurnOn()); }
        }
        return errors;
    }
}
