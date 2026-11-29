using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Text;

namespace Snello.Core;

/// <summary>
/// Una cartella "radice" da cui eliminare file. La radice stessa non viene mai eliminata.
/// </summary>
internal sealed record SweepTarget(string Root)
{
    /// <summary>Pattern sul nome del file (es. "*.log", "thumbcache_*.db"); null = tutti i file.</summary>
    public string[]? Patterns { get; init; }
    /// <summary>Scende nelle sottocartelle (mai attraverso junction/symlink).</summary>
    public bool Recursive { get; init; } = true;
    /// <summary>Elimina solo file (e cartelle vuote) non modificati da almeno questo tempo.</summary>
    public TimeSpan? MinAge { get; init; }
    /// <summary>Nomi file da non toccare mai (pattern).</summary>
    public string[]? Exclude { get; init; }
    /// <summary>
    /// Rimuove le sottocartelle rimaste vuote. Di default solo quando si eliminano tutti i file
    /// (Patterns == null): con un filtro le cartelle potrebbero servire a chi scrive i log.
    /// </summary>
    public bool? RemoveEmptyDirs { get; init; }

    internal bool ShouldRemoveEmptyDirs => RemoveEmptyDirs ?? Patterns == null;

    internal bool NameMatches(string name)
    {
        if (Exclude != null && Exclude.Any(p => FileSystemName.MatchesSimpleExpression(p, name, ignoreCase: true))) return false;
        return Patterns == null || Patterns.Any(p => FileSystemName.MatchesSimpleExpression(p, name, ignoreCase: true));
    }

    public string Describe()
    {
        var sb = new StringBuilder(Root);
        sb.Append(Patterns == null ? @"\*" : @"\{" + string.Join(",", Patterns) + "}");
        if (Recursive) sb.Append(" (ricorsivo)");
        if (MinAge is { } a) sb.Append($" (più vecchi di {a.TotalHours:0} h)");
        return sb.ToString();
    }

    /// <summary>Un singolo file con nome esatto in una cartella.</summary>
    public static SweepTarget Files(string dir, params string[] names) => new(dir) { Patterns = names, Recursive = false };
}

internal sealed record SweepStats(long Bytes, int Files, int Skipped, int RootsFound);

/// <summary>
/// Motore di eliminazione: elenca/elimina il CONTENUTO delle radici, senza mai seguire
/// reparse point (junction, symlink, mount point), senza mai uscire dalle radici e
/// saltando in silenzio i file bloccati o inaccessibili.
/// </summary>
internal static class FileSweeper
{
    static readonly EnumerationOptions Opts = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    public static SweepStats Measure(IEnumerable<SweepTarget> targets, CancellationToken ct) => Run(targets, delete: false, ct);
    public static SweepStats Delete(IEnumerable<SweepTarget> targets, CancellationToken ct) => Run(targets, delete: true, ct);

    public static bool AnyRootExists(IEnumerable<SweepTarget> targets) => targets.Any(t => SafeDirExists(t.Root));

    static bool SafeDirExists(string p) { try { return Directory.Exists(p); } catch { return false; } }

    sealed class Ctx(bool delete, CancellationToken ct)
    {
        public readonly bool DeleteMode = delete;
        public readonly CancellationToken Ct = ct;
        public readonly HashSet<string> Seen = new(StringComparer.OrdinalIgnoreCase);
        public readonly DateTime NowUtc = DateTime.UtcNow;
        public long Bytes;
        public int Files, Skipped, Roots;
    }

