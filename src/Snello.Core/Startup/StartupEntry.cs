namespace Snello.Core;

/// <summary>Dove è registrato un programma che parte all'avvio.</summary>
public enum StartupKind
{
    RunUser,
    RunMachine,
    RunMachine32,
    RunOnceUser,
    RunOnceMachine,
    StartupFolderUser,
    StartupFolderCommon,
    ScheduledTask,
    Service,
}

/// <summary>Una voce di avvio automatico.</summary>
public sealed class StartupEntry
{
    /// <summary>Identificativo stabile (es. "RunUser|Steam"). Per le voci eliminate è l'id del backup.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Riga di comando così com'è registrata.</summary>
    public string Command { get; set; } = "";
    /// <summary>Percorso del programma ricavato dalla riga di comando (variabili espanse).</summary>
    public string? FilePath { get; set; }
    public bool FileExists { get; set; }
    public string? Publisher { get; set; }
    public string? FileDescription { get; set; }
    public StartupKind Kind { get; set; }
    /// <summary>Descrizione in italiano di dove si trova la voce.</summary>
    public string LocationText { get; set; } = "";
    /// <summary>Stato reale (lo stesso che mostra Gestione attività).</summary>
    public bool Enabled { get; set; }
    public bool IsMicrosoft { get; set; }
    /// <summary>Per modificarla servono i permessi di amministratore.</summary>
    public bool NeedsAdmin { get; set; }

    public override string ToString() => $"{(Enabled ? "ON " : "OFF")} {Id} ({LocationText})";
}
