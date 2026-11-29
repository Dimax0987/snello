using System.Text.Json;

namespace Snello.Core;

/// <summary>Voce eliminata da Snello, con tutto il necessario per rimetterla com'era.</summary>
internal sealed class DeletedStartupRecord
{
    public string BackupId { get; set; } = "";
    public DateTime DeletedAt { get; set; }
    public string OriginalId { get; set; } = "";
    public StartupKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string Command { get; set; } = "";
    public string? FilePath { get; set; }
    public string? Publisher { get; set; }
    public string? FileDescription { get; set; }
    public bool IsMicrosoft { get; set; }
    public bool Enabled { get; set; }
    public bool NeedsAdmin { get; set; }
    public string LocationText { get; set; } = "";

    // Registro (Run / RunOnce)
    public string? ValueName { get; set; }
    public string? ValueData { get; set; }
    public bool ValueExpand { get; set; }
    /// <summary>Byte StartupApproved (esadecimale) se presenti.</summary>
    public string? ApprovedHex { get; set; }

    // Cartella Esecuzione automatica
    public string? OriginalFile { get; set; }
    public string? BackupFile { get; set; }

    // Attività pianificata
    public string? TaskPath { get; set; }
    public string? TaskXml { get; set; }
}

/// <summary>Stato persistente del gestore avvio (voci eliminate, servizi disattivati).</summary>
internal sealed class StartupState
{
    public List<DeletedStartupRecord> Deleted { get; set; } = new();
    /// <summary>Servizi disattivati da Snello: nome → tipo di avvio originale per sc.exe ("auto" o "delayed-auto").</summary>
    public Dictionary<string, string> DisabledServices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    static readonly object Gate = new();
    static string? _dir;

    /// <summary>Cartella dati: quella di Snello (ProgramData) se scrivibile, altrimenti LocalAppData.</summary>
    public static string Dir
    {
        get
        {
            if (_dir is not null) return _dir;
            foreach (var d in new[] { Log.Dir, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Snello") })
            {
                try
                {
                    Directory.CreateDirectory(d);
                    var f = Path.Combine(d, "startup-state.json");
                    if (File.Exists(f)) { using (File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) { } }
                    else { var probe = Path.Combine(d, $"probe_{Guid.NewGuid():N}.tmp"); File.WriteAllText(probe, ""); File.Delete(probe); }
                    return _dir = d;
                }
                catch { }
            }
            return _dir = Log.Dir;
        }
    }

    static string FilePath => Path.Combine(Dir, "startup-state.json");
    public static string BackupFilesDir => Path.Combine(Dir, "StartupBackup");

    public static StartupState Load()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonSerializer.Deserialize<StartupState>(File.ReadAllText(FilePath)) ?? new();
                    s.DisabledServices = new(s.DisabledServices, StringComparer.OrdinalIgnoreCase);
                    return s;
                }
            }
            catch (Exception ex) { Log.Warn("startup-state.json illeggibile: " + ex.Message); }
            return new();
        }
    }

    public void Save()
    {
        lock (Gate)
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, true);
        }
    }
}
