using Microsoft.Win32;

namespace Snello.Core;

public static partial class Cleaner
{
    const string VolumeCachesKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches";
    /// <summary>Numero dedicato a Snello per cleanmgr /sagerun (StateFlags0777).</summary>
    const int SageSet = 777;
    static string SageFlag => $"StateFlags{SageSet:0000}";
    static string CleanmgrExe => Path.Combine(Sys.System32, "cleanmgr.exe");
    static string DismExe => Path.Combine(Sys.System32, "Dism.exe");
    static readonly object CleanmgrGate = new();

    static string[] ExistingHandlers(IEnumerable<string> wanted)
    {
        try
        {
            using var vc = Registry.LocalMachine.OpenSubKey(VolumeCachesKey);
            if (vc == null) return [];
            var have = new HashSet<string>(vc.GetSubKeyNames(), StringComparer.OrdinalIgnoreCase);
            return wanted.Where(have.Contains).ToArray();
        }
        catch { return []; }
    }

    static void ClearSageFlags(RegistryKey vc)
    {
        foreach (var sub in vc.GetSubKeyNames())
        {
            try { using var k = vc.OpenSubKey(sub, writable: true); k?.DeleteValue(SageFlag, throwOnMissingValue: false); }
            catch (Exception ex) { Log.Warn($"Pulizia disco: impossibile rimuovere {SageFlag} da {sub}: {ex.Message}"); }
        }
    }

    /// <summary>
    /// Esegue Pulizia disco (cleanmgr /sagerun) solo sui gestori indicati: imposta StateFlags0777=2 su quelli,
    /// lo rimuove da tutti gli altri, esegue e infine rimuove i flag. Lo spazio liberato è misurato sull'unità di sistema.
    /// </summary>
    static CleanResult RunCleanmgr(string[] handlers, CancellationToken ct)
    {
        if (!File.Exists(CleanmgrExe)) return new CleanResult(0, 0, 0, "Pulizia disco (cleanmgr.exe) non presente in questo Windows.");
        var use = ExistingHandlers(handlers);
        if (use.Length == 0) return new CleanResult(0, 0, 0, "Nessuno dei gestori di Pulizia disco richiesti è presente.");
        ct.ThrowIfCancellationRequested();
        lock (CleanmgrGate)
        {
            using var vc = Registry.LocalMachine.OpenSubKey(VolumeCachesKey, writable: true)
                ?? throw new InvalidOperationException("Chiave VolumeCaches non trovata");
            long before = FreeSpace(SystemDrive);
            try
            {
                ClearSageFlags(vc);
                foreach (var h in use)
                {
                    using var k = vc.OpenSubKey(h, writable: true);
                    k?.SetValue(SageFlag, 2, RegistryValueKind.DWord);
                }
                Log.Info($"Pulizia disco: cleanmgr /sagerun:{SageSet} su {string.Join(", ", use)}");
                var r = Sys.Run(CleanmgrExe, $"/sagerun:{SageSet}", 4 * 3600_000);
                long freed = Math.Max(0, FreeSpace(SystemDrive) - before);
                return new CleanResult(freed, 0, 0, r.ExitCode is 0 ? null : L.F("cleanmgr è terminato con codice {0} {1}", r.ExitCode, r.Err.Trim()).Trim());
            }
            finally { ClearSageFlags(vc); }
        }
    }

    static string CleanmgrPlan(string[] handlers)
    {
        var use = ExistingHandlers(handlers);
        var missing = handlers.Except(use, StringComparer.OrdinalIgnoreCase).ToArray();
        return $"HKLM\\{VolumeCachesKey}\\<gestore>  {SageFlag}=2 (DWORD) su: {string.Join(", ", use)}\n" +
               (missing.Length > 0 ? $"(non presenti su questo PC: {string.Join(", ", missing)})\n" : "") +
               $"{CleanmgrExe} /sagerun:{SageSet}\npoi rimuove {SageFlag} da tutti i gestori";
    }

    static CleanResult RunDism(string args, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        long before = FreeSpace(SystemDrive);
        Log.Info($"Pulizia: Dism.exe {args}");
        var r = Sys.Run(DismExe, args, 4 * 3600_000);
        long freed = Math.Max(0, FreeSpace(SystemDrive) - before);
        // 3010 = completato, serve un riavvio
        if (r.ExitCode is 0 or 3010)
            return new CleanResult(freed, 0, 0, null);
        // 0x800F0806 (CBS_E_PENDING): ci sono aggiornamenti installati in attesa di riavvio
        if (unchecked((uint)r.ExitCode) == 0x800F0806)
            return new CleanResult(freed, 0, 0, "Windows ha delle installazioni in attesa di riavvio: riavvia il PC e ripeti questa pulizia.");
        var tail = string.Join(" ", r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(3));
        return new CleanResult(freed, 0, 0, L.F("DISM è terminato con codice {0}: {1} {2}", r.ExitCode, tail, r.Err.Trim()).Trim());
    }

    static IEnumerable<string> PreviousInstallDirs() =>
        new[] { "Windows.old", "$Windows.~BT", "$Windows.~WS" }.Select(n => Path.Combine(SystemDrive, n));

    static readonly string[] PreviousInstallHandlers = ["Previous Installations", "Temporary Setup Files", "Windows Upgrade Log Files", "Upgrade Discarded Files"];
    static readonly string[] UpdateHandlers = ["Update Cleanup"];
    static readonly string[] DriverHandlers = ["Device Driver Packages"];
    static readonly string[] OtherSystemHandlers =
    [
        "Setup Log Files", "Old ChkDsk Files", "Downloaded Program Files", "Windows Defender",
        "Diagnostic Data Viewer database files", "Feedback Hub Archive log files", "RetailDemo Offline Content",
        "System error memory dump files", "System error minidump files", "Windows Error Reporting Files",
        "Windows Reset Log Files", "Active Setup Temp Folders", "Offline Pages Files", "Internet Cache Files",
    ];

