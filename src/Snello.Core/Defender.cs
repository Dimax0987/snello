using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Snello.Core;

public enum DefKind { Toggle, Choice, Number }

public sealed record DefOption(string Label, object Value)
{
    /// <summary>Etichetta tradotta per l'interfaccia.</summary>
    public string Text => L.T(Label);
}

/// <summary>Un'impostazione di Microsoft Defender (parametro di Set-MpPreference).</summary>
public sealed class DefSetting
{
    public required string Id { get; init; }
    /// <summary>Nome del parametro Set-MpPreference / proprietà di Get-MpPreference.</summary>
    public required string Param { get; init; }
    public required string Group { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public DefKind Kind { get; init; } = DefKind.Toggle;
    /// <summary>Per Toggle: valore che significa "attivo" (es. per DisableXxx è false).</summary>
    public object OnValue { get; init; } = true;
    public object OffValue { get; init; } = false;
    public DefOption[] Options { get; init; } = [];
    public int Min { get; init; }
    public int Max { get; init; } = 100;
    public string? Unit { get; init; }
    public Risk Risk { get; init; } = Risk.Safe;
    public string? Warning { get; init; }
    /// <summary>Per le regole ASR: GUID della regola.</summary>
    public string? AsrGuid { get; init; }

    public bool IsAsr => AsrGuid is not null;
}

public sealed record DefenderStatus(
    bool Available, bool RealTime, bool TamperProtected, string RunningMode,
    DateTime? SignaturesUpdated, string SignatureVersion, int QuickScanAgeDays, int FullScanAgeDays, string EngineVersion, string? Error);

public sealed record DefenderThreat(DateTime When, string Name, string Resources, string Action);

public static class Defender
{
    const string G_Prot = "Protezione principale";
    const string G_Cloud = "Protezione cloud";
    const string G_Scan = "Cosa controllare";
    const string G_Perf = "Prestazioni (consumo risorse)";
    const string G_Sched = "Scansioni pianificate";
    const string G_Asr = "Regole ASR (riduzione superficie di attacco)";

    static DefOption[] OnOff(bool invert = false) => invert
        ? [new("Attivo", false), new("Disattivato", true)]
        : [new("Attivo", true), new("Disattivato", false)];

    static readonly DefOption[] AsrActions = [new("Disattivata", 0), new("Blocca", 1), new("Solo controllo", 2), new("Avvisa", 6)];

    static DefSetting Asr(string guid, string title, string desc, Risk risk = Risk.Safe, string? warn = null) => new()
    {
        Id = "asr." + guid[..8], Param = "ASR", AsrGuid = guid, Group = G_Asr, Kind = DefKind.Choice, Options = AsrActions,
        Title = title, Description = desc + " \"Avvisa\" blocca ma ti lascia sbloccare; \"Solo controllo\" registra senza bloccare.",
        Risk = risk, Warning = warn,
    };

