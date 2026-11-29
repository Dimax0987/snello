using static Snello.Core.RegAction;

namespace Snello.Core;

public static partial class Catalog
{
    const string Pol = @"HKLM\SOFTWARE\Policies\Microsoft\Windows";
    const string Cdm = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    const string Adv = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    // proprietà (non campi) così l'ordine di inizializzazione tra i file parziali non conta
    static string[] L => ["leggero", "bilanciato", "aggressivo"];
    static string[] B => ["bilanciato", "aggressivo"];
    static string[] A => ["aggressivo"];

    public static IReadOnlyList<Tweak> Privacy { get; } =
    [
        new Tweak
        {
            Id = "priv.telemetry", Category = "privacy", Group = "Telemetria",
            Title = "Telemetria al minimo",
            Description = "Riduce al minimo i dati di diagnostica inviati a Microsoft (livello \"Sicurezza\", disponibile sulle edizioni Enterprise/IoT) e spegne il servizio DiagTrack che li raccoglie in background.",
            Profiles = L,
            Actions =
            [
                Dword($@"{Pol}\DataCollection", "AllowTelemetry", 0),
                Dword(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", 0),
                Dword($@"{Pol}\DataCollection", "DoNotShowFeedbackNotifications", 1),
                new ServiceAction("DiagTrack", 4, 2),
                new ServiceAction("dmwappushservice", 4, 3),
            ],
        },
        new Tweak
        {
            Id = "priv.telemetry_tasks", Category = "privacy", Group = "Telemetria",
            Title = "Attività pianificate di telemetria",
            Description = "Disattiva le attività che di notte analizzano programmi e hardware per inviare statistiche a Microsoft (Compatibility Appraiser, CEIP, raccolta dati dischi). Libera CPU e disco quando il PC è inattivo.",
            Profiles = B,
            Actions =
            [
                new TaskAction(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser"),
                new TaskAction(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp"),
                new TaskAction(@"\Microsoft\Windows\Application Experience\ProgramDataUpdater"),
                new TaskAction(@"\Microsoft\Windows\Application Experience\StartupAppTask"),
                new TaskAction(@"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator"),
                new TaskAction(@"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip"),
                new TaskAction(@"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector"),
                new TaskAction(@"\Microsoft\Windows\Feedback\Siuf\DmClient"),
                new TaskAction(@"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload"),
                new TaskAction(@"\Microsoft\Windows\Windows Error Reporting\QueueReporting"),
            ],
        },
        new Tweak
        {
            Id = "priv.adid", Category = "privacy", Group = "Pubblicità",
            Title = "ID pubblicitario",
            Description = "Disattiva l'identificativo che le app usano per mostrarti pubblicità personalizzata.",
            Profiles = L,
            Actions =
            [
                Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1),
                Dword($@"{Pol}\AdvertisingInfo", "DisabledByGroupPolicy", 1),
            ],
        },
        new Tweak
        {
            Id = "priv.tailored", Category = "privacy", Group = "Pubblicità",
            Title = "Esperienze personalizzate",
            Description = "Impedisce a Microsoft di usare i dati di diagnostica per suggerimenti, consigli e offerte \"su misura\".",
            Profiles = L,
            Actions =
            [
                Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1),
                Dword(@"HKCU\Software\Policies\Microsoft\Windows\CloudContent", "DisableTailoredExperiencesWithDiagnosticData", 1),
            ],
        },
        new Tweak
        {
            Id = "priv.suggestions", Category = "privacy", Group = "Pubblicità",
            Title = "Suggerimenti, app sponsorizzate e consigli",
            Description = "Toglie le app sponsorizzate che si installano da sole, i suggerimenti nel menu Start e nelle Impostazioni, i \"consigli e trucchi\" e la pubblicità nella schermata di blocco.",
            Profiles = L,
            Actions =
            [
                Dword(Cdm, "SilentInstalledAppsEnabled", 0, 1),
                Dword(Cdm, "SystemPaneSuggestionsEnabled", 0, 1),
                Dword(Cdm, "SoftLandingEnabled", 0, 1),
                Dword(Cdm, "SubscribedContent-338388Enabled", 0, 1),
                Dword(Cdm, "SubscribedContent-338389Enabled", 0, 1),
                Dword(Cdm, "SubscribedContent-338393Enabled", 0, 1),
                Dword(Cdm, "SubscribedContent-353694Enabled", 0, 1),
                Dword(Cdm, "SubscribedContent-353696Enabled", 0, 1),
                Dword(Cdm, "SubscribedContent-310093Enabled", 0, 1),
                Dword(Cdm, "RotatingLockScreenOverlayEnabled", 0, 1),
                Dword(Cdm, "PreInstalledAppsEnabled", 0, 1),
                Dword(Cdm, "OemPreInstalledAppsEnabled", 0, 1),
                Dword($@"{Pol}\CloudContent", "DisableWindowsConsumerFeatures", 1),
                Dword($@"{Pol}\CloudContent", "DisableConsumerAccountStateContent", 1),
                Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, 1),
            ],
        },
        new Tweak
        {
            Id = "priv.start_recommend", Category = "privacy", Group = "Pubblicità",
            Title = "Consigli nel menu Start",
            Description = "Nasconde i siti e le app \"consigliate\" nel menu Start e le notifiche promozionali sull'account Microsoft.",
            Profiles = L,
            Actions =
            [
                Dword(Adv, "Start_IrisRecommendations", 0, 1),
                Dword(Adv, "Start_AccountNotifications", 0, 1),
            ],
        },
        new Tweak
        {
            Id = "priv.explorer_ads", Category = "privacy", Group = "Pubblicità",
            Title = "Pubblicità in Esplora file",
            Description = "Disattiva le notifiche del provider di sincronizzazione (pubblicità OneDrive/Microsoft 365) dentro Esplora file.",
            Profiles = L,
            Actions = [Dword(Adv, "ShowSyncProviderNotifications", 0, 1)],
        },
        new Tweak
        {
            Id = "priv.bing_search", Category = "privacy", Group = "Ricerca",
            Title = "Ricerca web (Bing) nel menu Start",
            Description = "Quando cerchi dal menu Start vengono mostrati solo i risultati del PC, senza mandare quello che scrivi a Bing. La ricerca diventa anche più rapida.",
            Profiles = L,
            Actions =
            [
                Dword(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1),
                Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0),
                Dword($@"{Pol}\Windows Search", "DisableWebSearch", 1),
                Dword($@"{Pol}\Windows Search", "ConnectedSearchUseWeb", 0),
            ],
        },
        new Tweak
        {
            Id = "priv.search_highlights", Category = "privacy", Group = "Ricerca",
            Title = "Contenuti in evidenza nella ricerca",
            Description = "Toglie le immagini e le notizie del giorno che compaiono nel pannello di ricerca.",
            Profiles = L,
            Actions =
            [
                Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0, 1),
                Dword($@"{Pol}\Windows Search", "EnableDynamicContentInWSB", 0),
            ],
        },
        new Tweak
        {
            Id = "priv.activity", Category = "privacy", Group = "Cronologia",
            Title = "Cronologia attività",
            Description = "Windows smette di registrare quali app, file e siti apri (la vecchia \"Sequenza temporale\").",
            Profiles = L,
            Actions =
            [
                Dword($@"{Pol}\System", "EnableActivityFeed", 0),
                Dword($@"{Pol}\System", "PublishUserActivities", 0),
                Dword($@"{Pol}\System", "UploadUserActivities", 0),
            ],
        },
        new Tweak
        {
            Id = "priv.app_tracking", Category = "privacy", Group = "Cronologia",
            Title = "Tracciamento delle app avviate",
            Description = "Windows non tiene più traccia di quali programmi avvii per ordinare Start e ricerca.",
            Profiles = B,
            Actions = [Dword(Adv, "Start_TrackProgs", 0, 1)],
        },
        new Tweak
        {
            Id = "priv.location", Category = "privacy", Group = "Sensori",
            Title = "Localizzazione",
            Description = "Disattiva il servizio di posizione per tutto il sistema. Meteo, mappe e \"trova il mio dispositivo\" non sapranno dove sei.",
            Risk = Risk.Caution,
            Profiles = A,
            Actions =
            [
                Str(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location", "Value", "Deny", "Allow"),
                Dword($@"{Pol}\LocationAndSensors", "DisableLocation", 1),
                new ServiceAction("lfsvc", 4, 3),
            ],
        },
        new Tweak
        {
            Id = "priv.inking", Category = "privacy", Group = "Input",
            Title = "Personalizzazione scrittura e digitazione",
            Description = "Windows smette di raccogliere quello che scrivi a mano o digiti per \"imparare\" il tuo dizionario personale.",
            Profiles = L,
            Actions =
            [
                Dword(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, 0),
                Dword(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1, 0),
                Dword(@"HKCU\Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0, 1),
                Dword(@"HKCU\Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", 0, 1),
            ],
        },
        new Tweak
        {
            Id = "priv.speech", Category = "privacy", Group = "Input",
            Title = "Riconoscimento vocale online",
            Description = "La dettatura vocale non invia la tua voce ai server Microsoft (resta solo quella offline).",
            Profiles = L,
            Actions = [Dword(@"HKCU\Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0, 1)],
        },
        new Tweak
        {
            Id = "priv.feedback", Category = "privacy", Group = "Telemetria",
            Title = "Richieste di feedback",
            Description = "Windows non ti chiede più \"Come valuti la tua esperienza?\".",
            Profiles = L,
            Actions =
            [
                Dword(@"HKCU\Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0),
                Dword($@"{Pol}\DataCollection", "DoNotShowFeedbackNotifications", 1),
            ],
        },
        new Tweak
        {
            Id = "priv.error_reporting", Category = "privacy", Group = "Telemetria",
            Title = "Segnalazione errori a Microsoft",
            Description = "Quando un programma si blocca, Windows non prepara e non invia più il rapporto a Microsoft. Risparmia disco (i dump) e CPU dopo i crash.",
            Profiles = B,
            Actions =
            [
                Dword(@"HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1),
                Dword($@"{Pol}\Windows Error Reporting", "Disabled", 1),
                new ServiceAction("WerSvc", 4, 3),
            ],
        },
        new Tweak
        {
            Id = "priv.clipboard_cloud", Category = "privacy", Group = "Cronologia",
            Title = "Sincronizzazione appunti nel cloud",
            Description = "Gli appunti non vengono copiati sugli altri dispositivi del tuo account. La cronologia appunti locale (Win+V) continua a funzionare.",
            Profiles = L,
            Actions = [Dword($@"{Pol}\System", "AllowCrossDeviceClipboard", 0)],
        },
    ];
}
