using System.Runtime.InteropServices;

namespace Snello.Core;

public static partial class Cleaner
{
    static readonly TimeSpan OneDay = TimeSpan.FromHours(24);

    static IEnumerable<string> UserTempDirs()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in new[] { Path.GetTempPath(), Environment.GetEnvironmentVariable("TEMP"), Environment.GetEnvironmentVariable("TMP"), Path.Combine(Local, "Temp") })
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            var n = FileSweeper.Normalize(p);
            // Per sicurezza la cartella deve chiamarsi "temp"/"tmp" (o simili): evita disastri se TEMP punta a una cartella sbagliata.
            if (n == null) continue;
            var lower = n.ToLowerInvariant();
            if (!(lower.Contains("temp") || lower.Contains("tmp"))) continue;
            // Mai la cartella del profilo o una cartella di sistema intera.
            var profile = FileSweeper.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            if (string.Equals(n, profile, StringComparison.OrdinalIgnoreCase) || string.Equals(n, FileSweeper.Normalize(Windir), StringComparison.OrdinalIgnoreCase)) continue;
            if (set.Add(n)) yield return n;
        }
    }

    static IEnumerable<CleanItem> WindowsItems()
    {
        const string G = GroupWindows;
        string explorerCache = Path.Combine(Local, @"Microsoft\Windows\Explorer");

        yield return FileItem("win.usertemp", G, "File temporanei dell'utente",
            "File lasciati dai programmi nella tua cartella Temp (installazioni, archivi estratti, file di lavoro). " +
            "Vengono eliminati solo quelli non modificati da almeno 24 ore, così non si disturbano programmi aperti in questo momento.",
            () => UserTempDirs().Select(d => new SweepTarget(d) { MinAge = OneDay }));

        yield return FileItem("win.wintemp", G, "File temporanei di Windows",
            "La cartella Windows\\Temp, usata da servizi e installazioni di sistema. Si eliminano solo i file più vecchi di 24 ore.",
            () => [new SweepTarget(Path.Combine(Windir, "Temp")) { MinAge = OneDay }], admin: true);

        yield return FileItem("win.prefetch", G, "Prefetch",
            "File con cui Windows ricorda come avviare più in fretta i programmi che usi. Eliminarli non libera molto spazio " +
            "e rende i primi avvii un po' più lenti finché Windows non li ricrea: utile solo per risolvere problemi.",
            () => [new SweepTarget(Path.Combine(Windir, "Prefetch")) { Patterns = ["*.pf"], Recursive = false }],
            def: false, risk: Risk.Caution, admin: true,
            warn: "Le app si avvieranno un po' più lentamente per qualche giorno.");

        yield return FileItem("win.thumbcache", G, "Cache delle miniature",
            "Le anteprime di foto e video che Esplora file salva per mostrare le cartelle più in fretta. " +
            "Verranno ricreate quando riapri le cartelle. I file in uso da Esplora file vengono saltati.",
            () => [new SweepTarget(explorerCache) { Patterns = ["thumbcache_*.db"], Recursive = false }]);

        yield return FileItem("win.iconcache", G, "Cache delle icone",
            "Le icone di programmi e file salvate da Windows. Pulirla serve se vedi icone sbagliate o bianche; " +
            "Esplora file tiene in uso questi file, quindi l'effetto completo si ha dopo un riavvio.",
            () => [
                new SweepTarget(explorerCache) { Patterns = ["iconcache_*.db"], Recursive = false },
                SweepTarget.Files(Local, "IconCache.db"),
            ], def: false);

        yield return RecycleBinItem();

        yield return FileItem("win.wer", G, "Segnalazioni errori di Windows",
            "Rapporti creati quando un programma si blocca o va in crash, in attesa di essere inviati a Microsoft o già archiviati. " +
            "Servono solo a chi analizza i crash.",
            () => [
                new SweepTarget(Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportArchive")),
                new SweepTarget(Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportQueue")),
                new SweepTarget(Path.Combine(ProgramData, @"Microsoft\Windows\WER\Temp")),
                new SweepTarget(Path.Combine(Local, @"Microsoft\Windows\WER\ReportArchive")),
                new SweepTarget(Path.Combine(Local, @"Microsoft\Windows\WER\ReportQueue")),
                new SweepTarget(Path.Combine(Local, @"Microsoft\Windows\WER\Temp")),
            ], admin: true);

        yield return FileItem("win.memdumps", G, "Dump di memoria di sistema",
            "File creati dopo una schermata blu (MEMORY.DMP, Minidump) o un problema di driver (LiveKernelReports). " +
            "Possono pesare diversi GB e servono solo per diagnosticare quel crash.",
            () => [
                SweepTarget.Files(Windir, "MEMORY.DMP"),
                new SweepTarget(Path.Combine(Windir, "Minidump")) { Patterns = ["*.dmp"] },
                new SweepTarget(Path.Combine(Windir, "LiveKernelReports")) { Patterns = ["*.dmp"] },
            ], admin: true,
            warn: "Se stai indagando su una schermata blu, conserva questi file.");

        yield return FileItem("win.crashdumps", G, "Dump di crash delle app",
            "Copie della memoria salvate quando un'app si chiude per errore (cartella CrashDumps). Servono solo agli sviluppatori.",
            () => [new SweepTarget(Path.Combine(Local, "CrashDumps")) { Patterns = ["*.dmp"] }]);

        yield return FileItem("win.logs", G, "File di log di Windows",
            "Registri testuali e di traccia (.log, .etl) che Windows scrive durante aggiornamenti, installazioni e manutenzione " +
            "(cartella Windows\\Logs: CBS, DISM, WindowsUpdate...). Quelli in uso vengono saltati.",
            () => [
                new SweepTarget(Path.Combine(Windir, "Logs")) { Patterns = ["*.log", "*.etl", "*.cab", "*.log.old", "*.lo_"], Exclude = ["edb*"] },
                new SweepTarget(Windir) { Patterns = ["*.log"], Recursive = false },
                new SweepTarget(Path.Combine(Windir, "Debug")) { Patterns = ["*.log"], Recursive = false },
            ], admin: true);

        yield return DeliveryOptimizationItem();

        yield return FileItem("win.wudownload", G, "Download di Windows Update",
            "File degli aggiornamenti già scaricati in SoftwareDistribution\\Download. Una volta installati non servono più; " +
            "se un aggiornamento è in sospeso, Windows lo riscaricherà. Il servizio Windows Update viene fermato e poi riavviato.",
            () => [new SweepTarget(Path.Combine(Windir, @"SoftwareDistribution\Download"))],
            admin: true, around: WithServicesStopped("wuauserv", "bits"),
            warn: "Non eseguire mentre Windows Update sta installando qualcosa.");

        yield return FileItem("win.recent", G, "Elenco documenti recenti",
            "I collegamenti ai file aperti di recente (Accesso rapido, menu Start, elenchi delle app sulla barra). " +
            "Pulizia per privacy: non libera spazio significativo.",
            () => [
                new SweepTarget(Path.Combine(Roaming, @"Microsoft\Windows\Recent")) { Patterns = ["*.lnk"], Recursive = false },
                new SweepTarget(Path.Combine(Roaming, @"Microsoft\Windows\Recent\AutomaticDestinations")) { Recursive = false },
                new SweepTarget(Path.Combine(Roaming, @"Microsoft\Windows\Recent\CustomDestinations")) { Recursive = false },
            ], def: false, risk: Risk.Caution,
            warn: "Perderai anche gli elementi aggiunti (pin) agli elenchi delle app sulla barra delle applicazioni.");

        yield return FileItem("win.d3dcache", G, "Cache shader DirectX",
            "Shader grafici compilati da DirectX per giochi e app. Vengono ricreati automaticamente: " +
            "pulirla libera spazio e risolve glitch grafici, ma il primo avvio dei giochi può essere un po' più lento.",
            () => [new SweepTarget(Path.Combine(Local, "D3DSCache"))]);

        yield return FileItem("win.gpucache", G, "Cache shader della scheda video (NVIDIA/AMD/Intel)",
            "Shader compilati dai driver della scheda video (NVIDIA DXCache/GLCache, AMD DxCache/DxcCache/VkCache, Intel). " +
            "Si ricreano da soli; utile dopo un aggiornamento dei driver o in caso di glitch grafici.",
            () => [
                new SweepTarget(Path.Combine(Local, @"NVIDIA\DXCache")),
                new SweepTarget(Path.Combine(Local, @"NVIDIA\GLCache")),
                new SweepTarget(Path.Combine(Local, @"NVIDIA\VkCache")),
                new SweepTarget(Path.Combine(Local, @"NVIDIA Corporation\NV_Cache")),
                new SweepTarget(Path.Combine(Local, @"AMD\DxCache")),
                new SweepTarget(Path.Combine(Local, @"AMD\DxcCache")),
                new SweepTarget(Path.Combine(Local, @"AMD\GLCache")),
                new SweepTarget(Path.Combine(Local, @"AMD\VkCache")),
                new SweepTarget(Path.Combine(Local, @"Intel\ShaderCache")),
            ], def: false,
            warn: "Giochi e app 3D ricompileranno gli shader: i primi minuti di gioco possono avere scatti.");

        yield return FileItem("win.fontcache", G, "Cache dei caratteri",
            "File di cache del servizio Caratteri di Windows (solo i file ~FontCache-*.dat e FNTCACHE.DAT, mai i caratteri). " +
            "Serve a risolvere caratteri visualizzati male; il servizio viene fermato e riavviato e la cache si ricrea al riavvio.",
            () => [
                new SweepTarget(Path.Combine(Windir, @"ServiceProfiles\LocalService\AppData\Local\FontCache")) { Patterns = ["~FontCache-*.dat"], Recursive = false },
                SweepTarget.Files(Path.Combine(Windir, "System32"), "FNTCACHE.DAT"),
            ], def: false, risk: Risk.Caution, admin: true, around: WithServicesStopped("FontCache"),
            warn: "Riavvia il PC dopo la pulizia.");

        yield return DnsItem();
        yield return EventLogsItem();
        yield return ClipboardItem();
    }

    // ───────────────────────── Cestino ─────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    const uint SHERB_NOCONFIRMATION = 0x1, SHERB_NOPROGRESSUI = 0x2, SHERB_NOSOUND = 0x4;

    static (long bytes, long items, int hr) QueryBin()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        int hr = SHQueryRecycleBin(null, ref info);
        return (info.i64Size, info.i64NumItems, hr);
    }

    static CleanItem RecycleBinItem() => ActionItem("win.recyclebin", GroupWindows, "Cestino",
        "Svuota il Cestino di tutte le unità. I file che hai eliminato verranno cancellati definitivamente.",
        ct =>
        {
            var (b, n, hr) = QueryBin();
            return hr != 0 ? new CleanScan(-1, 0, true, L.F("Impossibile leggere il Cestino (0x{0:X8})", hr))
                           : new CleanScan(b, (int)Math.Min(n, int.MaxValue), true, null);
        },
        ct =>
        {
            var (b, n, _) = QueryBin();
            if (n == 0) return new CleanResult(0, 0, 0, null);
            int hr = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
            var (b2, n2, _) = QueryBin();
            if (hr != 0 && n2 >= n) return new CleanResult(0, 0, (int)n, L.F("Svuotamento non riuscito (0x{0:X8})", hr));
            return new CleanResult(Math.Max(0, b - b2), (int)Math.Max(0, n - n2), (int)Math.Max(0, n2), null);
        },
        () => "SHEmptyRecycleBin(NULL, NULL, SHERB_NOCONFIRMATION|SHERB_NOPROGRESSUI|SHERB_NOSOUND)",
        def: false, risk: Risk.Caution, warn: "I file nel Cestino non si potranno più recuperare.");

    // ───────────────────────── Ottimizzazione recapito ─────────────────────────

    static string DoCacheDir => Path.Combine(Windir, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache");

    static CleanItem DeliveryOptimizationItem() => ActionItem("win.deliveryopt", GroupWindows, "Cache di Ottimizzazione recapito",
        "Copie degli aggiornamenti e delle app dello Store che Windows conserva per condividerle con altri PC. " +
        "Eliminarle è sicuro: se servono, vengono riscaricate.",
        ct =>
        {
            var t = new[] { new SweepTarget(DoCacheDir) };
            var s = FileSweeper.Measure(t, ct);
            if (s.RootsFound == 0 || (s.Files == 0 && !Sys.IsAdmin))
                return new CleanScan(-1, 0, true, "Dimensione leggibile solo come amministratore.");
            return new CleanScan(s.Bytes, s.Files, true, null);
        },
        ct =>
        {
            var before = FileSweeper.Measure([new SweepTarget(DoCacheDir)], ct);
            var r = Sys.Ps("Delete-DeliveryOptimizationCache -Force; 'ok'", 600_000);
            // Eventuali residui (file non gestiti dal cmdlet) passano dal motore sicuro.
            var rest = FileSweeper.Delete([new SweepTarget(DoCacheDir)], ct);
            var after = FileSweeper.Measure([new SweepTarget(DoCacheDir)], ct);
            long freed = Math.Max(0, before.Bytes - after.Bytes);
            return new CleanResult(freed, Math.Max(0, before.Files - after.Files), after.Files,
                r.Ok || rest.Files > 0 ? null : "Delete-DeliveryOptimizationCache: " + r.Err.Trim());
        },
        () => "powershell: Delete-DeliveryOptimizationCache -Force\nPoi elimina i residui in:\n  " + DoCacheDir + @"\*",
        def: true, admin: true);

    // ───────────────────────── DNS ─────────────────────────

    static CleanItem DnsItem() => ActionItem("win.dns", GroupWindows, "Cache DNS",
        "Svuota l'elenco degli indirizzi dei siti che Windows ricorda. Non libera spazio: serve se un sito non si apre " +
        "dopo un cambio di server o di rete. Gli indirizzi verranno richiesti di nuovo al bisogno.",
        ct =>
        {
            var r = Sys.Ps("@(Get-DnsClientCache -ErrorAction SilentlyContinue).Count", 60_000);
            int n = int.TryParse(r.Out.Trim(), out var x) ? x : 0;
            return new CleanScan(0, n, true, L.F("{0} voci in cache, nessuno spazio da liberare.", n));
        },
        ct =>
        {
            var r = Sys.Run(Path.Combine(Sys.System32, "ipconfig.exe"), "/flushdns", 60_000);
            return r.Ok ? new CleanResult(0, 1, 0, null) : new CleanResult(0, 0, 0, L.T("ipconfig /flushdns non riuscito: ") + (r.Out + r.Err).Trim());
        },
        () => "ipconfig.exe /flushdns",
        def: true);

    // ───────────────────────── Registri eventi ─────────────────────────

    static string EvtxDir => Path.Combine(Windir, @"System32\winevt\Logs");

    static CleanItem EventLogsItem() => ActionItem("win.eventlogs", GroupWindows, "Registri eventi di Windows",
        "Svuota tutti i registri del Visualizzatore eventi (Applicazione, Sistema, Sicurezza e gli altri). " +
        "Libera poco spazio e cancella la cronologia utile per capire errori e problemi passati.",
        ct =>
        {
            var s = FileSweeper.Measure([new SweepTarget(EvtxDir) { Patterns = ["*.evtx"], Recursive = false }], ct);
            return s.RootsFound == 0 ? new CleanScan(-1, 0, true, null)
                : new CleanScan(s.Bytes, s.Files, true, "Dimensione occupata dai registri: dopo la pulizia ogni registro torna a pochi KB.");
        },
        ct =>
        {
            var wev = Path.Combine(Sys.System32, "wevtutil.exe");
            var before = FileSweeper.Measure([new SweepTarget(EvtxDir) { Patterns = ["*.evtx"], Recursive = false }], ct);
            var list = Sys.Run(wev, "el", 120_000);
            if (!list.Ok) return new CleanResult(0, 0, 0, "wevtutil el: " + list.Err.Trim());
            int ok = 0, ko = 0;
            foreach (var name in list.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                ct.ThrowIfCancellationRequested();
                var r = Sys.Run(wev, $"cl \"{name.Replace("\"", "")}\"", 60_000);
                if (r.Ok) ok++; else ko++;
            }
            var after = FileSweeper.Measure([new SweepTarget(EvtxDir) { Patterns = ["*.evtx"], Recursive = false }], ct);
            return new CleanResult(Math.Max(0, before.Bytes - after.Bytes), ok, ko, null);
        },
        () => "wevtutil.exe el  →  per ogni registro: wevtutil.exe cl \"<nome>\"",
        def: false, risk: Risk.Caution, admin: true,
        warn: "Perderai la cronologia degli eventi, utile per diagnosticare problemi.");

    // ───────────────────────── Appunti ─────────────────────────

    const string ClipboardType = "[void][Windows.ApplicationModel.DataTransfer.Clipboard,Windows.ApplicationModel.DataTransfer,ContentType=WindowsRuntime];";

    static CleanItem ClipboardItem() => ActionItem("win.clipboard", GroupWindows, "Cronologia degli Appunti",
        "Cancella la cronologia degli Appunti (Win+V): tutto ciò che hai copiato di recente. Gli elementi aggiunti (pin) restano. " +
        "Pulizia per privacy, non libera spazio.",
        ct =>
        {
            var r = Sys.Ps(ClipboardType + "[Windows.ApplicationModel.DataTransfer.Clipboard]::IsHistoryEnabled()", 60_000);
            var o = r.Out.Trim();
            if (!r.Ok) return new CleanScan(0, 0, true, L.T("Stato non leggibile: ") + r.Err.Trim());
            return o.Equals("True", StringComparison.OrdinalIgnoreCase)
                ? new CleanScan(0, 0, true, "Cronologia Appunti attiva.")
                : new CleanScan(0, 0, false, "Cronologia Appunti disattivata.");
        },
        ct =>
        {
            var r = Sys.Ps(ClipboardType + "[Windows.ApplicationModel.DataTransfer.Clipboard]::ClearHistory()", 60_000);
            return r.Ok && r.Out.Trim().Equals("True", StringComparison.OrdinalIgnoreCase)
                ? new CleanResult(0, 1, 0, null)
                : new CleanResult(0, 0, 0, L.T("Cronologia Appunti non svuotata: ") + (r.Out + r.Err).Trim());
        },
        () => "powershell: [Windows.ApplicationModel.DataTransfer.Clipboard]::ClearHistory()",
        def: false);
}