    public static IReadOnlyList<DefSetting> Settings { get; } =
    [
        new() { Id = "rt", Param = "DisableRealtimeMonitoring", Group = G_Prot, OnValue = false, OffValue = true,
            Title = "Protezione in tempo reale", Description = "Controlla ogni file nel momento in cui viene aperto, scaricato o eseguito. È la difesa principale: tienila sempre attiva.", Risk = Risk.Risky,
            Warning = "Disattivarla lascia il PC senza antivirus attivo." },
        new() { Id = "behavior", Param = "DisableBehaviorMonitoring", Group = G_Prot, OnValue = false, OffValue = true,
            Title = "Monitoraggio del comportamento", Description = "Osserva cosa fanno i programmi mentre girano (es. cifrare molti file) per fermare malware sconosciuti." },
        new() { Id = "ioav", Param = "DisableIOAVProtection", Group = G_Prot, OnValue = false, OffValue = true,
            Title = "Controllo file scaricati e allegati", Description = "Analizza i file scaricati da Internet e gli allegati prima che tu li apra." },
        new() { Id = "script", Param = "DisableScriptScanning", Group = G_Prot, OnValue = false, OffValue = true,
            Title = "Controllo degli script", Description = "Analizza gli script PowerShell, VBScript e JavaScript prima dell'esecuzione (AMSI)." },
        new() { Id = "pua", Param = "PUAProtection", Group = G_Prot, Kind = DefKind.Choice,
            Options = [new("Disattivato", 0), new("Blocca", 1), new("Solo controllo", 2)],
            Title = "Blocco app potenzialmente indesiderate (PUA)", Description = "Blocca adware, toolbar, miner e installer che aggiungono programmi non richiesti." },
        new() { Id = "netprot", Param = "EnableNetworkProtection", Group = G_Prot, Kind = DefKind.Choice,
            Options = [new("Disattivato", 0), new("Attivo", 1), new("Solo controllo", 2)],
            Title = "Protezione di rete", Description = "Blocca i collegamenti a siti di phishing, malware e server di comando, per tutti i programmi e non solo nel browser." },
        new() { Id = "cfa", Param = "EnableControlledFolderAccess", Group = G_Prot, Kind = DefKind.Choice,
            Options = [new("Disattivato", 0), new("Attivo", 1), new("Solo controllo", 2)],
            Title = "Accesso controllato alle cartelle (anti-ransomware)", Description = "Solo i programmi fidati possono modificare Documenti, Immagini, Desktop e le altre cartelle protette.",
            Risk = Risk.Caution, Warning = "Programmi legittimi (giochi che salvano in Documenti, editor) possono venire bloccati finché non li autorizzi." },

        new() { Id = "maps", Param = "MAPSReporting", Group = G_Cloud, Kind = DefKind.Choice,
            Options = [new("Disattivata", 0), new("Base", 1), new("Avanzata", 2)],
            Title = "Protezione cloud", Description = "Chiede ai server Microsoft un parere sui file sospetti: riconosce minacce nuove in pochi secondi. Alleggerisce anche il PC, perché l'analisi pesante avviene sul server." },
        new() { Id = "cloudlevel", Param = "CloudBlockLevel", Group = G_Cloud, Kind = DefKind.Choice,
            Options = [new("Predefinito", 0), new("Moderato", 1), new("Alto", 2), new("Alto+", 4), new("Tolleranza zero", 6)],
            Title = "Livello di blocco cloud", Description = "Quanto essere severi con i file sconosciuti. Più alto = più sicuro ma più falsi positivi.",
            Risk = Risk.Caution },
        new() { Id = "cloudtimeout", Param = "CloudExtendedTimeout", Group = G_Cloud, Kind = DefKind.Number, Min = 0, Max = 50, Unit = "secondi",
            Title = "Attesa extra per il controllo cloud", Description = "Per quanti secondi in più un file sospetto resta bloccato mentre il cloud lo analizza." },
        new() { Id = "samples", Param = "SubmitSamplesConsent", Group = G_Cloud, Kind = DefKind.Choice,
            Options = [new("Chiedi sempre", 0), new("Invia campioni sicuri", 1), new("Non inviare mai", 2), new("Invia tutto", 3)],
            Title = "Invio campioni", Description = "Se Defender può inviare a Microsoft i file sospetti per analizzarli. \"Campioni sicuri\" esclude i documenti che possono contenere dati personali." },

        new() { Id = "archives", Param = "DisableArchiveScanning", Group = G_Scan, OnValue = false, OffValue = true,
            Title = "Controlla dentro gli archivi", Description = "Apre zip, rar, 7z durante le scansioni." },
        new() { Id = "removable", Param = "DisableRemovableDriveScanning", Group = G_Scan, OnValue = false, OffValue = true,
            Title = "Controlla chiavette e dischi USB", Description = "Include le unità rimovibili nelle scansioni complete." },
        new() { Id = "email", Param = "DisableEmailScanning", Group = G_Scan, OnValue = false, OffValue = true,
            Title = "Controlla gli archivi email", Description = "Analizza i file di posta (.pst, .eml) durante le scansioni." },
        new() { Id = "netfiles", Param = "DisableScanningNetworkFiles", Group = G_Scan, OnValue = false, OffValue = true,
            Title = "Controlla i file in rete", Description = "Analizza i file aperti da cartelle condivise in rete." },

        new() { Id = "lowcpu", Param = "EnableLowCpuPriority", Group = G_Perf,
            Title = "Priorità CPU bassa per le scansioni", Description = "Le scansioni pianificate girano a bassa priorità, così non rallentano quello che stai facendo." },
        new() { Id = "cpuload", Param = "ScanAvgCPULoadFactor", Group = G_Perf, Kind = DefKind.Number, Min = 5, Max = 100, Unit = "%",
            Title = "Limite CPU durante le scansioni", Description = "Percentuale massima media di CPU che una scansione può usare. Con 10% le scansioni sono più lente ma non si sentono." },
        new() { Id = "idleonly", Param = "ScanOnlyIfIdleEnabled", Group = G_Perf,
            Title = "Scansioni pianificate solo a PC inattivo", Description = "La scansione programmata parte solo quando non stai usando il PC." },
        new() { Id = "throttleidle", Param = "DisableCpuThrottleOnIdleScans", Group = G_Perf, OnValue = false, OffValue = true,
            Title = "Limite CPU anche a PC inattivo", Description = "Applica il limite di CPU anche quando il PC è inattivo (scansioni più lente ma silenziose: utile su portatili e mini PC)." },
        new() { Id = "catchupfull", Param = "DisableCatchupFullScan", Group = G_Perf, OnValue = false, OffValue = true,
            Title = "Recupera scansioni complete saltate", Description = "Se una scansione completa è stata saltata, la esegue appena possibile (anche mentre lavori)." },
        new() { Id = "catchupquick", Param = "DisableCatchupQuickScan", Group = G_Perf, OnValue = false, OffValue = true,
            Title = "Recupera scansioni rapide saltate", Description = "Se una scansione rapida è stata saltata, la esegue appena possibile." },

        new() { Id = "schedday", Param = "ScanScheduleDay", Group = G_Sched, Kind = DefKind.Choice,
            Options = [new("Ogni giorno", 0), new("Domenica", 1), new("Lunedì", 2), new("Martedì", 3), new("Mercoledì", 4), new("Giovedì", 5), new("Venerdì", 6), new("Sabato", 7), new("Mai", 8)],
            Title = "Giorno della scansione pianificata", Description = "Quando eseguire la scansione programmata." },
        new() { Id = "schedtype", Param = "ScanParameters", Group = G_Sched, Kind = DefKind.Choice,
            Options = [new("Rapida", 1), new("Completa", 2)],
            Title = "Tipo di scansione pianificata", Description = "Rapida controlla solo i punti dove si nascondono i malware (pochi minuti). Completa controlla tutto il disco (ore, molto pesante)." },
        new() { Id = "sigcheck", Param = "CheckForSignaturesBeforeRunningScan", Group = G_Sched,
            Title = "Aggiorna le definizioni prima di ogni scansione", Description = "Scarica le firme più recenti prima di iniziare la scansione." },
        new() { Id = "siginterval", Param = "SignatureUpdateInterval", Group = G_Sched, Kind = DefKind.Number, Min = 0, Max = 24, Unit = "ore",
            Title = "Controllo aggiornamenti definizioni", Description = "Ogni quante ore cercare nuove definizioni antivirus (0 = gestito da Windows). Funziona anche con Windows Update spento." },

        Asr("56a863a9-875e-4185-98a7-b882c64b5ce5", "Driver firmati vulnerabili", "Blocca il caricamento di driver legittimi ma con falle note, usati dai malware per spegnere l'antivirus."),
        Asr("9e6c4e1f-7d60-472f-ba1a-a39ef669e4b2", "Furto credenziali da LSASS", "Impedisce di leggere le password dalla memoria di Windows (tecnica tipo Mimikatz)."),
        Asr("be9ba2d9-53ea-4cdc-84e5-9b1eeee46550", "Eseguibili da email", "Blocca programmi e script aperti direttamente da Outlook o webmail."),
        Asr("d4f940ab-401b-4efc-aadc-ad5f3c50688a", "Office che avvia altri programmi", "Impedisce a Word, Excel e PowerPoint di lanciare altri processi (tipico delle macro malevole)."),
        Asr("3b576869-a4ec-4529-8536-b80a7769e899", "Office che crea eseguibili", "Impedisce alle app Office di scrivere file .exe sul disco."),
        Asr("75668c1f-73b5-4cf0-bb93-3ecf5cb7cc84", "Office che inietta codice", "Impedisce alle app Office di inserire codice in altri processi."),
        Asr("92e97fa1-2edf-4476-bdd6-9dd0b4dddc7b", "Macro con chiamate API Win32", "Blocca le macro di Office che chiamano funzioni di sistema."),
        Asr("26190899-1602-49e8-8b27-eb1d0a1ce869", "Outlook che avvia altri programmi", "Impedisce a Outlook di lanciare processi figli."),
        Asr("7674ba52-37eb-4a4f-a9a1-f0f9a1619a2c", "Adobe Reader che avvia programmi", "Impedisce ai PDF aperti in Adobe Reader di avviare altri programmi."),
        Asr("5beb7efe-fd9a-4556-801d-275e5ffc04cc", "Script offuscati", "Blocca gli script volutamente resi illeggibili per nascondere il loro scopo."),
        Asr("d3e037e1-3eb8-44c8-a917-57927947596d", "Script che lanciano eseguibili scaricati", "Impedisce a JavaScript/VBScript di avviare file scaricati da Internet."),
        Asr("e6db77e5-3df2-4cf1-b95a-636979351e5b", "Persistenza tramite WMI", "Impedisce ai malware di riavviarsi da soli nascondendosi negli eventi WMI."),
        Asr("b2b3f03d-6a65-4f7b-a9c7-1c7ef74a9ba4", "Programmi non firmati da USB", "Blocca eseguibili non firmati e non attendibili avviati da chiavette USB."),
        Asr("c1db55ab-c21a-4637-bb3f-a12568109d35", "Protezione avanzata ransomware", "Usa euristiche extra del cloud per fermare il ransomware."),
        Asr("33ddedf1-c6e0-47cb-833e-de6133960387", "Riavvio in modalità provvisoria", "Impedisce ai malware di riavviare il PC in modalità provvisoria per aggirare l'antivirus."),
        Asr("c0033c00-d16d-4114-a5a0-dc9b3a7d2ceb", "Strumenti di sistema copiati o camuffati", "Blocca copie rinominate di programmi di Windows usate per nascondersi."),
        Asr("d1e49aac-8f56-4280-b9ba-993a6d77406c", "Processi avviati da PsExec e WMI", "Blocca i processi creati da remoto con PsExec o WMI.", Risk.Caution,
            "Può interferire con strumenti di gestione remota e alcuni installer."),
        Asr("01443614-cd74-433a-b99e-2ecdc07bfc25", "Eseguibili poco diffusi o troppo recenti", "Blocca i programmi che non sono abbastanza diffusi, recenti o in un elenco fidato.", Risk.Risky,
            "Blocca anche programmi legittimi poco noti e quelli che compili tu: usa \"Avvisa\"."),
        Asr("a8f5898e-1dc8-49a9-9878-85004b8a61e6", "Webshell sui server", "Pensata per i server web: inutile su un PC.", Risk.Safe),
    ];

