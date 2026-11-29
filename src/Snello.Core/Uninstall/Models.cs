namespace Snello.Core;

/// <summary>Un programma installato (Win32 dal registro oppure app dello Store).</summary>
public sealed class InstalledApp
{
    /// <summary>Identificatore stabile: percorso della chiave di registro, oppure "appx:" + PackageFullName.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Publisher { get; set; }
    public string? Version { get; set; }
    public DateTime? InstallDate { get; set; }
    public long SizeBytes { get; set; }
    public string? UninstallString { get; set; }
    public string? QuietUninstallString { get; set; }
    public string? InstallLocation { get; set; }
    public string? IconPath { get; set; }
    public bool IsStoreApp { get; set; }
    public string? PackageFullName { get; set; }
    /// <summary>Percorso completo della chiave Uninstall (es. HKEY_LOCAL_MACHINE\SOFTWARE\...\Uninstall\{GUID}).</summary>
    public string? RegistryKey { get; set; }
    public bool IsSystemComponent { get; set; }

    /// <summary>True se è un pacchetto Windows Installer (MSI).</summary>
    public bool IsMsi { get; set; }
    /// <summary>Codice prodotto MSI ({GUID}) se noto.</summary>
    public string? MsiProductCode { get; set; }
    /// <summary>Altre chiavi Uninstall unite a questa (duplicati).</summary>
    public List<string> MergedKeys { get; } = new();

    public string SizeText => SizeBytes > 0 ? Sys.FormatSize(SizeBytes) : "";
    public override string ToString() => $"{Name} {Version}".Trim();
}

public sealed record UninstallResult(bool Success, int ExitCode, string? Message);

public enum LeftoverKind { Folder, File, RegistryKey, RegistryValue, StartupEntry, ScheduledTask, Service }

/// <summary>Un residuo trovato dopo la disinstallazione.</summary>
public sealed class Leftover
{
    public LeftoverKind Kind { get; set; }
    /// <summary>Cartella/file, chiave di registro, percorso dell'attività pianificata o nome del servizio.</summary>
    public string Path { get; set; } = "";
    /// <summary>Per RegistryValue e StartupEntry nel registro: nome del valore (null = la chiave intera / un file).</summary>
    public string? ValueName { get; set; }
    public long SizeBytes { get; set; }
    /// <summary>Spiegazione in italiano del perché è considerato un residuo.</summary>
    public string Reason { get; set; } = "";
    public bool Selected { get; set; }
    /// <summary>0-100: quanto siamo sicuri che appartenga al programma rimosso.</summary>
    public int Confidence { get; set; }

    /// <summary>Impostato da DeleteLeftovers.</summary>
    public bool Deleted { get; set; }
    /// <summary>Impostato da DeleteLeftovers se l'eliminazione non è riuscita.</summary>
    public string? Error { get; set; }

    public string DisplayPath => ValueName is null ? Path : $"{Path} → {(ValueName.Length == 0 ? L.T("(predefinito)") : ValueName)}";
    public string SizeText => SizeBytes > 0 ? Sys.FormatSize(SizeBytes) : "";
    public override string ToString() => $"[{Kind}] {DisplayPath} ({Confidence}%) {Reason}";
}

/// <summary>Un problema trovato dal pulitore del registro.</summary>
public sealed class RegIssue
{
    public string Id { get; set; } = "";
    /// <summary>Categoria in italiano.</summary>
    public string Category { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Percorso completo della chiave (HKEY_...\...).</summary>
    public string KeyPath { get; set; } = "";
    /// <summary>Nome del valore da eliminare; null = eliminare la chiave intera.</summary>
    public string? ValueName { get; set; }
    public bool Selected { get; set; } = true;
    /// <summary>Il file o la cartella mancante che rende la voce inutile.</summary>
    public string? MissingPath { get; set; }
    /// <summary>Impostato da Fix: true se la voce è stata rimossa.</summary>
    public bool Fixed { get; set; }
    /// <summary>Impostato da Fix se la voce non è stata rimossa (es. accesso negato).</summary>
    public string? Error { get; set; }

    internal RegCheck Check { get; set; }
    public override string ToString() => $"[{Category}] {KeyPath}{(ValueName is null ? "" : " → " + ValueName)} :: {Description}";
}

internal enum RegCheck { UninstallEntry, AppPath, RunValue, ValueNameIsPath, MuiCacheName, ValueDataIsPath }
