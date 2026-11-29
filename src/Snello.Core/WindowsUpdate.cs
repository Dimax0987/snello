using static Snello.Core.RegAction;

namespace Snello.Core;

public enum WuState { On, Off, Partial }

/// <summary>Interruttore di Windows Update (come Windows Update Blocker) + opzioni di aggiornamento.</summary>
public static class WindowsUpdate
{
    /// <summary>Servizi coinvolti e loro avvio predefinito in Windows 11.</summary>
    public static readonly (string Name, int Default, string Desc)[] Services =
    [
        ("wuauserv", 3, "Windows Update: cerca e scarica gli aggiornamenti"),
        ("UsoSvc", 2, "Update Orchestrator: pianifica installazioni e riavvii"),
        ("WaaSMedicSvc", 3, "Windows Update Medic: riaccende Windows Update se lo spegni"),
        ("DoSvc", 2, "Ottimizzazione recapito: scarica/condivide gli aggiornamenti in P2P"),
    ];

    static readonly string[] Tasks =
    [
        @"\Microsoft\Windows\WindowsUpdate\Scheduled Start",
        @"\Microsoft\Windows\UpdateOrchestrator\Schedule Scan",
        @"\Microsoft\Windows\UpdateOrchestrator\Schedule Scan Static Task",
        @"\Microsoft\Windows\UpdateOrchestrator\Schedule Maintenance Work",
        @"\Microsoft\Windows\UpdateOrchestrator\Schedule Wake To Work",
        @"\Microsoft\Windows\UpdateOrchestrator\Schedule Work",
        @"\Microsoft\Windows\UpdateOrchestrator\Reboot_AC",
        @"\Microsoft\Windows\UpdateOrchestrator\Reboot_Battery",
        @"\Microsoft\Windows\UpdateOrchestrator\USO_UxBroker",
        @"\Microsoft\Windows\UpdateOrchestrator\Report policies",
        @"\Microsoft\Windows\WaaSMedic\PerformRemediation",
    ];

    const string AuKey = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
    const string SigTask = "Snello\\Aggiorna definizioni Defender";
    const string BackupId = "wu.switch";

    public static WuState GetState()
    {
        int off = 0, n = 0;
        foreach (var s in Services)
        {
            var st = ServiceAction.ReadStart(s.Name);
            if (st is null) continue;
            n++;
            if (st == 4) off++;
        }
        if (off == 0) return WuState.On;
        return off == n ? WuState.Off : WuState.Partial;
    }

    public static string StateText(WuState s) => s switch
    {
        WuState.On => "Acceso: Windows cerca e installa gli aggiornamenti da solo.",
        WuState.Off => "Spento: nessun aggiornamento di Windows, nessun download in background. Le definizioni di Defender continuano ad aggiornarsi.",
        _ => "Parziale: alcuni servizi di Windows Update sono spenti e altri no.",
    };

    public static IEnumerable<(string Name, string Desc, int? Start)> ServiceDetails() =>
        Services.Select(s => (s.Name, s.Desc, ServiceAction.ReadStart(s.Name)));

    /// <summary>Spegne Windows Update. Va eseguito come amministratore.</summary>
    public static List<string> TurnOff()
    {
        var b = BackupStore.Instance;
        foreach (var s in Services)
            b.Remember(BackupId, "svc:" + s.Name, ServiceAction.ReadStart(s.Name)?.ToString());
        b.Remember(BackupId, "reg:NoAutoUpdate", Read(AuKey, "NoAutoUpdate")?.ToString());
        b.Save();

        // I servizi protetti (WaaSMedicSvc, UsoSvc) si possono modificare solo come SYSTEM.
        var script = string.Join("\n", Services.Select(s =>
            $"Stop-Service -Name {s.Name} -Force -ErrorAction SilentlyContinue; " +
            $"Set-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Services\\{s.Name}' -Name Start -Value 4 -Type DWord -ErrorAction Continue"))
            + "\n" + string.Join("\n", Tasks.Select(t => $"schtasks.exe /Change /TN '{t}' /DISABLE 2>&1 | Out-Null"));
        var r = Sys.PsAsSystem(script);
        Log.Info("WU off (SYSTEM): " + r.Out.Trim());

        Dword(AuKey, "NoAutoUpdate", 1).Apply(b, BackupId);
        b.Save();
        EnsureSignatureTask(true);

        var problems = new List<string>();
        foreach (var s in Services)
            if (ServiceAction.ReadStart(s.Name) is int st && st != 4) problems.Add(L.F("{0} non disattivato", s.Name));
        return problems;
    }

    /// <summary>Riaccende Windows Update con le impostazioni che aveva prima.</summary>
    public static List<string> TurnOn()
    {
        var b = BackupStore.Instance;
        var script = new System.Text.StringBuilder();
        foreach (var s in Services)
        {
            var start = b.TryGet(BackupId, "svc:" + s.Name, out var v) && int.TryParse(v, out var i) && i != 4 ? i : s.Default;
            script.AppendLine($"Set-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Services\\{s.Name}' -Name Start -Value {start} -Type DWord -ErrorAction Continue");
        }
        foreach (var t in Tasks) script.AppendLine($"schtasks.exe /Change /TN '{t}' /ENABLE 2>&1 | Out-Null");
        script.AppendLine("Start-Service wuauserv -ErrorAction SilentlyContinue");
        var r = Sys.PsAsSystem(script.ToString());
        Log.Info("WU on (SYSTEM): " + r.Out.Trim());

        var au = Dword(AuKey, "NoAutoUpdate", 1);
        if (b.TryGet(BackupId, au.Key, out _)) au.Revert(b, BackupId);
        else if (b.TryGet(BackupId, "reg:NoAutoUpdate", out var orig) && orig is null) Write(AuKey, "NoAutoUpdate", null);
        b.Forget(BackupId);
        b.Save();
        EnsureSignatureTask(false);

        var problems = new List<string>();
        foreach (var s in Services)
            if (ServiceAction.ReadStart(s.Name) == 4) problems.Add(L.F("{0} ancora disattivato", s.Name));
        return problems;
    }