    /// <summary>Profili di protezione (come quelli di DefenderUI). Le impostazioni di prestazioni non vengono toccate.</summary>
    public static IReadOnlyDictionary<string, Dictionary<string, object>> Profiles { get; } = BuildProfiles();

    public static string[] ProfileNames => ["Predefinito Windows", "Alto", "Aggressivo", "Massimo"];

    public static string ProfileDescription(string name) => name switch
    {
        "Predefinito Windows" => "Le impostazioni con cui Windows esce dalla fabbrica.",
        "Alto" => "Più protezione senza effetti collaterali: PUA, protezione di rete e le regole ASR che non disturbano l'uso normale.",
        "Aggressivo" => "Quasi tutte le regole ASR in blocco e cloud più severo. Le regole che possono bloccare programmi legittimi sono su \"Avvisa\".",
        "Massimo" => "Tutto al massimo, compresi anti-ransomware sulle cartelle e cloud a tolleranza zero. Aspettati qualche falso positivo.",
        _ => "",
    };

    static Dictionary<string, Dictionary<string, object>> BuildProfiles()
    {
        var asr = Settings.Where(s => s.IsAsr).ToList();
        Dictionary<string, object> Base() => new()
        {
            ["rt"] = false, ["behavior"] = false, ["ioav"] = false, ["script"] = false,
            ["archives"] = false, ["netfiles"] = false, ["maps"] = 2, ["samples"] = 1,
        };
        var def = Base();
        def["pua"] = 0; def["netprot"] = 0; def["cfa"] = 0; def["cloudlevel"] = 0; def["cloudtimeout"] = 0;
        def["removable"] = true; def["email"] = true;
        foreach (var a in asr) def[a.Id] = 0;

        var high = Base();
        high["pua"] = 1; high["netprot"] = 1; high["cfa"] = 0; high["cloudlevel"] = 2; high["cloudtimeout"] = 20;
        high["removable"] = false; high["email"] = true;
        var highOff = new[] { "d1e49aac", "01443614", "a8f5898e", "c0033c00", "33ddedf1" };
        foreach (var a in asr) high[a.Id] = highOff.Any(h => a.AsrGuid!.StartsWith(h)) ? 0 : 1;

        var aggr = Base();
        aggr["pua"] = 1; aggr["netprot"] = 1; aggr["cfa"] = 0; aggr["cloudlevel"] = 4; aggr["cloudtimeout"] = 50;
        aggr["removable"] = false; aggr["email"] = false;
        foreach (var a in asr)
            aggr[a.Id] = a.AsrGuid!.StartsWith("a8f5898e") ? 0 : a.AsrGuid.StartsWith("01443614") || a.AsrGuid.StartsWith("d1e49aac") ? 6 : 1;

        var max = new Dictionary<string, object>(aggr) { ["cfa"] = 1, ["cloudlevel"] = 6 };
        foreach (var a in asr) max[a.Id] = a.AsrGuid!.StartsWith("a8f5898e") ? 0 : 1;

        return new() { ["Predefinito Windows"] = def, ["Alto"] = high, ["Aggressivo"] = aggr, ["Massimo"] = max };
    }

