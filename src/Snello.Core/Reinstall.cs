namespace Snello.Core;

/// <summary>Un'app di Microsoft che il debloat può aver tolto e che si può reinstallare dalle fonti ufficiali.</summary>
public sealed record ReinstallApp(
    string Name, string Description, string Group,
    /// <summary>"store" (winget, catalogo Microsoft Store), "winget" (catalogo winget) o "wsreset" (Microsoft Store stesso).</summary>
    string Source, string Id,
    /// <summary>Nome del pacchetto Appx per capire se è installata, oppure percorso di un file (iniziando con %).</summary>
    string Detect,
    /// <summary>Modifica di Snello da annullare prima (criteri e servizi che bloccherebbero l'app).</summary>
    string? RelatedTweak = null);

public static class Reinstall
{
    const string G1 = "Store e giochi", G2 = "Microsoft", G3 = "App di Windows";

    public static IReadOnlyList<ReinstallApp> Apps { get; } =
    [
        new("Microsoft Store", "Il negozio di app di Windows. Serve per installare e aggiornare le app moderne.", G1, "wsreset", "", "Microsoft.WindowsStore", "sys.store"),
        new("Xbox", "L'app Xbox: Game Pass, libreria dei giochi e amici.", G1, "store", "9MV0B5HZVK9Z", "Microsoft.GamingApp", "sys.xbox"),
        new("Xbox Game Bar", "La barra dei giochi (Win+G): registrazione, screenshot, prestazioni.", G1, "store", "9NZKPSTSNW4P", "Microsoft.XboxGamingOverlay", "sys.xbox"),
        new("Xbox Identity Provider", "Accesso all'account Xbox nei giochi per PC.", G1, "store", "9WZDNCRD1HKW", "Microsoft.XboxIdentityProvider", "sys.xbox"),
        new("Gaming Services", "Servizi necessari ai giochi di Game Pass e del Microsoft Store.", G1, "store", "9MWPM2CQNLHN", "Microsoft.GamingServices", "sys.xbox"),

        new("Microsoft Edge", "Il browser di Microsoft.", G2, "winget", "Microsoft.Edge", @"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe", "sys.edge"),
        new("OneDrive", "Archiviazione e sincronizzazione dei file nel cloud Microsoft.", G2, "winget", "Microsoft.OneDrive", @"%LOCALAPPDATA%\Microsoft\OneDrive\OneDrive.exe|%ProgramFiles%\Microsoft OneDrive\OneDrive.exe", "sys.onedrive"),
        new("Copilot", "L'assistente con intelligenza artificiale di Microsoft.", G2, "store", "9NHT9RB2F4HD", "Microsoft.Copilot", "ai.copilot"),
        new("Microsoft Teams", "Chat, chiamate e riunioni.", G2, "store", "XP8BT8DW290MPQ", "MSTeams"),
        new("Outlook (nuovo)", "Posta e calendario.", G2, "store", "9NRX63209R7B", "Microsoft.OutlookForWindows"),
        new("Microsoft 365", "L'app che raccoglie Word, Excel e PowerPoint online.", G2, "store", "9WZDNCRD29V9", "Microsoft.MicrosoftOfficeHub"),
        new("Microsoft To Do", "Liste e promemoria.", G2, "store", "9NBLGGH5R558", "Microsoft.Todos"),
        new("Power Automate", "Automazione di attività ripetitive sul PC.", G2, "store", "9NFTCH6J7FHV", "Microsoft.PowerAutomateDesktop"),
        new("Microsoft Family", "Controllo genitori dell'account Microsoft.", G2, "store", "9PDJDJS743XF", "MicrosoftCorporationII.MicrosoftFamily"),
        new("Microsoft Journal", "Appunti a mano libera con la penna.", G2, "store", "9N318R854RHH", "Microsoft.MicrosoftJournal"),
        new("Clipchamp", "Editor video.", G2, "store", "9P1J8S7CCWWT", "Clipchamp.Clipchamp"),

        new("Widget", "Il pannello con notizie, meteo e borsa.", G3, "store", "9MSSGKG348SP", "MicrosoftWindows.Client.WebExperience", "sys.widgets"),
        new("Fotocamera", "Foto e video con la webcam.", G3, "store", "9WZDNCRFJBBG", "Microsoft.WindowsCamera"),
        new("Collegamento al telefono", "Usa il telefono Android o iPhone dal PC.", G3, "store", "9NMPJ99VJBWV", "Microsoft.YourPhone"),
        new("Sveglie e orologio", "Sveglie, timer, cronometro e sessioni di concentrazione.", G3, "store", "9WZDNCRFJ3PR", "Microsoft.WindowsAlarms"),
        new("Registratore di suoni", "Registrazioni audio dal microfono.", G3, "store", "9WZDNCRFHWKN", "Microsoft.WindowsSoundRecorder"),
        new("Sticky Notes", "Foglietti di appunti sul desktop.", G3, "store", "9NBLGGH4QGHW", "Microsoft.MicrosoftStickyNotes"),
        new("Meteo", "Previsioni del tempo.", G3, "store", "9WZDNCRFJ3Q2", "Microsoft.BingWeather"),
        new("Notizie", "Notizie di Microsoft Start.", G3, "store", "9WZDNCRFHVFW", "Microsoft.BingNews"),
        new("Assistenza rapida", "Assistenza remota tra PC Windows.", G3, "store", "9P7BP5VNWKX5", "MicrosoftCorporationII.QuickAssist"),
        new("Richiedi assistenza", "Supporto tecnico di Microsoft.", G3, "store", "9PKDZBMV1H3T", "Microsoft.GetHelp"),
        new("Hub di Feedback", "Invia segnalazioni e suggerimenti a Microsoft.", G3, "store", "9NBLGGH4R32N", "Microsoft.WindowsFeedbackHub"),
    ];

    /// <summary>Nomi dei pacchetti installati per tutti gli utenti (una lettura sola per l'elenco intero).</summary>
    public static HashSet<string> InstalledPackages()
    {
        var r = Sys.Ps(Sys.IsAdmin ? "Get-AppxPackage -AllUsers | % Name" : "Get-AppxPackage | % Name", 120_000);
        return new(r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsInstalled(ReinstallApp a, HashSet<string> packages)
    {
        if (a.Detect.StartsWith('%'))
            return a.Detect.Split('|').Any(p => File.Exists(Environment.ExpandEnvironmentVariables(p)));
        return packages.Contains(a.Detect);
    }

    /// <summary>Reinstalla l'app. Prima annulla la modifica di Snello che la bloccava (criteri, servizi).</summary>
    public static CmdResult Install(ReinstallApp a)
    {
        if (a.RelatedTweak is not null && Catalog.Find(a.RelatedTweak) is { } t)
        {
            try { t.Revert(new SystemSnapshot()); Log.Info($"Reinstalla {a.Name}: annullata la modifica {t.Id}"); }
            catch (Exception ex) { Log.Warn($"Reinstalla {a.Name}: {t.Id} non annullata: {ex.Message}"); }
        }
        Log.Info($"Reinstalla {a.Name} ({a.Source} {a.Id})");
        return a.Source switch
        {
            // wsreset -i reinstalla il Microsoft Store in background
            "wsreset" => Sys.Run(Path.Combine(Sys.System32, "wsreset.exe"), "-i", 600_000),
            _ => Sys.Run("winget.exe",
                $"install --id {a.Id} --source {(a.Source == "store" ? "msstore" : "winget")} --exact --silent " +
                "--accept-package-agreements --accept-source-agreements --disable-interactivity" +
                (a.Source == "winget" ? " --scope machine" : ""), 1_800_000),
        };
    }
}
