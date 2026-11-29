using System.Diagnostics;

namespace Snello.Core;

public static partial class Cleaner
{
    /// <param name="Key">id breve (chrome, edge...)</param>
    /// <param name="ProfileBases">cartelle "User Data" (o equivalenti) che contengono i profili</param>
    /// <param name="ExtraCacheBases">altre cartelle dove il browser tiene la cache (es. Opera in Local)</param>
    /// <param name="Processes">nomi dei processi (senza .exe)</param>
    /// <param name="PathHint">frammento del percorso dell'eseguibile, per distinguere browser con lo stesso nome processo</param>
    sealed record BrowserDef(string Key, string Name, string[] ProfileBases, string[] ExtraCacheBases, string[] Processes, string? PathHint, bool Firefox = false);

    static BrowserDef[] Browsers() =>
    [
        new("chrome", "Google Chrome", [Path.Combine(Local, @"Google\Chrome\User Data")], [], ["chrome"], @"\Google\Chrome\"),
        new("edge", "Microsoft Edge", [Path.Combine(Local, @"Microsoft\Edge\User Data")], [], ["msedge"], null),
        new("brave", "Brave", [Path.Combine(Local, @"BraveSoftware\Brave-Browser\User Data")], [], ["brave"], null),
        // Helium (imput): eseguibile in Program Files\imput\Helium\Application\chrome.exe, dati in %LOCALAPPDATA%\imput\Helium\User Data
        new("helium", "Helium", [Path.Combine(Local, @"imput\Helium\User Data")], [], ["chrome", "helium"], @"\imput\Helium\"),
        new("vivaldi", "Vivaldi", [Path.Combine(Local, @"Vivaldi\User Data")], [], ["vivaldi"], null),
        new("opera", "Opera", [Path.Combine(Roaming, @"Opera Software\Opera Stable"), Path.Combine(Roaming, @"Opera Software\Opera GX Stable")],
            [Path.Combine(Local, @"Opera Software\Opera Stable"), Path.Combine(Local, @"Opera Software\Opera GX Stable")], ["opera"], null),
        new("firefox", "Mozilla Firefox", [Path.Combine(Roaming, @"Mozilla\Firefox\Profiles")], [Path.Combine(Local, @"Mozilla\Firefox\Profiles")], ["firefox"], null, Firefox: true),
    ];

    static bool BrowserInstalled(BrowserDef b) => b.ProfileBases.Concat(b.ExtraCacheBases).Any(Directory.Exists);

    /// <summary>True se il browser è aperto (o lo è un processo con lo stesso nome il cui percorso non è leggibile).</summary>
    static bool BrowserRunning(BrowserDef b)
    {
        foreach (var name in b.Processes)
        {
            Process[] procs;
            try { procs = Process.GetProcessesByName(name); } catch { continue; }
            foreach (var p in procs)
            {
                using (p)
                {
                    if (b.PathHint == null) return true;
                    string? path = null;
                    try { path = p.MainModule?.FileName; } catch { }
                    if (path == null || path.Contains(b.PathHint, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
        }
        return false;
    }

    /// <summary>Profili Chromium: la base se contiene Preferences, più le sottocartelle che contengono Preferences.</summary>
    static IEnumerable<string> ChromiumProfiles(BrowserDef b)
    {
        foreach (var bas in b.ProfileBases)
        {
            if (!Directory.Exists(bas)) continue;
            if (File.Exists(Path.Combine(bas, "Preferences"))) yield return bas;
            foreach (var d in SafeSubdirs(bas))
                if (File.Exists(Path.Combine(d, "Preferences"))) yield return d;
        }
    }

    static IEnumerable<string> FirefoxProfiles(BrowserDef b) =>
        b.ProfileBases.Where(Directory.Exists).SelectMany(SafeSubdirs);

    static IEnumerable<SweepTarget> BrowserCacheTargets(BrowserDef b)
    {
        if (b.Firefox)
        {
            string[] ffCache = ["cache2", "startupCache", "thumbnails", "jumpListCache", "shader-cache", "OfflineCache"];
            // Profili in Local (cache vera e propria) e in Roaming (shader-cache ecc.): solo le cartelle di cache note.
            return b.ExtraCacheBases.Concat(b.ProfileBases).Where(Directory.Exists).SelectMany(SafeSubdirs)
                .SelectMany(p => ffCache.Select(n => Path.Combine(p, n)))
                .Where(Directory.Exists).Select(p => new SweepTarget(p));
        }
        return CacheDirsUnder(b.ProfileBases.Concat(b.ExtraCacheBases), ChromiumCacheDirs);
    }

    static IEnumerable<SweepTarget> BrowserCookieTargets(BrowserDef b)
    {
        if (b.Firefox)
            return FirefoxProfiles(b).Select(p => SweepTarget.Files(p, "cookies.sqlite", "cookies.sqlite-wal", "cookies.sqlite-shm", "cookies.sqlite-journal"));
        return ChromiumProfiles(b).SelectMany(p => new[]
        {
            SweepTarget.Files(Path.Combine(p, "Network"), "Cookies", "Cookies-journal"),
            SweepTarget.Files(p, "Cookies", "Cookies-journal", "Extension Cookies", "Extension Cookies-journal"),
        });
    }

    static IEnumerable<SweepTarget> BrowserHistoryTargets(BrowserDef b) =>
        ChromiumProfiles(b).Select(p => SweepTarget.Files(p,
            "History", "History-journal", "Visited Links", "Top Sites", "Top Sites-journal", "Shortcuts", "Shortcuts-journal"));

    static IEnumerable<SweepTarget> BrowserSessionTargets(BrowserDef b)
    {
        if (b.Firefox)
            return FirefoxProfiles(b).SelectMany(p => new[]
            {
                SweepTarget.Files(p, "sessionstore.jsonlz4", "sessionstore.js"),
                new SweepTarget(Path.Combine(p, "sessionstore-backups")),
            });
        return ChromiumProfiles(b).SelectMany(p => new[]
        {
            new SweepTarget(Path.Combine(p, "Sessions")),
            SweepTarget.Files(p, "Current Session", "Current Tabs", "Last Session", "Last Tabs"),
        });
    }

    static IEnumerable<CleanItem> BrowserItems()
    {
        foreach (var b in Browsers())
        {
            var bb = b;
            string? RunningNote() => BrowserRunning(bb) ? L.F("{0} è aperto: chiudilo per pulire tutto, i file in uso verranno saltati.", bb.Name) : null;
            string? RefuseIfRunning() => BrowserRunning(bb) ? L.F("Chiudi {0} prima di pulire: questi dati sono in uso.", bb.Name) : null;
            string? MustCloseNote() => BrowserRunning(bb) ? L.F("{0} è aperto: va chiuso prima della pulizia.", bb.Name) : null;
            bool Installed() => BrowserInstalled(bb);
            const string logoutWarn = "Ti disconnette dai siti: dovrai rifare l'accesso.";

            yield return FileItem($"browser.{b.Key}.cache", GroupBrowser, L.F("{0}: cache", b.Name),
                L.F("File temporanei di {0} (pagine, immagini, script e shader salvati per caricare i siti più in fretta) di tutti i profili. I siti li riscaricano quando servono; non perdi accessi né cronologia.", b.Name),
                () => BrowserCacheTargets(bb), def: true, note: RunningNote, available: Installed);

            yield return FileItem($"browser.{b.Key}.cookies", GroupBrowser, L.F("{0}: cookie", b.Name),
                L.F("I cookie di {0} in tutti i profili: piccoli file con cui i siti ricordano accessi e preferenze. Eliminarli migliora la privacy ma ti fa uscire da tutti gli account.", b.Name),
                () => BrowserCookieTargets(bb), def: false, risk: Risk.Caution, warn: logoutWarn,
                note: MustCloseNote, available: Installed, refuse: RefuseIfRunning);

            if (!b.Firefox)
                yield return FileItem($"browser.{b.Key}.history", GroupBrowser, L.F("{0}: cronologia", b.Name),
                    L.F("La cronologia dei siti visitati e dei download di {0} (i Preferiti restano). Pulizia per privacy.", b.Name),
                    () => BrowserHistoryTargets(bb), def: false, risk: Risk.Caution,
                    warn: "Perderai la cronologia e i suggerimenti della barra degli indirizzi.",
                    note: MustCloseNote, available: Installed, refuse: RefuseIfRunning);

            yield return FileItem($"browser.{b.Key}.session", GroupBrowser, L.F("{0}: sessione e schede", b.Name),
                L.F("Le schede aperte e le sessioni salvate di {0}, usate per riaprire le schede all'avvio o dopo un crash.", b.Name),
                () => BrowserSessionTargets(bb), def: false, risk: Risk.Caution,
                warn: "Ti disconnette dai siti che usano la sessione e non potrai più riaprire le schede precedenti.",
                note: MustCloseNote, available: Installed, refuse: RefuseIfRunning);
        }
    }
}