    /// <summary>Impostazioni per il minimo consumo di risorse (indipendenti dal profilo di protezione).</summary>
    public static Dictionary<string, object> LowImpact { get; } = new()
    {
        ["lowcpu"] = true, ["cpuload"] = 10, ["idleonly"] = true, ["throttleidle"] = false,
        ["catchupfull"] = true, ["catchupquick"] = false, ["schedday"] = 1, ["schedtype"] = 1,
        ["sigcheck"] = false, ["siginterval"] = 8,
    };

    // ───────────── lettura ─────────────

    public static DefenderStatus GetStatus()
    {
        var r = Sys.Ps("Get-MpComputerStatus | Select-Object AMRunningMode,RealTimeProtectionEnabled,IsTamperProtected,AntivirusSignatureLastUpdated,AntivirusSignatureVersion,QuickScanAge,FullScanAge,AMEngineVersion | ConvertTo-Json -Compress", 60_000);
        if (!r.Ok || string.IsNullOrWhiteSpace(r.Out))
            return new(false, false, false, "", null, "", -1, -1, "", r.Err.Trim());
        using var j = JsonDocument.Parse(r.Out);
        var e = j.RootElement;
        DateTime? upd = null;
        if (e.TryGetProperty("AntivirusSignatureLastUpdated", out var u) && u.ValueKind == JsonValueKind.String)
            upd = ParseMsDate(u.GetString());
        return new(true,
            e.GetProperty("RealTimeProtectionEnabled").GetBoolean(),
            e.TryGetProperty("IsTamperProtected", out var tp) && tp.ValueKind == JsonValueKind.True,
            e.GetProperty("AMRunningMode").GetString() ?? "",
            upd,
            e.GetProperty("AntivirusSignatureVersion").GetString() ?? "",
            (int)Math.Min(e.GetProperty("QuickScanAge").GetInt64(), int.MaxValue),
            (int)Math.Min(e.GetProperty("FullScanAge").GetInt64(), int.MaxValue),
            e.GetProperty("AMEngineVersion").GetString() ?? "", null);
    }