    static void Write(string path, string name, object? v)
    {
        var (root, sub) = Split(path);
        using (root) using (var k = root.OpenSubKey(sub, true)) { if (v is null) k?.DeleteValue(name, false); }
    }

    /// <summary>
    /// Con Windows Update spento, un'attività pianificata aggiorna comunque le definizioni di Defender
    /// direttamente dai server Microsoft (MMPC) ogni giorno e all'avvio.
    /// </summary>
    public static void EnsureSignatureTask(bool present)
    {
        if (!present) { Sys.Run("schtasks.exe", $"/Delete /TN \"{SigTask}\" /F", 30_000); return; }
        var mp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        var xml = $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>Snello: aggiorna le definizioni di Microsoft Defender anche con Windows Update spento.</Description></RegistrationInfo>
  <Triggers>
    <BootTrigger><Delay>PT5M</Delay></BootTrigger>
    <CalendarTrigger><Repetition><Interval>PT8H</Interval></Repetition><StartBoundary>2026-01-01T09:00:00</StartBoundary><ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay></CalendarTrigger>
  </Triggers>
  <Principals><Principal id="Author"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT30M</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author"><Exec><Command>{mp}</Command><Arguments>-SignatureUpdate -MMPC</Arguments></Exec></Actions>
</Task>
""";
        var f = Path.Combine(Log.Dir, "sigtask.xml");
        Directory.CreateDirectory(Log.Dir);
        File.WriteAllText(f, xml, System.Text.Encoding.Unicode);
        var r = Sys.Run("schtasks.exe", $"/Create /TN \"{SigTask}\" /XML \"{f}\" /F", 30_000, System.Text.Encoding.Default);
        try { File.Delete(f); } catch { }
        if (!r.Ok) Log.Warn("attività definizioni Defender: " + r);
    }

    public static bool SignatureTaskPresent() =>
        Sys.Run("schtasks.exe", $"/Query /TN \"{SigTask}\"", 30_000, System.Text.Encoding.Default).Ok;

    /// <summary>Apre la pagina Windows Update delle Impostazioni.</summary>
    public static void OpenSettings() =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:windowsupdate") { UseShellExecute = true });

    static string CurrentRelease =>
        Read(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion") as string ?? "26H2";

    /// <summary>Opzioni che valgono quando Windows Update è acceso.</summary>
    public static IReadOnlyList<Tweak> Options { get; } =
    [
        new Tweak
        {
            Id = "wu.no_drivers", Category = "wu", Group = "Opzioni aggiornamenti",
            Title = "Non aggiornare i driver", Description = "Windows Update non sostituisce più i driver che hai installato (scheda video, audio…) con versioni sue, spesso più vecchie o generiche.",
            Actions = [Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1)],
        },
        new Tweak
        {
            Id = "wu.no_autoreboot", Category = "wu", Group = "Opzioni aggiornamenti",
            Title = "Mai riavvii automatici", Description = "Windows non riavvia il PC da solo per installare gli aggiornamenti mentre sei collegato: decidi tu quando.",
            Actions = [Dword(AuKey, "NoAutoRebootWithLoggedOnUsers", 1)],
        },
        new Tweak
        {
            Id = "wu.no_p2p", Category = "wu", Group = "Opzioni aggiornamenti",
            Title = "Niente condivisione P2P degli aggiornamenti", Description = "Il PC non usa la tua connessione per inviare aggiornamenti ad altri PC su Internet (Ottimizzazione recapito).",
            Actions = [Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0)],
        },
        new Tweak
        {
            Id = "wu.stay_release", Category = "wu", Group = "Opzioni aggiornamenti",
            Title = L.F("Resta sulla versione {0}", CurrentRelease), Description = "Ricevi solo gli aggiornamenti di sicurezza e correttivi, senza passare automaticamente alla prossima versione di Windows 11 (che reinstalla le app rimosse e azzera alcune modifiche).",
            Actions =
            [
                Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "TargetReleaseVersion", 1),
                Str(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ProductVersion", "Windows 11"),
                Str(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "TargetReleaseVersionInfo", CurrentRelease),
            ],
        },
        new Tweak
        {
            Id = "wu.defer_quality", Category = "wu", Group = "Opzioni aggiornamenti",
            Title = "Rimanda gli aggiornamenti mensili di 7 giorni", Description = "Gli aggiornamenti cumulativi arrivano con una settimana di ritardo: se Microsoft ne pubblica uno difettoso, fa in tempo a ritirarlo.",
            Actions =
            [
                Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "DeferQualityUpdates", 1),
                Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "DeferQualityUpdatesPeriodInDays", 7),
            ],
        },
        new Tweak
        {
            Id = "wu.no_store_auto", Category = "wu", Group = "Opzioni aggiornamenti",
            Title = "Niente aggiornamento automatico delle app dello Store", Description = "Le app dello Store non si aggiornano più in background (risparmi banda e CPU); le aggiorni tu quando vuoi.",
            Actions = [Dword(@"HKLM\SOFTWARE\Policies\Microsoft\WindowsStore", "AutoDownload", 2)],
        },
    ];
}
