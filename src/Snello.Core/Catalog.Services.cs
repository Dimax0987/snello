namespace Snello.Core;

public static partial class Catalog
{
    /// <summary>Un servizio (o un gruppo di servizi collegati) da disattivare. def = tipo di avvio predefinito di Windows.</summary>
    static Tweak Svc(string id, string group, string title, string desc, string[] profiles, Risk risk, string? warn, params (string name, int def)[] svcs) => new()
    {
        Id = "svc." + id, Category = "services", Group = group,
        Title = title, Description = desc, Profiles = profiles, Risk = risk, Warning = warn,
        Actions = svcs.Select(s => (TweakAction)new ServiceAction(s.name, 4, s.def)).ToArray(),
    };

    const string Safe = "Inutili sulla maggior parte dei PC";
    const string Dep = "Dipende da cosa usi";

    public static IReadOnlyList<Tweak> Services { get; } =
    [
        Svc("fax", Safe, "Fax", "Servizio per inviare e ricevere fax dal PC.", L, Risk.Safe, null, ("Fax", 3)),
        Svc("wsearch", Safe, "Windows Search (indicizzazione)",
            "Indicizza continuamente file, email e impostazioni per velocizzare la ricerca. È tra i servizi che usano più disco e CPU. Senza, la ricerca di Start trova ancora app e impostazioni, ma la ricerca dentro i file diventa lenta: per i file usa Everything.",
            B, Risk.Safe, null, ("WSearch", 2)),
        Svc("maps", Safe, "Gestione mappe scaricate", "Scarica e aggiorna le mappe offline dell'app Mappe.", L, Risk.Safe, null, ("MapsBroker", 2)),
        Svc("remotereg", Safe, "Registro di sistema remoto", "Permette di modificare il registro di questo PC da un altro computer. Pericoloso se lasciato attivo.", L, Risk.Safe, null, ("RemoteRegistry", 4)),
        Svc("retaildemo", Safe, "Demo per i negozi", "Modalità dimostrativa dei PC esposti nei negozi.", L, Risk.Safe, null, ("RetailDemo", 3)),
        Svc("trkwks", Safe, "Rilevamento collegamenti distribuiti", "Aggiorna i collegamenti ai file spostati tra PC di una rete aziendale NTFS.", B, Risk.Safe, null, ("TrkWks", 2)),
        Svc("wmpnet", Safe, "Condivisione rete Windows Media Player", "Condivide la libreria del vecchio Windows Media Player in rete.", L, Risk.Safe, null, ("WMPNetworkSvc", 3)),
        Svc("wallet", Safe, "Portafoglio e pagamenti NFC", "Servizi per pagamenti contactless e Wallet, inutilizzati su PC.", L, Risk.Safe, null, ("WalletService", 3), ("SEMgrSvc", 3)),
        Svc("insider", Safe, "Programma Windows Insider", "Serve solo per ricevere le build di anteprima di Windows.", L, Risk.Safe, null, ("wisvc", 3)),
        Svc("parental", Safe, "Controllo genitori", "Monitora l'uso del PC per Microsoft Family Safety.", L, Risk.Safe, null, ("WpcMonSvc", 3)),
        Svc("alljoyn", Safe, "AllJoyn Router", "Protocollo per dispositivi IoT domestici, praticamente mai usato.", L, Risk.Safe, null, ("AJRouter", 3)),
        Svc("sms", Safe, "Router SMS", "Instrada gli SMS per i PC con SIM.", L, Risk.Safe, null, ("SmsRouter", 3)),
        Svc("branchcache", Safe, "BranchCache", "Cache di file condivisa per le filiali aziendali.", L, Risk.Safe, null, ("PeerDistSvc", 3)),
        Svc("werplus", Safe, "Supporto segnalazione problemi", "Supporto del Pannello di controllo per i rapporti errori.", B, Risk.Safe, null, ("wercplsupport", 3)),
        Svc("winrm", Safe, "Gestione remota Windows (WinRM)", "Permette di gestire il PC da remoto via PowerShell; inutile su un PC di casa.", B, Risk.Safe, null, ("WinRM", 3)),
        Svc("iscsi", Safe, "Iniziatore iSCSI", "Collega dischi di rete aziendali (SAN).", L, Risk.Safe, null, ("MSiSCSI", 3)),
        Svc("sensors", Safe, "Sensori", "Gestisce accelerometro, giroscopio e sensore di luce. Sui portatili e tablet con rotazione automatica dello schermo serve.",
            B, Risk.Caution, "Lascialo su tablet e 2-in-1.", ("SensorService", 3), ("SensrSvc", 3), ("SensorDataService", 3)),
        Svc("smartcard", Safe, "Smart card", "Lettori di smart card (es. firma digitale, CNS, carta d'identità elettronica).",
            B, Risk.Caution, "Lascialo se usi CIE/CNS o firma digitale con lettore.", ("SCardSvr", 3), ("ScDeviceEnum", 3), ("SCPolicySvc", 3)),
        Svc("hyperv_guest", Safe, "Servizi guest Hyper-V", "Servono solo quando Windows gira dentro una macchina virtuale Hyper-V. Su un PC vero non fanno niente.",
            B, Risk.Caution, "Non disattivarli se questo Windows è una macchina virtuale.",
            ("vmickvpexchange", 3), ("vmicguestinterface", 3), ("vmicshutdown", 3), ("vmicheartbeat", 3), ("vmicvmsession", 3), ("vmicrdv", 3), ("vmictimesync", 3), ("vmicvss", 3)),

        Svc("mixedreality", Safe, "Realtà mista", "Servizi per i visori Windows Mixed Reality (dati spaziali, percezione, OpenXR). Inutili senza un visore.",
            A, Risk.Safe, null, ("SharedRealitySvc", 3), ("spectrum", 3), ("MixedRealityOpenXRSvc", 3)),
        Svc("assignedaccess", Safe, "Accesso assegnato (chiosco)", "Modalità chiosco: un PC bloccato su una sola app, usato nei negozi e nelle reception.",
            A, Risk.Safe, null, ("AssignedAccessManagerSvc", 3)),
        Svc("qwave", Safe, "QWAVE", "Dà priorità allo streaming audio/video in una rete domestica con dispositivi compatibili; ormai praticamente inutilizzato.",
            A, Risk.Safe, null, ("QWAVE", 3)),
        Svc("troubleshooting", Safe, "Risoluzione problemi consigliata", "Esegue in automatico gli strumenti di risoluzione problemi che Microsoft consiglia per il tuo PC.",
            A, Risk.Safe, null, ("TroubleshootingSvc", 3)),
        Svc("naturalauth", Safe, "Autenticazione naturale", "Blocco dinamico: blocca il PC quando ti allontani con il telefono associato via Bluetooth.",
            A, Risk.Safe, null, ("NaturalAuthentication", 3)),
        Svc("gamebroadcast", Safe, "Trasmissione e registrazione giochi", "Registrazione e streaming dei giochi della Game Bar (GameDVR/Broadcast).",
            A, Risk.Safe, null, ("BcastDVRUserService", 3)),
        Svc("syncmessaging", Safe, "Messaggistica e sincronizzazione", "Sincronizzano posta, contatti, calendario e messaggi per le app Posta, Contatti e Calendario di Windows.",
            A, Risk.Safe, null, ("MessagingService", 3), ("OneSyncSvc", 2), ("UnistoreSvc", 3), ("UserDataSvc", 3), ("PimIndexMaintenanceSvc", 3)),
        Svc("offlinefiles", Safe, "File offline", "Tiene copie locali delle cartelle di rete aziendali per usarle senza connessione.",
            A, Risk.Safe, null, ("CscService", 3)),
        Svc("phone", Dep, "Telefonia", "Gestione delle chiamate dal PC (vecchi modem, alcune app VoIP).", B, Risk.Caution, "Alcuni programmi VoIP e i modem lo usano.", ("TapiSrv", 3), ("PhoneSvc", 3)),
        Svc("hotspot", Dep, "Hotspot mobile", "Permette di condividere la connessione del PC con altri dispositivi.", B, Risk.Caution, "Serve se usi il PC come hotspot Wi-Fi.", ("icssvc", 3), ("SharedAccess", 3)),
        Svc("print", Dep, "Stampa (spooler)", "Gestisce le stampanti e la coda di stampa. Anche le stampanti virtuali (Microsoft Print to PDF) smettono di funzionare.",
            A, Risk.Caution, "Lascialo se stampi o salvi in PDF tramite \"Stampa\".", ("Spooler", 2), ("PrintNotify", 3)),
        Svc("fax_scan", Dep, "Acquisizione immagini (WIA)", "Usato da scanner e da alcune fotocamere collegate via USB.", A, Risk.Caution, "Lascialo se hai uno scanner.", ("stisvc", 3)),
        Svc("bluetooth", Dep, "Bluetooth", "Cuffie, mouse, tastiere e controller Bluetooth.", [], Risk.Caution, "Disattivalo solo se il PC non usa il Bluetooth.", ("bthserv", 3), ("BTAGService", 3), ("BthAvctpSvc", 3)),
        Svc("biometric", Dep, "Biometria (impronta/viso)", "Lettore di impronte e riconoscimento facciale di Windows Hello.", A, Risk.Caution, "Lascialo se sblocchi il PC con impronta o viso.", ("WbioSrvc", 3)),
        Svc("rdp", Dep, "Desktop remoto (in entrata)", "Permette ad altri PC di collegarsi a questo con Desktop remoto. AnyDesk e simili non lo usano.",
            B, Risk.Caution, "Lascialo se ti colleghi a questo PC con Desktop remoto Microsoft.", ("TermService", 3), ("UmRdpService", 3), ("SessionEnv", 3)),
        Svc("sysmain", Dep, "SysMain (Superfetch)", "Spegne del tutto SysMain. Attenzione: SysMain gestisce anche la compressione della memoria e l'unione delle pagine, che fanno RISPARMIARE RAM. Per consumare poco è meglio lasciarlo acceso e spegnere solo il precaricamento (\"Niente precaricamento delle app\" in Debloat).",
            [], Risk.Caution, "Spegnendolo Windows usa più RAM (niente compressione della memoria).", ("SysMain", 2)),
        Svc("diagnostics", Dep, "Diagnostica e risoluzione problemi", "Servizi che rilevano i problemi e alimentano gli strumenti di risoluzione problemi di Windows.",
            A, Risk.Caution, "Gli strumenti \"Risolvi problemi\" di Windows non funzioneranno.", ("DPS", 2), ("WdiServiceHost", 3), ("WdiSystemHost", 3), ("diagsvc", 3)),
        Svc("pca", Dep, "Assistente compatibilità programmi", "Controlla i programmi vecchi e propone impostazioni di compatibilità dopo un errore.", A, Risk.Caution, null, ("PcaSvc", 2)),
        Svc("backup", Dep, "Backup di Windows", "Servizi del Backup di Windows (immagine di sistema) e del motore di backup a blocchi. Se fai le immagini del disco con un altro programma non servono. \"Copia shadow del volume\" resta attiva, perché la usano i programmi di backup e i punti di ripristino.",
            B, Risk.Caution, "Lascialo se usi il Backup di Windows o \"Crea un'immagine di sistema\".", ("SDRSVC", 3), ("wbengine", 3)),
        Svc("filehistory", Dep, "Cronologia file", "Backup automatico delle versioni dei file su un disco esterno.", B, Risk.Caution, "Lascialo se usi Cronologia file per i backup.", ("fhsvc", 3)),
        Svc("cdp", Dep, "Dispositivi connessi", "Condivisione nelle vicinanze, Collegamento al telefono e sincronizzazione tra dispositivi.", A, Risk.Caution, "Condivisione nelle vicinanze e Collegamento al telefono smettono di funzionare.", ("CDPSvc", 2)),
        Svc("netlogon", Dep, "Accesso rete (dominio)", "Serve solo per i PC collegati a un dominio aziendale.", B, Risk.Caution, "Lascialo se il PC è in un dominio aziendale.", ("Netlogon", 3)),
    ];

    public static IEnumerable<Tweak> All => Privacy.Concat(Debloat).Concat(Services).Concat(WindowsUpdate.Options);
    public static Tweak? Find(string id) => All.FirstOrDefault(t => t.Id == id);
}