    static DateTime? ParseMsDate(string? s)
    {
        // formato "/Date(1764000000000)/"
        if (s is null) return null;
        var a = s.IndexOf('('); var b = s.IndexOf(')');
        if (a < 0 || b < a) return DateTime.TryParse(s, out var d) ? d : null;
        var num = s[(a + 1)..b];
        var cut = num.IndexOfAny(['+', '-'], 1);
        if (cut > 0) num = num[..cut];
        return long.TryParse(num, out var ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : null;
    }

    /// <summary>Legge i valori correnti. Le chiavi sono gli Id delle impostazioni.</summary>
    public static Dictionary<string, object?> Read()
    {
        var props = Settings.Where(s => !s.IsAsr).Select(s => s.Param).Distinct()
            .Concat(["AttackSurfaceReductionRules_Ids", "AttackSurfaceReductionRules_Actions"]);
        var r = Sys.Ps($"Get-MpPreference | Select-Object {string.Join(",", props)} | ConvertTo-Json -Compress", 60_000);
        if (!r.Ok) throw new InvalidOperationException("Get-MpPreference: " + r.Err.Trim());
        using var j = JsonDocument.Parse(r.Out);
        var e = j.RootElement;
        var res = new Dictionary<string, object?>();
        foreach (var s in Settings.Where(s => !s.IsAsr))
        {
            if (!e.TryGetProperty(s.Param, out var v)) { res[s.Id] = null; continue; }
            res[s.Id] = v.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => v.GetInt32(),
                JsonValueKind.Null => null,
                _ => v.ToString(),
            };
        }
        var ids = AsArray(e, "AttackSurfaceReductionRules_Ids");
        var acts = AsArray(e, "AttackSurfaceReductionRules_Actions");
        foreach (var s in Settings.Where(s => s.IsAsr))
        {
            var i = ids.FindIndex(x => x.Equals(s.AsrGuid, StringComparison.OrdinalIgnoreCase));
            res[s.Id] = i >= 0 && i < acts.Count && int.TryParse(acts[i], out var a) ? a : 0;
        }
        return res;
    }

    static List<string> AsArray(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return [];
        if (v.ValueKind == JsonValueKind.Array) return v.EnumerateArray().Select(x => x.ToString()).ToList();
        return [v.ToString()];
    }

    // ───────────── scrittura ─────────────