    static SweepStats Run(IEnumerable<SweepTarget> targets, bool delete, CancellationToken ct)
    {
        var ctx = new Ctx(delete, ct);
        foreach (var t in targets)
        {
            ct.ThrowIfCancellationRequested();
            try { RunTarget(t, ctx); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { ctx.Skipped++; Log.Warn($"Pulizia: errore su {t.Root}: {ex.Message}"); }
        }
        return new SweepStats(ctx.Bytes, ctx.Files, ctx.Skipped, ctx.Roots);
    }

    static void RunTarget(SweepTarget t, Ctx ctx)
    {
        if (string.IsNullOrWhiteSpace(t.Root)) return;
        var root = Normalize(t.Root);
        if (root == null) return;
        // Mai pulire la radice di un'unità o cartelle "troppo corte" per un errore di configurazione.
        if (root.Length <= 3 || Path.GetPathRoot(root)?.TrimEnd('\\').Length == root.Length) return;
        var di = new DirectoryInfo(root);
        if (!di.Exists) return;
        if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            Log.Warn($"Pulizia: {root} è un collegamento (junction/symlink), saltato");
            ctx.Skipped++;
            return;
        }
        ctx.Roots++;
        Walk(t, root + "\\", di, ctx);
    }

    /// <summary>Ritorna true se la cartella è stata svuotata completamente.</summary>
    static bool Walk(SweepTarget t, string rootPrefix, DirectoryInfo dir, Ctx ctx)
    {
        ctx.Ct.ThrowIfCancellationRequested();
        List<FileSystemInfo> entries;
        try { entries = dir.EnumerateFileSystemInfos("*", Opts).ToList(); }
        catch { ctx.Skipped++; return false; }

        bool allGone = true;
        foreach (var e in entries)
        {
            ctx.Ct.ThrowIfCancellationRequested();
            FileAttributes attr;
            try { attr = e.Attributes; } catch { allGone = false; continue; }

            // Sicurezza: tutto deve stare dentro la radice.
            if (!e.FullName.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) { allGone = false; ctx.Skipped++; continue; }

            if ((attr & FileAttributes.ReparsePoint) != 0)
            {
                // Junction / symlink / mount point: non si segue e non si tocca.
                allGone = false;
                if (ctx.DeleteMode) ctx.Skipped++;
                continue;
            }

            if (e is DirectoryInfo sub)
            {
                if (!t.Recursive) { allGone = false; continue; }
                bool emptied = Walk(t, rootPrefix, sub, ctx);
                if (ctx.DeleteMode && emptied && t.ShouldRemoveEmptyDirs && OldEnough(sub, t, ctx))
                {
                    try { sub.Delete(false); } catch { allGone = false; }
                }
                else allGone = false;
            }
            else if (e is FileInfo f)
            {
                if (!t.NameMatches(f.Name) || !OldEnough(f, t, ctx)) { allGone = false; continue; }
                if (!ctx.Seen.Add(f.FullName)) { allGone = false; continue; }
                long len;
                try { len = f.Length; } catch { len = 0; }
                if (!ctx.DeleteMode) { ctx.Bytes += len; ctx.Files++; continue; }
                if (TryDeleteFile(f)) { ctx.Bytes += len; ctx.Files++; }
                else { ctx.Skipped++; allGone = false; }
            }
        }
        return allGone;
    }

    static bool OldEnough(FileSystemInfo fi, SweepTarget t, Ctx ctx)
    {
        if (t.MinAge is not { } age) return true;
        try
        {
            var last = fi.LastWriteTimeUtc > fi.CreationTimeUtc ? fi.LastWriteTimeUtc : fi.CreationTimeUtc;
            return ctx.NowUtc - last >= age;
        }
        catch { return false; }
    }

    static bool TryDeleteFile(FileInfo f)
    {
        try
        {
            var a = f.Attributes;
            if ((a & FileAttributes.ReadOnly) != 0) f.Attributes = a & ~FileAttributes.ReadOnly;
            f.Delete();
            f.Refresh();
            return !f.Exists;
        }
        catch { return false; }
    }

    /// <summary>Percorso completo, lungo (niente nomi 8.3 tipo TEMP~1) e senza separatore finale.</summary>
    internal static string? Normalize(string path)
    {
        try
        {
            var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
            var sb = new StringBuilder(1024);
            uint n = GetLongPathName(full, sb, (uint)sb.Capacity);
            if (n > 0 && n < sb.Capacity) full = sb.ToString();
            return full.TrimEnd('\\', '/');
        }
        catch { return null; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetLongPathName(string shortPath, StringBuilder longPath, uint bufferSize);
}