    static CleanScan NotEstimable(string extra = "") =>
        new(-1, 0, File.Exists(CleanmgrExe), (L.T("Dimensione non stimabile in anticipo.") + (Sys.IsAdmin ? "" : L.T(" Richiede amministratore.")) + " " + L.T(extra)).Trim());

    static IEnumerable<CleanItem> DeepItems()
    {
        const string G = GroupDeep;
        const string dismNote = "La dimensione si conosce solo con l'analisi DISM (/AnalyzeComponentStore), che richiede minuti.";

        yield return ActionItem("deep.winsxs", G, "Pulizia componenti Windows (WinSxS)",
            "Rimuove le versioni vecchie dei componenti di Windows sostituite dagli aggiornamenti (DISM /StartComponentCleanup). " +
            "È la stessa manutenzione che Windows fa da solo periodicamente. Può richiedere diversi minuti.",
            ct => new CleanScan(-1, 0, File.Exists(DismExe), dismNote),
            ct => RunDism("/Online /Cleanup-Image /StartComponentCleanup /NoRestart", ct),
            () => $"{DismExe} /Online /Cleanup-Image /StartComponentCleanup /NoRestart",
            def: false, admin: true);

        yield return ActionItem("deep.winsxs.resetbase", G, "Pulizia componenti con ResetBase",
            "Come la pulizia dei componenti, ma rende definitivi tutti gli aggiornamenti installati e ne elimina le copie di riserva " +
            "(DISM /StartComponentCleanup /ResetBase). Libera più spazio.",
            ct => new CleanScan(-1, 0, File.Exists(DismExe), dismNote),
            ct => RunDism("/Online /Cleanup-Image /StartComponentCleanup /ResetBase /NoRestart", ct),
            () => $"{DismExe} /Online /Cleanup-Image /StartComponentCleanup /ResetBase /NoRestart",
            def: false, risk: Risk.Risky, admin: true,
            warn: "Dopo questa operazione NON potrai più disinstallare gli aggiornamenti di Windows già installati.");

        yield return ActionItem("deep.windowsold", G, "Installazione precedente di Windows (Windows.old)",
            "La copia della versione precedente di Windows conservata dopo un aggiornamento importante (Windows.old, $Windows.~BT, " +
            "$Windows.~WS) e i file temporanei di installazione. Può occupare decine di GB. Viene rimossa tramite Pulizia disco.",
            ct =>
            {
                var dirs = PreviousInstallDirs().Where(Directory.Exists).ToList();
                if (dirs.Count == 0) return new CleanScan(0, 0, false, "Nessuna installazione precedente presente.");
                var s = FileSweeper.Measure(dirs.Select(d => new SweepTarget(d)), ct);
                return new CleanScan(s.Bytes, s.Files, true, Sys.IsAdmin ? null : "Senza privilegi di amministratore la stima è parziale.");
            },
            ct =>
            {
                var r = RunCleanmgr(PreviousInstallHandlers, ct);
                var left = PreviousInstallDirs().Where(d => Path.GetFileName(d) == "Windows.old" && Directory.Exists(d)).ToList();
                return left.Count > 0 && r.Error == null
                    ? r with { Error = "Windows.old è ancora presente (potrebbe servire un riavvio o una seconda esecuzione)." }
                    : r;
            },
            () => CleanmgrPlan(PreviousInstallHandlers),
            def: false, risk: Risk.Caution, admin: true,
            warn: "Non potrai più tornare alla versione precedente di Windows.");

        yield return ActionItem("deep.updatecleanup", G, "File vecchi di Windows Update",
            "Versioni vecchie degli aggiornamenti rimaste dopo che ne sono stati installati di più recenti (Pulizia disco: \"Pulizia di Windows Update\").",
            ct => NotEstimable(),
            ct => RunCleanmgr(UpdateHandlers, ct),
            () => CleanmgrPlan(UpdateHandlers),
            def: false, risk: Risk.Caution, admin: true,
            warn: "Non potrai disinstallare gli aggiornamenti già sostituiti da versioni più recenti.");

        yield return ActionItem("deep.drivers", G, "Pacchetti driver obsoleti",
            "Versioni vecchie dei driver che Windows conserva dopo averli aggiornati (Pulizia disco: \"Pacchetti driver di dispositivo\"). " +
            "I driver in uso non vengono toccati.",
            ct => NotEstimable(),
            ct => RunCleanmgr(DriverHandlers, ct),
            () => CleanmgrPlan(DriverHandlers),
            def: false, risk: Risk.Caution, admin: true,
            warn: "Non potrai tornare alla versione precedente di un driver con \"Ripristina driver\".");

        yield return ActionItem("deep.cleanmgr", G, "Altri file di sistema (Pulizia disco)",
            "Altre voci di Pulizia disco: log di installazione, vecchi file di CHKDSK, cache di Windows Defender, dump e " +
            "segnalazioni errori di sistema, database del Visualizzatore dati di diagnostica e contenuti demo.",
            ct => NotEstimable(),
            ct => RunCleanmgr(OtherSystemHandlers, ct),
            () => CleanmgrPlan(OtherSystemHandlers),
            def: false, risk: Risk.Safe, admin: true);
    }
}