    static string PsLiteral(object v) => v switch
    {
        bool b => b ? "$true" : "$false",
        int i => i.ToString(CultureInfo.InvariantCulture),
        string s => "'" + s.Replace("'", "''") + "'",
        _ => Convert.ToString(v, CultureInfo.InvariantCulture)!,
    };

    /// <summary>
    /// Applica i valori (Id → valore) e li rilegge. Restituisce gli Id che Windows ha rifiutato
    /// (di solito per la Protezione dalle manomissioni o un criterio di gruppo).
    /// </summary>
    public static List<string> Apply(IReadOnlyDictionary<string, object> values)
    {
        var sb = new StringBuilder("$ErrorActionPreference='Continue'\n");
        var normal = values.Where(kv => Get(kv.Key) is { IsAsr: false }).ToList();
        if (normal.Count > 0)
            sb.AppendLine("Set-MpPreference " + string.Join(" ", normal.Select(kv => $"-{Get(kv.Key)!.Param} {PsLiteral(kv.Value)}")));
        var asr = values.Where(kv => Get(kv.Key) is { IsAsr: true }).ToList();
        if (asr.Count > 0)
            sb.AppendLine($"Add-MpPreference -AttackSurfaceReductionRules_Ids {string.Join(",", asr.Select(kv => "'" + Get(kv.Key)!.AsrGuid + "'"))} -AttackSurfaceReductionRules_Actions {string.Join(",", asr.Select(kv => PsLiteral(kv.Value)))}");
        Log.Info("Defender: " + sb.ToString().Trim());
        var r = Sys.Ps(sb.ToString(), 120_000);
        if (!string.IsNullOrWhiteSpace(r.Err)) Log.Warn("Defender stderr: " + r.Err.Trim());

        // Se un criterio di gruppo (lasciato ad es. da DefenderUI o da un altro tool) forza il valore,
        // Set-MpPreference viene ignorato: aggiorno anche il criterio, ma solo se esiste già.
        foreach (var kv in values)
        {
            if (!PolicyMap.TryGetValue(kv.Key, out var pol)) continue;
            var path = PolRoot + "\\" + pol.sub;
            if (RegAction.Read(path, pol.name) is null) continue;
            var v = kv.Value switch { bool b => (b ^ pol.invert) ? 1 : 0, int i => i, _ => Convert.ToInt32(kv.Value, CultureInfo.InvariantCulture) };
            try
            {
                RegAction.Dword(path, pol.name, v).Apply(BackupStore.Instance, "defender.policy");
                Log.Info($"Defender: criterio {path}\\{pol.name} = {v}");
            }
            catch (Exception ex) { Log.Warn($"Defender: criterio {pol.name} non scritto: {ex.Message}"); }
        }
        BackupStore.Instance.Save();

        var now = Read();
        var rejected = new List<string>();
        foreach (var kv in values)
        {
            var cur = now.GetValueOrDefault(kv.Key);
            if (!Same(cur, kv.Value)) rejected.Add(kv.Key);
        }

        // Le impostazioni di scansione rifiutate (es. dalla Protezione dalle manomissioni subito dopo l'installazione)
        // si possono comunque fissare come criterio; la protezione vera (tempo reale, cloud) non viene mai forzata così.
        var scanIds = new HashSet<string> { "cpuload", "lowcpu", "schedday", "schedtype", "idleonly", "throttleidle", "catchupfull", "catchupquick", "sigcheck", "siginterval" };
        var forced = false;
        foreach (var id in rejected.Where(scanIds.Contains).ToList())
        {
            var pol = PolicyMap[id];
            var v = values[id] switch { bool b => b ? 1 : 0, int i => i, var o => Convert.ToInt32(o, CultureInfo.InvariantCulture) };
            try { RegAction.Dword(PolRoot + "\\" + pol.sub, pol.name, v).Apply(BackupStore.Instance, "defender.policy"); forced = true; }
            catch (Exception ex) { Log.Warn($"Defender: criterio {pol.name}: {ex.Message}"); }
        }
        if (forced)
        {
            BackupStore.Instance.Save();
            Thread.Sleep(1500);
            now = Read();
            rejected = values.Where(kv => !Same(now.GetValueOrDefault(kv.Key), kv.Value)).Select(kv => kv.Key).ToList();
        }
        if (rejected.Count > 0) Log.Warn("Defender: non applicate " + string.Join(",", rejected));
        return rejected;
    }

    const string PolRoot = @"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender";

