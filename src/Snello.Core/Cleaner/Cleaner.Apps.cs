using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Snello.Core;

public static partial class Cleaner
{
    static string? SteamDir()
    {
        foreach (var (hive, key, val) in new[]
        {
            (Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            (Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
        })
        {
            try
            {
                using var k = hive.OpenSubKey(key);
                if (k?.GetValue(val) is string s && !string.IsNullOrWhiteSpace(s))
                {
                    var p = FileSweeper.Normalize(s.Replace('/', '\\'));
                    if (p != null && Directory.Exists(p)) return p;
                }
            }
            catch { }
        }
        return null;
    }

    /// <summary>Cartelle delle librerie Steam (da steamapps\libraryfolders.vdf), inclusa quella principale.</summary>
    static IEnumerable<string> SteamLibraries()
    {
        var steam = SteamDir();
        if (steam == null) yield break;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
        try
        {
            var vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                {
                    var p = FileSweeper.Normalize(m.Groups[1].Value.Replace(@"\\", @"\"));
                    if (p != null) set.Add(p);
                }
        }
        catch { }
        foreach (var s in set) yield return s;
    }

    static IEnumerable<CleanItem> AppItems()
    {
        const string G = GroupApp;

        yield return FileItem("app.discord", G, "Discord: cache",
            "Immagini, video e file temporanei che Discord salva mentre lo usi. Si riscaricano quando servono. " +
            "Chiudi Discord per pulire tutto.",
            () => CacheDirsUnder(
                new[] { "discord", "discordptb", "discordcanary" }.Select(n => Path.Combine(Roaming, n)),
                ["Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache"]),
            available: () => new[] { "discord", "discordptb", "discordcanary" }.Any(n => Directory.Exists(Path.Combine(Roaming, n))));

        yield return FileItem("app.spotify", G, "Spotify: cache",
            "Cache dell'interfaccia di Spotify e dei brani ascoltati in streaming (cartella Data). " +
            "I brani scaricati per l'ascolto offline non sono in questa cartella, ma Spotify dovrà riscaricare ciò che ascolti.",
            () => CacheDirsUnder([Path.Combine(Local, @"Spotify\Browser"), Path.Combine(Local, @"Packages\SpotifyAB.SpotifyMusic_zpdnekdrzrea0\LocalCache\Spotify\Browser")], ChromiumCacheDirs)
                .Concat(new[]
                {
                    Path.Combine(Local, @"Spotify\Data"),
                    Path.Combine(Local, @"Packages\SpotifyAB.SpotifyMusic_zpdnekdrzrea0\LocalCache\Spotify\Data"),
                }.Where(Directory.Exists).Select(p => new SweepTarget(p))),
            def: false, risk: Risk.Safe);

        yield return FileItem("app.teams", G, "Microsoft Teams: cache",
            "Cache web di Teams (nuovo e classico): immagini, script e dati temporanei. Utile anche quando Teams è lento " +
            "o non si aggiorna. Non tocca chat, file o accesso.",
            () => CacheDirsUnder([
                    Path.Combine(Local, @"Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView"),
                    Path.Combine(Roaming, @"Microsoft\Teams"),
                ], ChromiumCacheDirs));

        yield return FileItem("app.vscode", G, "Visual Studio Code: cache",
            "Cache, dati compilati (CachedData), pacchetti estensioni già installati e log di VS Code. " +
            "Vengono ricreati all'avvio; impostazioni ed estensioni restano.",
            () => from b in new[] { "Code", "Code - Insiders" }
                  from n in new[] { "Cache", "CachedData", "Code Cache", "GPUCache", "CachedExtensionVSIXs", "DawnCache", "DawnGraphiteCache", "logs" }
                  select new SweepTarget(Path.Combine(Roaming, b, n)),
            available: () => Directory.Exists(Path.Combine(Roaming, "Code")) || Directory.Exists(Path.Combine(Roaming, "Code - Insiders")));

        yield return FileItem("app.npm", G, "npm: cache dei pacchetti",
            "Copia locale dei pacchetti Node.js scaricati da npm e i suoi log. npm la ricrea scaricando di nuovo i pacchetti quando servono.",
            () => [new SweepTarget(Path.Combine(Local, @"npm-cache\_cacache")), new SweepTarget(Path.Combine(Local, @"npm-cache\_logs"))]);

        yield return FileItem("app.yarn", G, "Yarn: cache dei pacchetti",
            "Copia locale dei pacchetti scaricati da Yarn. Viene ricreata quando servono.",
            () => [new SweepTarget(Path.Combine(Local, @"Yarn\Cache"))]);

        yield return FileItem("app.pip", G, "pip (Python): cache",
            "Pacchetti Python scaricati e compilati da pip, conservati per installazioni future. Si ricreano al bisogno.",
            () => [new SweepTarget(Path.Combine(Local, @"pip\cache"))]);

        yield return FileItem("app.nuget", G, "NuGet: cache HTTP",
            "Risposte e pacchetti scaricati da NuGet (v3-cache, plugins-cache). I pacchetti installati nei progetti non vengono toccati.",
            () => [
                new SweepTarget(Path.Combine(Local, @"NuGet\v3-cache")),
                new SweepTarget(Path.Combine(Local, @"NuGet\http-cache")),
                new SweepTarget(Path.Combine(Local, @"NuGet\plugins-cache")),
            ]);

        yield return FileItem("app.steam", G, "Steam: cache web e log",
            "Cache del negozio e della comunità di Steam (htmlcache, httpcache), più log e dump di crash del client. " +
            "Risolve anche pagine del negozio che non si caricano. Chiudi Steam per pulire tutto.",
            () =>
            {
                var s = SteamDir();
                var list = new List<SweepTarget> { new(Path.Combine(Local, @"Steam\htmlcache")) };
                if (s != null)
                {
                    list.Add(new SweepTarget(Path.Combine(s, @"appcache\httpcache")));
                    list.Add(new SweepTarget(Path.Combine(s, @"config\htmlcache")));
                    list.Add(new SweepTarget(Path.Combine(s, "logs")) { Patterns = ["*.txt", "*.log", "*.previous"] });
                    list.Add(new SweepTarget(Path.Combine(s, "dumps")) { Patterns = ["*.dmp", "*.mdmp"] });
                }
                return list;
            }, available: () => SteamDir() != null);

        yield return FileItem("app.steamshader", G, "Steam: cache shader dei giochi",
            "Shader precompilati che Steam scarica o genera per ogni gioco (steamapps\\shadercache in tutte le librerie). " +
            "Possono occupare molti GB; Steam li ricrea.",
            () => SteamLibraries().Select(l => new SweepTarget(Path.Combine(l, @"steamapps\shadercache"))),
            def: false, available: () => SteamDir() != null,
            warn: "Al prossimo avvio i giochi ricompileranno gli shader: caricamenti più lunghi e qualche scatto iniziale.");
    }
}
