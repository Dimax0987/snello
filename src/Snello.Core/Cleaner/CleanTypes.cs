namespace Snello.Core;

/// <summary>Una voce della pulizia (es. "File temporanei utente", "Cache di Chrome").</summary>
public sealed class CleanItem
{
    public string Id { get; internal init; } = "";
    public string Group { get; internal init; } = "";
    public string Title { get; internal init; } = "";
    public string Description { get; internal init; } = "";
    public bool DefaultSelected { get; internal init; }
    public Risk Risk { get; internal init; } = Risk.Safe;
    public string? Warning { get; internal init; }
    public bool NeedsAdmin { get; internal init; }

    internal Func<CancellationToken, CleanScan> ScanFn { get; init; } = _ => new CleanScan(-1, 0, false, null);
    internal Func<CancellationToken, CleanResult> CleanFn { get; init; } = _ => new CleanResult(0, 0, 0, "Non implementato");
    internal Func<string> PlanFn { get; init; } = () => "";

    public override string ToString() => $"{Id} ({Group}: {Title})";
}

/// <summary>
/// Risultato dell'analisi. Available=false se l'app/il browser non è installato.
/// Bytes=-1 quando la dimensione non è stimabile (es. DISM).
/// </summary>
public sealed record CleanScan(long Bytes, int Files, bool Available, string? Note);

/// <summary>Risultato della pulizia.</summary>
public sealed record CleanResult(long FreedBytes, int Deleted, int Skipped, string? Error);