    /// <summary>Id impostazione → valore del criterio di gruppo equivalente (invert: il criterio è "Disable…" mentre il valore è "Enable…").</summary>
    static readonly Dictionary<string, (string sub, string name, bool invert)> PolicyMap = new()
    {
        ["cloudlevel"] = ("MpEngine", "MpCloudBlockLevel", false),
        ["cloudtimeout"] = ("MpEngine", "MpBafsExtendedTimeout", false),
        ["pua"] = ("", "PUAProtection", false),
        ["maps"] = ("Spynet", "SpynetReporting", false),
        ["samples"] = ("Spynet", "SubmitSamplesConsent", false),
        ["rt"] = ("Real-Time Protection", "DisableRealtimeMonitoring", false),
        ["behavior"] = ("Real-Time Protection", "DisableBehaviorMonitoring", false),
        ["ioav"] = ("Real-Time Protection", "DisableIOAVProtection", false),
        ["script"] = ("Real-Time Protection", "DisableScriptScanning", false),
        ["netprot"] = (@"Windows Defender Exploit Guard\Network Protection", "EnableNetworkProtection", false),
        ["cfa"] = (@"Windows Defender Exploit Guard\Controlled Folder Access", "EnableControlledFolderAccess", false),
        ["cpuload"] = ("Scan", "AvgCPULoadFactor", false),
        ["lowcpu"] = ("Scan", "LowCpuPriority", false),
        ["schedday"] = ("Scan", "ScheduleDay", false),
        ["schedtype"] = ("Scan", "ScanParameters", false),
        ["idleonly"] = ("Scan", "ScanOnlyIfIdle", false),
        ["throttleidle"] = ("Scan", "DisableCpuThrottleOnIdleScans", false),
        ["catchupfull"] = ("Scan", "DisableCatchupFullScan", false),
        ["catchupquick"] = ("Scan", "DisableCatchupQuickScan", false),
        ["sigcheck"] = ("Signature Updates", "CheckForSignaturesBeforeRunningScan", false),
        ["siginterval"] = ("Signature Updates", "SignatureUpdateInterval", false),
    };

    public static bool Same(object? a, object? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a is bool x && b is bool y) return x == y;
        return Convert.ToString(a, CultureInfo.InvariantCulture) == Convert.ToString(b, CultureInfo.InvariantCulture);
    }

    public static DefSetting? Get(string id) => Settings.FirstOrDefault(s => s.Id == id);

    /// <summary>Quale profilo corrisponde ai valori attuali (null = personalizzato).</summary>
    public static string? MatchProfile(IReadOnlyDictionary<string, object?> current) =>
        ProfileNames.FirstOrDefault(p => Profiles[p].All(kv => Same(current.GetValueOrDefault(kv.Key), kv.Value)));

    public static bool LowImpactActive(IReadOnlyDictionary<string, object?> current) =>
        LowImpact.All(kv => Same(current.GetValueOrDefault(kv.Key), kv.Value));

    // ───────────── esclusioni ─────────────

    public enum ExclusionType { Path, Process, Extension }

    public static List<(ExclusionType type, string value)> GetExclusions()
    {
        var r = Sys.Ps("$p=Get-MpPreference; @{P=@($p.ExclusionPath);X=@($p.ExclusionProcess);E=@($p.ExclusionExtension)} | ConvertTo-Json -Compress", 60_000);
        var list = new List<(ExclusionType, string)>();
        if (!r.Ok) return list;
        using var j = JsonDocument.Parse(r.Out);
        void Add(string key, ExclusionType t)
        {
            if (!j.RootElement.TryGetProperty(key, out var a) || a.ValueKind != JsonValueKind.Array) return;
            foreach (var x in a.EnumerateArray())
            {
                var s = x.ToString();
                if (!string.IsNullOrWhiteSpace(s) && !s.StartsWith("N/A")) list.Add((t, s));
            }
        }
        Add("P", ExclusionType.Path); Add("X", ExclusionType.Process); Add("E", ExclusionType.Extension);
        return list;
    }

    static string ExParam(ExclusionType t) => t switch { ExclusionType.Path => "ExclusionPath", ExclusionType.Process => "ExclusionProcess", _ => "ExclusionExtension" };

    public static void AddExclusion(ExclusionType t, string value)
    {
        var r = Sys.Ps($"Add-MpPreference -{ExParam(t)} {PsLiteral(value)}");
        if (!r.Ok) throw new InvalidOperationException(r.Err.Trim());
    }

    public static void RemoveExclusion(ExclusionType t, string value)
    {
        var r = Sys.Ps($"Remove-MpPreference -{ExParam(t)} {PsLiteral(value)}");
        if (!r.Ok) throw new InvalidOperationException(r.Err.Trim());
    }

