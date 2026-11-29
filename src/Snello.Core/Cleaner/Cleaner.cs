using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.ServiceProcess;

[assembly: InternalsVisibleTo("Snello.Cleaner.Tests")]

namespace Snello.Core;

/// <summary>
/// Pulizia stile BleachBit: file temporanei, cache di Windows, browser e app, più la pulizia
/// profonda di sistema (DISM, Pulizia disco). Ogni voce si analizza con <see cref="Scan"/> e si
/// pulisce con <see cref="Clean"/>; un errore su una voce non blocca le altre.
/// </summary>
public static partial class Cleaner
{
    public const string GroupWindows = "Windows";
    public const string GroupBrowser = "Browser";
    public const string GroupApp = "App";
    public const string GroupDeep = "Sistema profondo";

    static readonly Lazy<IReadOnlyList<CleanItem>> _items = new(Build);

    public static IReadOnlyList<CleanItem> Items => _items.Value;

    public static CleanItem? Find(string id) => Items.FirstOrDefault(i => i.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    static IReadOnlyList<CleanItem> Build()
    {
        var list = new List<CleanItem>();
        try { list.AddRange(WindowsItems()); } catch (Exception ex) { Log.Error("Cleaner: voci Windows: " + ex.Message); }
        try { list.AddRange(BrowserItems()); } catch (Exception ex) { Log.Error("Cleaner: voci Browser: " + ex.Message); }
        try { list.AddRange(AppItems()); } catch (Exception ex) { Log.Error("Cleaner: voci App: " + ex.Message); }
        try { list.AddRange(DeepItems()); } catch (Exception ex) { Log.Error("Cleaner: voci Sistema: " + ex.Message); }
        return list;
    }

    /// <summary>Analizza una voce (stima spazio e numero di file). Non modifica nulla.</summary>
    public static CleanScan Scan(CleanItem item, CancellationToken ct)
    {
        try { return item.ScanFn(ct); }
        catch (OperationCanceledException) { return new CleanScan(-1, 0, true, "Analisi annullata"); }
        catch (Exception ex)
        {
            Log.Warn($"Analisi {item.Id}: {ex.Message}");
            return new CleanScan(-1, 0, true, "Errore durante l'analisi: " + ex.Message);
        }
    }

    /// <summary>Pulisce una voce. Non lancia eccezioni: gli errori finiscono in <see cref="CleanResult.Error"/>.</summary>
    public static CleanResult Clean(CleanItem item, CancellationToken ct)
    {
        if (item.NeedsAdmin && !Sys.IsAdmin)
            return new CleanResult(0, 0, 0, "Servono i privilegi di amministratore: riavvia Snello come amministratore.");
        var sw = Stopwatch.StartNew();
        CleanResult r;
        try
        {
            ct.ThrowIfCancellationRequested();
            r = item.CleanFn(ct);
        }
        catch (OperationCanceledException) { r = new CleanResult(0, 0, 0, "Pulizia annullata"); }
        catch (Exception ex) { r = new CleanResult(0, 0, 0, ex.Message); }

        var msg = $"Pulizia {item.Id}: liberati {Sys.FormatSize(Math.Max(0, r.FreedBytes))}, eliminati {r.Deleted}, saltati {r.Skipped} ({sw.Elapsed.TotalSeconds:0.0} s)";
        if (r.Error != null) Log.Warn(msg + " - " + r.Error); else Log.Info(msg);
        return r;
    }

    /// <summary>Descrizione tecnica di cosa farebbe la pulizia (cartelle, comandi). Non modifica nulla.</summary>
    public static string Plan(CleanItem item)
    {
        try { return item.PlanFn(); } catch (Exception ex) { return "?" + ex.Message; }
    }

    // ───────────────────────── helper comuni ─────────────────────────

    internal static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    internal static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    internal static string Windir => Sys.Windir;
    internal static string SystemDrive => Path.GetPathRoot(Sys.Windir) ?? @"C:\";

    const string AdminPartialNote = "Senza privilegi di amministratore la stima è parziale.";

    /// <summary>Voce basata su file: analisi e pulizia passano dal motore sicuro <see cref="FileSweeper"/>.</summary>
    static CleanItem FileItem(string id, string group, string title, string desc,
        Func<IEnumerable<SweepTarget>> targets,
        bool def = true, Risk risk = Risk.Safe, string? warn = null, bool admin = false,
        Func<string?>? note = null,
        Func<bool>? available = null,
        Func<CancellationToken, Func<CleanResult>, CleanResult>? around = null,
        Func<string?>? refuse = null)
    {
        return new CleanItem
        {
            Id = id, Group = group, Title = title, Description = desc,
            DefaultSelected = def, Risk = risk, Warning = warn, NeedsAdmin = admin,
            ScanFn = ct =>
            {
                var t = targets().ToList();
                bool avail = available?.Invoke() ?? FileSweeper.AnyRootExists(t);
                if (!avail) return new CleanScan(0, 0, false, null);
                var s = FileSweeper.Measure(t, ct);
                var notes = new List<string>();
                if (note?.Invoke() is { } n) notes.Add(n);
                if (admin && !Sys.IsAdmin) notes.Add(AdminPartialNote);
                return new CleanScan(s.Bytes, s.Files, true, notes.Count == 0 ? null : string.Join(" ", notes));
            },
            CleanFn = ct =>
            {
                if (refuse?.Invoke() is { } why) return new CleanResult(0, 0, 0, why);
                CleanResult Core()
                {
                    var s = FileSweeper.Delete(targets(), ct);
                    return new CleanResult(s.Bytes, s.Files, s.Skipped, null);
                }
                return around != null ? around(ct, Core) : Core();
            },
            PlanFn = () => "Elimina il contenuto di:\n  " + string.Join("\n  ", targets().Select(t => t.Describe())),
        };
    }

    /// <summary>Voce che esegue un'azione (comando, API) invece di cancellare file.</summary>
    static CleanItem ActionItem(string id, string group, string title, string desc,
        Func<CancellationToken, CleanScan> scan, Func<CancellationToken, CleanResult> clean, Func<string> plan,
        bool def = false, Risk risk = Risk.Safe, string? warn = null, bool admin = false) => new()
        {
            Id = id, Group = group, Title = title, Description = desc,
            DefaultSelected = def, Risk = risk, Warning = warn, NeedsAdmin = admin,
            ScanFn = scan, CleanFn = clean, PlanFn = plan,
        };

    /// <summary>Le sottocartelle di cache tipiche di Chromium/Electron/WebView2.</summary>
    internal static readonly string[] ChromiumCacheDirs =
    [
        "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache",
        "GraphiteDawnCache", "GPUPersistentCache", "ShaderCache", "GrShaderCache", "Media Cache", "Application Cache",
        @"Service Worker\CacheStorage", @"Service Worker\ScriptCache",
    ];

    /// <summary>Per ogni base: la base stessa e le sue sottocartelle dirette (profili), con le cartelle di cache indicate.</summary>
    internal static IEnumerable<SweepTarget> CacheDirsUnder(IEnumerable<string> bases, IEnumerable<string> cacheNames)
    {
        var names = cacheNames.ToArray();
        foreach (var b in bases)
        {
            if (!Directory.Exists(b)) continue;
            var candidates = new List<string> { b };
            candidates.AddRange(SafeSubdirs(b));
            foreach (var c in candidates)
                foreach (var n in names)
                {
                    var p = Path.Combine(c, n);
                    if (Directory.Exists(p)) yield return new SweepTarget(p);
                }
        }
    }

    /// <summary>Sottocartelle dirette, escludendo junction/symlink.</summary>
    internal static IEnumerable<string> SafeSubdirs(string dir)
    {
        try
        {
            return new DirectoryInfo(dir)
                .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Select(d => d.FullName).ToList();
        }
        catch { return []; }
    }

    static long FreeSpace(string drive)
    {
        try { return new DriveInfo(drive).AvailableFreeSpace; } catch { return 0; }
    }

    /// <summary>Ferma i servizi indicati (se in esecuzione) e ritorna quelli da riavviare.</summary>
    internal static List<string> StopServices(params string[] names)
    {
        var stopped = new List<string>();
        foreach (var n in names)
        {
            try
            {
                using var sc = new ServiceController(n);
                if (sc.Status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending)
                {
                    if (sc.Status == ServiceControllerStatus.StopPending)
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                    continue;
                }
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(45));
                stopped.Add(n);
                Log.Info($"Pulizia: servizio {n} fermato");
            }
            catch (Exception ex)
            {
                Log.Warn($"Pulizia: impossibile fermare {n}: {ex.Message}");
            }
        }
        return stopped;
    }

    internal static void StartServices(IEnumerable<string> names)
    {
        foreach (var n in names)
        {
            try
            {
                using var sc = new ServiceController(n);
                if (sc.Status != ServiceControllerStatus.Running)
                {
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
                }
                Log.Info($"Pulizia: servizio {n} riavviato");
            }
            catch (Exception ex) { Log.Warn($"Pulizia: impossibile riavviare {n}: {ex.Message}"); }
        }
    }

    /// <summary>Esegue la pulizia con i servizi fermati, riavviando solo quelli che erano attivi.</summary>
    static Func<CancellationToken, Func<CleanResult>, CleanResult> WithServicesStopped(params string[] services) =>
        (ct, core) =>
        {
            var restart = StopServices(services);
            try { return core(); }
            finally { StartServices(restart); }
        };
}