    /// <summary>Cartelle consigliate da escludere (sviluppo e giochi) che esistono su questo PC.</summary>
    public static List<(string path, string why)> SuggestedExclusions()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var cands = new List<(string, string)>
        {
            (Path.Combine(local, "npm-cache"), "Cache di npm: migliaia di piccoli file"),
            (Path.Combine(home, ".nuget", "packages"), "Pacchetti NuGet già verificati al download"),
            (Path.Combine(local, "pip", "cache"), "Cache di pip"),
            (Path.Combine(home, ".cargo"), "Pacchetti Rust"),
            (Path.Combine(home, ".gradle"), "Cache Gradle"),
            (Path.Combine(pf86, "Steam", "steamapps"), "Giochi Steam: file enormi, già verificati da Steam"),
            (@"C:\Program Files\Epic Games", "Giochi Epic"),
            (@"D:\SteamLibrary", "Libreria giochi Steam"),
            (@"D:\Games", "Cartella giochi"),
        };
        return cands.Where(c => Directory.Exists(c.Item1)).ToList();
    }

    // ───────────── azioni ─────────────

    public static CmdResult QuickScan() => Sys.Ps("Start-MpScan -ScanType QuickScan; 'ok'", 3_600_000);
    public static CmdResult FullScan() => Sys.Ps("Start-MpScan -ScanType FullScan; 'ok'", 24 * 3_600_000);

    /// <summary>Aggiorna le definizioni; se Windows Update è spento usa direttamente i server Microsoft (MMPC).</summary>
    public static CmdResult UpdateSignatures()
    {
        // Con Windows Update spento "MicrosoftUpdateServer" risponde ok senza scaricare niente:
        // se la versione non cambia provo direttamente i server antimalware di Microsoft (MMPC).
        var before = GetStatus().SignatureVersion;
        var r = Sys.Ps("Update-MpSignature -UpdateSource MicrosoftUpdateServer; 'ok'", 600_000);
        if (r.Ok && GetStatus().SignatureVersion != before) return r;
        var mp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        var m = Sys.Run(mp, "-SignatureUpdate -MMPC", 600_000);
        Log.Info($"Defender: definizioni {before} → {GetStatus().SignatureVersion} (MMPC exit {m.ExitCode})");
        return m;
    }

    public static List<DefenderThreat> Threats()
    {
        var r = Sys.Ps("@(Get-MpThreatDetection | Sort-Object InitialDetectionTime -Descending | Select-Object -First 50 | % { [pscustomobject]@{ W=$_.InitialDetectionTime.ToString('o'); N=(Get-MpThreat -ThreatID $_.ThreatID -EA SilentlyContinue).ThreatName; R=($_.Resources -join '; '); A=$_.ActionSuccess } }) | ConvertTo-Json -Compress", 60_000);
        var list = new List<DefenderThreat>();
        if (!r.Ok || string.IsNullOrWhiteSpace(r.Out)) return list;
        using var j = JsonDocument.Parse(r.Out);
        var arr = j.RootElement.ValueKind == JsonValueKind.Array ? j.RootElement.EnumerateArray().ToList() : [j.RootElement];
        foreach (var t in arr)
            list.Add(new(DateTime.TryParse(t.GetProperty("W").GetString(), out var d) ? d : DateTime.MinValue,
                t.GetProperty("N").ToString(), t.GetProperty("R").ToString(),
                t.GetProperty("A").ValueKind == JsonValueKind.True ? "Rimossa/bloccata" : "Da verificare"));
        return list;
    }

    // ───────────── notifiche ─────────────

    const string NotifKey = @"HKLM\SOFTWARE\Microsoft\Windows Defender Security Center\Notifications";

    /// <summary>Riepiloghi "nessuna minaccia trovata" disattivati (gli avvisi di minaccia restano sempre).</summary>
    public static bool SummaryNotificationsOff
    {
        get => RegAction.Read(NotifKey, "DisableEnhancedNotifications") is int i && i == 1;
        set
        {
            var a = RegAction.Dword(NotifKey, "DisableEnhancedNotifications", value ? 1 : 0);
            a.Apply(BackupStore.Instance, "defender.notif");
            BackupStore.Instance.Save();
        }
    }

    // ───────────── DefenderUI-like: avvio automatico di Sicurezza di Windows nella tray ─────────────

    public const string TamperHelp = "La Protezione dalle manomissioni blocca le modifiche fatte dai programmi (anche da Snello). Spegnila in Sicurezza di Windows → Protezione da virus e minacce → Gestisci impostazioni, applica le modifiche, poi riaccendila: le impostazioni restano.";
}
