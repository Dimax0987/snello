using static Snello.Core.RegAction;

namespace Snello.Core;

public static partial class Catalog
{
    static Tweak App(string id, string title, string desc, string[] profiles, Risk risk = Risk.Safe, string? warn = null, params string[] pkgs) => new()
    {
        Id = "app." + id, Category = "debloat", Group = "App preinstallate",
        Title = title, Description = desc + " Si può reinstallare in seguito con winget o dal Microsoft Store.",
        Profiles = profiles, Risk = risk, Warning = warn,
        Actions = pkgs.Select(p => (TweakAction)new AppxAction(p)).ToArray(),
    };

    static Tweak Tasks(string id, string title, string desc, params string[] paths) => new()
    {
        Id = "task." + id, Category = "debloat", Group = "Attività pianificate",
        Title = title, Description = desc + " Le attività vengono solo disattivate, non cancellate.",
        Profiles = B, Actions = paths.Select(p => (TweakAction)new TaskAction(p)).ToArray(),
    };

    public static IReadOnlyList<Tweak> Debloat { get; } =
    [
        // ── Intelligenza artificiale ──
        new Tweak
        {
            Id = "ai.copilot", Category = "debloat", Group = "Intelligenza artificiale",
            Title = "Copilot",
            Description = "Rimuove l'app Copilot e ne blocca il ritorno tramite criterio. Toglie anche il tasto Copilot dalla barra delle applicazioni.",
            Profiles = B,
            Actions =
            [
                new AppxAction("Microsoft.Copilot"),
                new AppxAction("Microsoft.Windows.Ai.Copilot.Provider"),
                Dword(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                Dword(Adv, "ShowCopilotButton", 0, 1),
            ],
        },
        new Tweak
        {
            Id = "ai.recall", Category = "debloat", Group = "Intelligenza artificiale",
            Title = "Recall e analisi IA dello schermo",
            Description = "Impedisce a Recall di fotografare periodicamente lo schermo e ne disattiva la funzionalità. Sui PC senza NPU di solito non è presente.",
            Profiles = B, NeedsReboot = true,
            Actions =
            [
                Dword($@"{Pol}\WindowsAI", "DisableAIDataAnalysis", 1),
                Dword($@"{Pol}\WindowsAI", "AllowRecallEnablement", 0),
                Dword(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
                new FeatureAction("Recall"),
            ],
        },
        new Tweak
        {
            Id = "ai.click_to_do", Category = "debloat", Group = "Intelligenza artificiale",
            Title = "Click to Do e azioni IA in Esplora file",
            Description = "Disattiva Click to Do e le \"Azioni IA\" nel menu contestuale dei file.",
            Profiles = B,
            Actions =
            [
                Dword($@"{Pol}\WindowsAI", "DisableClickToDo", 1),
                Dword(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo", 1),
            ],
        },
        new Tweak
        {
            Id = "ai.paint_notepad", Category = "debloat", Group = "Intelligenza artificiale",
            Title = "Funzioni IA in Paint e Blocco note",
            Description = "Disattiva Cocreator, riempimento generativo e \"Riscrivi\" con IA in Paint e Blocco note (che altrimenti scaricano modelli e contattano i server).",
            Profiles = A,
            Actions =
            [
                Dword(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint", "DisableCocreator", 1),
                Dword(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint", "DisableGenerativeFill", 1),
                Dword(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint", "DisableImageCreator", 1),
                Dword(@"HKLM\SOFTWARE\Policies\WindowsNotepad", "DisableAIFeatures", 1),
            ],
        },

        // ── Componenti di Windows ──
        new Tweak
        {
            Id = "sys.widgets", Category = "debloat", Group = "Componenti di Windows",
            Title = "Widget e Notizie",
            Description = "Rimuove il pannello Widget (notizie, meteo, borsa). È uno dei processi più pesanti in background: usa da 100 a 300 MB di RAM con WebView.",
            Profiles = L,
            Actions =
            [
                Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0),
                new AppxAction("MicrosoftWindows.Client.WebExperience"),
            ],
        },
        new Tweak
        {
            Id = "sys.onedrive", Category = "debloat", Group = "Componenti di Windows",
            Title = "OneDrive",
            Description = "Disinstalla OneDrive e ne blocca la reinstallazione automatica. I file già sincronizzati restano nella cartella OneDrive del tuo profilo.",
            Risk = Risk.Caution, Warning = "Se usi OneDrive per i backup dei documenti, lascialo.",
            Profiles = B,
            Actions =
            [
                Dword($@"{Pol}\OneDrive", "DisableFileSyncNGSC", 1),
                new ScriptAction("onedrive", "disinstalla OneDrive",
                    check: @"$p=@(""$env:LOCALAPPDATA\Microsoft\OneDrive\OneDrive.exe"",""$env:ProgramFiles\Microsoft OneDrive\OneDrive.exe"",""${env:ProgramFiles(x86)}\Microsoft OneDrive\OneDrive.exe""); if ($p | ? { Test-Path $_ }) { '0' } else { '1' }",
                    apply: @"$ErrorActionPreference='Continue'; Get-Process OneDrive -EA SilentlyContinue | Stop-Process -Force
$s=@(""$env:SystemRoot\System32\OneDriveSetup.exe"",""$env:SystemRoot\SysWOW64\OneDriveSetup.exe"") + @(Get-ChildItem ""$env:LOCALAPPDATA\Microsoft\OneDrive\*\OneDriveSetup.exe"",""$env:ProgramFiles\Microsoft OneDrive\*\OneDriveSetup.exe"" -EA SilentlyContinue | % FullName)
foreach($x in $s){ if(Test-Path $x){ Start-Process $x '/uninstall /allusers' -Wait -EA SilentlyContinue; Start-Process $x '/uninstall' -Wait -EA SilentlyContinue } }
winget uninstall --id Microsoft.OneDrive --silent --accept-source-agreements --disable-interactivity 2>$null | Out-Null
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name OneDrive -EA SilentlyContinue
'ok'"),
            ],
        },
        new Tweak
        {
            Id = "sys.edge", Category = "debloat", Group = "Componenti di Windows",
            Title = "Microsoft Edge",
            Description = "Disinstalla il browser Edge (permesso in Europa dal DMA) e ferma i suoi servizi di aggiornamento. WebView2, che serve a molti programmi, NON viene toccato.",
            Risk = Risk.Risky, Warning = "Prima installa un altro browser. Alcuni link di Windows (guida, widget) potrebbero non aprirsi.",
            Profiles = A,
            Actions =
            [
                new ScriptAction("edge", "disinstalla Microsoft Edge",
                    check: @"$e=""${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe""; if (Test-Path $e) { '0' } else { '1' }",
                    apply: @"$ErrorActionPreference='Continue'
Get-Process msedge -EA SilentlyContinue | Stop-Process -Force
$k='HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdateDev'; New-Item $k -Force | Out-Null; Set-ItemProperty $k AllowUninstall 1 -Type DWord
$st='HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft Edge'; if (Test-Path $st) { Remove-ItemProperty $st NoRemove -EA SilentlyContinue }
# Il programma di disinstallazione di Edge rifiuta ('sticky') se non trova il vecchio Edge di sistema:
# creo un file segnaposto vuoto e lo tolgo alla fine.
$stubDir = ""$env:SystemRoot\SystemApps\Microsoft.MicrosoftEdge_8wekyb3d8bbwe""
$madeStub = $false
if (-not (Test-Path ""$stubDir\MicrosoftEdge.exe"")) { New-Item -ItemType Directory -Force $stubDir | Out-Null; New-Item -ItemType File ""$stubDir\MicrosoftEdge.exe"" | Out-Null; $madeStub = $true }
$setup = Get-ChildItem ""${env:ProgramFiles(x86)}\Microsoft\Edge\Application\*\Installer\setup.exe"" -EA SilentlyContinue | Select-Object -First 1
if ($setup) { Start-Process $setup.FullName -ArgumentList '--uninstall','--system-level','--verbose-logging','--force-uninstall' -Wait }
Start-Sleep 2
if ($madeStub) { Remove-Item ""$stubDir\MicrosoftEdge.exe"" -Force -EA SilentlyContinue }
Get-ChildItem ""$env:PUBLIC\Desktop\Microsoft Edge.lnk"",""$env:USERPROFILE\Desktop\Microsoft Edge.lnk"",""$env:ProgramData\Microsoft\Windows\Start Menu\Programs\Microsoft Edge.lnk"" -EA SilentlyContinue | Remove-Item -Force
New-Item 'HKLM:\SOFTWARE\Microsoft\EdgeUpdate' -Force | Out-Null; Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\EdgeUpdate' DoNotUpdateToEdgeWithChromium 1 -Type DWord
if (Test-Path ""${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"") { throw 'Edge ancora presente' }
'ok'"),
                // EdgeUpdate riattiva da solo i suoi servizi tramite le sue attività pianificate: le spengo prima
                new ScriptAction("edge_tasks", "disattiva le attività di aggiornamento di Edge",
                    check: @"$t=@(Get-ScheduledTask -TaskName 'MicrosoftEdgeUpdate*' -EA SilentlyContinue); if ($t.Count -eq 0) { 'NA' } elseif (@($t | ? State -ne 'Disabled').Count -eq 0) { '1' } else { '0' }",
                    apply: @"Get-ScheduledTask -TaskName 'MicrosoftEdgeUpdate*' -EA SilentlyContinue | Disable-ScheduledTask | Out-Null; 'ok'",
                    revert: @"Get-ScheduledTask -TaskName 'MicrosoftEdgeUpdate*' -EA SilentlyContinue | Enable-ScheduledTask | Out-Null; 'ok'"),
                new ServiceAction("edgeupdate", 4, 2),
                new ServiceAction("edgeupdatem", 4, 3),
            ],
        },
        new Tweak
        {
            Id = "sys.store", Category = "debloat", Group = "Componenti di Windows",
            Title = "Microsoft Store",
            Description = "Rimuove il Microsoft Store e il suo servizio di aggiornamento automatico delle app. winget continua a funzionare (fa parte di \"Programma di installazione app\", che resta).",
            Risk = Risk.Risky, Warning = "Le app che esistono solo sullo Store non si potranno più installare né aggiornare.",
            Profiles = [], // lo Store resta in tutti i profili: serve per app come Screenbox
            Actions =
            [
                new AppxAction("Microsoft.WindowsStore"),
                new AppxAction("Microsoft.StorePurchaseApp"),
                Dword(@"HKLM\SOFTWARE\Policies\Microsoft\WindowsStore", "AutoDownload", 2),
            ],
        },
        new Tweak
        {
            Id = "sys.xbox", Category = "debloat", Group = "Componenti di Windows",
            Title = "Xbox e Game Bar",
            Description = "Rimuove l'app Xbox, la Game Bar (Win+G) e i relativi servizi, e disattiva la registrazione in background dei giochi (Game DVR), che costa qualche FPS.",
            Risk = Risk.Caution, Warning = "Necessari se giochi con Game Pass o ai giochi Xbox per PC.",
            Profiles = B,
            Actions =
            [
                new AppxAction("Microsoft.GamingApp"),
                new AppxAction("Microsoft.XboxApp"),
                new AppxAction("Microsoft.XboxGamingOverlay"),
                new AppxAction("Microsoft.XboxGameOverlay"),
                new AppxAction("Microsoft.XboxSpeechToTextOverlay"),
                new AppxAction("Microsoft.Xbox.TCUI"),
                Dword(@"HKCU\System\GameConfigStore", "GameDVR_Enabled", 0, 1),
                Dword($@"{Pol}\GameDVR", "AllowGameDVR", 0),
                new ServiceAction("XblAuthManager", 4, 3),
                new ServiceAction("XblGameSave", 4, 3),
                new ServiceAction("XboxGipSvc", 4, 3),
                new ServiceAction("XboxNetApiSvc", 4, 3),
            ],
        },

        // ── App preinstallate ──
        App("bingnews", "Notizie", "Rimuove l'app Microsoft Notizie.", L, pkgs: "Microsoft.BingNews"),
        App("bingweather", "Meteo", "Rimuove l'app Meteo.", L, pkgs: "Microsoft.BingWeather"),
        App("bingsearch", "Bing Search", "Rimuove il componente Bing Search.", L, pkgs: "Microsoft.BingSearch"),
        App("clipchamp", "Clipchamp", "Rimuove l'editor video Clipchamp.", L, pkgs: "Clipchamp.Clipchamp"),
        App("solitaire", "Solitaire Collection", "Rimuove i solitari Microsoft (con pubblicità).", L, pkgs: "Microsoft.MicrosoftSolitaireCollection"),
        App("tips", "Suggerimenti", "Rimuove l'app Suggerimenti (Tips).", L, pkgs: "Microsoft.Getstarted"),
        App("gethelp", "Richiedi assistenza", "Rimuove l'app Richiedi assistenza.", L, pkgs: "Microsoft.GetHelp"),
        App("feedback", "Hub di Feedback", "Rimuove l'Hub di Feedback.", L, pkgs: "Microsoft.WindowsFeedbackHub"),
        App("maps", "Mappe", "Rimuove l'app Mappe.", L, pkgs: "Microsoft.WindowsMaps"),
        App("people", "Contatti", "Rimuove l'app Contatti.", L, pkgs: "Microsoft.People"),
        App("todo", "Microsoft To Do", "Rimuove Microsoft To Do.", L, pkgs: "Microsoft.Todos"),
        App("powerautomate", "Power Automate", "Rimuove Power Automate Desktop.", L, pkgs: "Microsoft.PowerAutomateDesktop"),
        App("family", "Family Safety", "Rimuove Microsoft Family.", L, pkgs: "MicrosoftCorporationII.MicrosoftFamily"),
        App("devhome", "Dev Home", "Rimuove Dev Home.", L, pkgs: "Microsoft.Windows.DevHome"),
        App("office_hub", "Microsoft 365 (Office)", "Rimuove l'app Microsoft 365 che pubblicizza l'abbonamento Office.", L, pkgs: "Microsoft.MicrosoftOfficeHub"),
        App("teams", "Microsoft Teams", "Rimuove Teams (versione personale e di lavoro preinstallata).", L, Risk.Caution, "Se usi Teams per lavoro o scuola, lascialo.", "MSTeams", "MicrosoftTeams"),
        App("outlook_new", "Outlook (nuovo) e Posta", "Rimuove il nuovo Outlook e la vecchia app Posta e Calendario.", B, Risk.Caution, null, "Microsoft.OutlookForWindows", "microsoft.windowscommunicationsapps"),
        App("phonelink", "Collegamento al telefono", "Rimuove Collegamento al telefono (Phone Link).", B, Risk.Caution, "Serve per usare il telefono Android/iPhone dal PC.", "Microsoft.YourPhone", "MicrosoftWindows.CrossDevice"),
        App("quickassist", "Assistenza rapida", "Rimuove Assistenza rapida (assistenza remota Microsoft).", B, pkgs: "MicrosoftCorporationII.QuickAssist"),
        App("soundrec", "Registratore di suoni", "Rimuove il Registratore di suoni.", A, pkgs: "Microsoft.WindowsSoundRecorder"),
        App("alarms", "Sveglie e orologio", "Rimuove l'app Orologio (sveglie, timer, sessioni di concentrazione).", A, pkgs: "Microsoft.WindowsAlarms"),
        App("stickynotes", "Sticky Notes", "Rimuove Sticky Notes.", A, pkgs: "Microsoft.MicrosoftStickyNotes"),
        App("camera", "Fotocamera", "Rimuove l'app Fotocamera (le videochiamate nei programmi continuano a funzionare).", A, Risk.Caution, null, "Microsoft.WindowsCamera"),
        App("mixedreality", "Realtà mista e 3D", "Rimuove Mixed Reality Portal, Visualizzatore 3D e Paint 3D se presenti.", L, pkgs: ["Microsoft.MixedReality.Portal", "Microsoft.Microsoft3DViewer", "Microsoft.MSPaint"]),
        App("cortana", "Cortana", "Rimuove Cortana (ormai dismessa).", L, pkgs: "Microsoft.549981C3F5F10"),
        App("journal", "Journal e Whiteboard", "Rimuove Microsoft Journal e Whiteboard.", L, pkgs: ["Microsoft.MicrosoftJournal", "Microsoft.Whiteboard"]),

        // ── Funzionalità facoltative ──
        new Tweak
        {
            Id = "cap.ie", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "Modalità Internet Explorer", Description = "Rimuove il vecchio motore di Internet Explorer (serve solo per siti aziendali molto datati).",
            Profiles = B, NeedsReboot = true, Actions = [new CapabilityAction("Browser.InternetExplorer")],
        },
        new Tweak
        {
            Id = "cap.wmp", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "Windows Media Player legacy", Description = "Rimuove il vecchio Windows Media Player. Il nuovo Lettore multimediale resta.",
            Profiles = B, Actions = [new CapabilityAction("Media.WindowsMediaPlayer")],
        },
        new Tweak
        {
            Id = "cap.wordpad", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "WordPad", Description = "Rimuove WordPad (dismesso da Microsoft).",
            Profiles = L, Actions = [new CapabilityAction("Microsoft.Windows.WordPad")],
        },
        new Tweak
        {
            Id = "cap.steps", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "Registrazione azioni utente", Description = "Rimuove Steps Recorder (dismesso).",
            Profiles = L, Actions = [new CapabilityAction("App.StepsRecorder")],
        },
        new Tweak
        {
            Id = "cap.math", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "Riconoscimento formule matematiche", Description = "Rimuove il pannello di input per formule scritte a mano.",
            Profiles = B, Actions = [new CapabilityAction("MathRecognizer")],
        },
        new Tweak
        {
            Id = "cap.fax", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "Fax e scanner di Windows", Description = "Rimuove l'app Fax e scanner. Gli scanner continuano a funzionare con i loro programmi.",
            Profiles = B, Actions = [new CapabilityAction("Print.Fax.Scan")],
        },
        new Tweak
        {
            Id = "cap.ise", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "PowerShell ISE", Description = "Rimuove il vecchio editor di script PowerShell ISE. PowerShell resta.",
            Profiles = A, Actions = [new CapabilityAction("Microsoft.Windows.PowerShell.ISE")],
        },
        new Tweak
        {
            Id = "cap.hello_face", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "Windows Hello riconoscimento facciale", Description = "Rimuove i componenti per lo sblocco con il viso.",
            Risk = Risk.Caution, Warning = "Lascialo se sblocchi il PC con la webcam IR.",
            Profiles = A, Actions = [new CapabilityAction("Hello.Face")],
        },
        new Tweak
        {
            Id = "feat.ps2", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "PowerShell 2.0", Description = "Disattiva il motore PowerShell 2.0, obsoleto e sfruttato dai malware per aggirare i controlli.",
            Profiles = L, Actions = [new FeatureAction("MicrosoftWindowsPowerShellV2Root"), new FeatureAction("MicrosoftWindowsPowerShellV2")],
        },
        new Tweak
        {
            Id = "feat.smb1", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "SMB 1.0", Description = "Disattiva il vecchio protocollo di condivisione SMB1, insicuro (lo usava WannaCry).",
            Profiles = L, NeedsReboot = true, Actions = [new FeatureAction("SMB1Protocol")],
        },
        new Tweak
        {
            Id = "feat.workfolders", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "Cartelle di lavoro", Description = "Disattiva il client Work Folders per server aziendali.",
            Profiles = B, Actions = [new FeatureAction("WorkFolders-Client")],
        },
        new Tweak
        {
            Id = "feat.xps", Category = "debloat", Group = "Funzionalità facoltative",
            Title = "Servizi XPS", Description = "Disattiva la stampante virtuale XPS (formato documento in disuso).",
            Profiles = A, Actions = [new FeatureAction("Printing-XPSServices-Features")],
        },

        // ── Sistema ──
        new Tweak
        {
            Id = "sys.bitlocker_auto", Category = "debloat", Group = "Sistema",
            Title = "Niente crittografia automatica del disco",
            Description = "Impedisce a Windows di cifrare il disco da solo con BitLocker al primo avvio (succede su molti portatili recenti). La cifratura costa un po' di prestazioni e, se perdi la chiave di ripristino, perdi i dati. Puoi sempre attivarla a mano.",
            Profiles = B,
            Actions = [Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\BitLocker", "PreventDeviceEncryption", 1)],
        },
        new Tweak
        {
            Id = "sys.no_reinstall", Category = "debloat", Group = "Sistema",
            Title = "Niente reinstallazione automatica delle app",
            Description = "Blocca i meccanismi con cui Windows, dopo l'installazione o un aggiornamento, riscarica da solo Outlook, Dev Home, Teams e le app sponsorizzate anche se le hai rimosse.",
            Profiles = L,
            Actions =
            [
                Dword(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Communications", "ConfigureChatAutoInstall", 0, 1),
                Dword($@"{Pol}\Windows Chat", "ChatIcon", 3),
                Dword($@"{Pol}\CloudContent", "DisableWindowsConsumerFeatures", 1),
                new ScriptAction("uscheduler", "rimuove le installazioni programmate di Outlook e Dev Home",
                    check: @"$k=@('HKLM:\SOFTWARE\Microsoft\WindowsUpdate\Orchestrator\UScheduler_Oobe\OutlookUpdate','HKLM:\SOFTWARE\Microsoft\WindowsUpdate\Orchestrator\UScheduler_Oobe\DevHomeUpdate','HKLM:\SOFTWARE\Microsoft\WindowsUpdate\Orchestrator\UScheduler\OutlookUpdate','HKLM:\SOFTWARE\Microsoft\WindowsUpdate\Orchestrator\UScheduler\DevHomeUpdate'); if (@($k | ? { Test-Path $_ }).Count -eq 0) { '1' } else { '0' }",
                    apply: @"foreach($n in 'OutlookUpdate','DevHomeUpdate'){ foreach($p in 'UScheduler_Oobe','UScheduler'){ Remove-Item ""HKLM:\SOFTWARE\Microsoft\WindowsUpdate\Orchestrator\$p\$n"" -Recurse -Force -EA SilentlyContinue } }; 'ok'"),
            ],
        },
        new Tweak
        {
            Id = "sys.reserved_storage", Category = "debloat", Group = "Sistema",
            Title = "Spazio riservato per gli aggiornamenti",
            Description = "Windows tiene da parte circa 7 GB del disco per installare gli aggiornamenti. Disattivandolo quello spazio torna libero (dopo un riavvio); con Windows Update spento non serve.",
            Profiles = B, NeedsReboot = true,
            Actions =
            [
                // Il registro funziona sempre; il comando DISM è un tentativo in più,
                // che Windows rifiuta mentre ci sono operazioni di manutenzione in corso.
                Dword(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\ReserveManager", "ShippedWithReserves", 0, 1),
                new ScriptAction("reserved_storage", "chiede a Windows di liberare subito lo spazio riservato",
                    check: @"if ((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\ReserveManager' -EA SilentlyContinue).ShippedWithReserves -eq 0) { '1' } else { '0' }",
                    apply: @"try { Set-WindowsReservedStorageState -State Disabled -EA Stop | Out-Null } catch { }; 'ok'",
                    revert: @"try { Set-WindowsReservedStorageState -State Enabled -EA Stop | Out-Null } catch { }; 'ok'"),
            ],
        },
        new Tweak
        {
            Id = "sys.background_apps", Category = "debloat", Group = "Sistema",
            Title = "App moderne in background",
            Description = "Le app dello Store (Meteo, Foto, Calcolatrice…) non restano a girare di nascosto quando sono chiuse. I programmi classici non sono toccati.",
            Risk = Risk.Caution, Warning = "Le app moderne che devono avvisarti da chiuse (es. WhatsApp dallo Store, Collegamento al telefono) smettono di mandare notifiche finché non le apri.",
            Profiles = A,
            Actions = [Dword($@"{Pol}\AppPrivacy", "LetAppsRunInBackground", 2)],
        },
        new Tweak
        {
            Id = "sys.spotlight", Category = "debloat", Group = "Sistema",
            Title = "Contenuti in evidenza (Spotlight)",
            Description = "Niente immagini, \"curiosità\" e suggerimenti scaricati da Bing nella schermata di blocco e sul desktop: resta lo sfondo che scegli tu, senza download in background.",
            Profiles = B,
            Actions =
            [
                Dword(@"HKCU\Software\Policies\Microsoft\Windows\CloudContent", "DisableWindowsSpotlightFeatures", 1),
                Dword(@"HKCU\Software\Policies\Microsoft\Windows\CloudContent", "DisableSpotlightCollectionOnDesktop", 1),
                Dword(Cdm, "RotatingLockScreenEnabled", 0, 1),
            ],
        },
        new Tweak
        {
            Id = "sys.hibernation", Category = "debloat", Group = "Sistema",
            Title = "Ibernazione e avvio rapido",
            Description = "Disattiva l'ibernazione e cancella il file hiberfil.sys (alcuni GB). Si perde l'\"avvio rapido\", che su un SSD fa risparmiare solo pochi secondi; in cambio ogni spegnimento è completo e libero da problemi.",
            Profiles = B,
            Actions =
            [
                new ScriptAction("hibernation", "disattiva l'ibernazione",
                    check: @"$v=(Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Power' -EA SilentlyContinue).HibernateEnabled; if ($v -eq 0) { '1' } else { '0' }",
                    apply: @"powercfg.exe /hibernate off; if ($LASTEXITCODE -ne 0) { throw 'powercfg non riuscito' }; 'ok'",
                    revert: @"powercfg.exe /hibernate on; 'ok'"),
            ],
        },
        new Tweak
        {
            Id = "sys.storage_sense", Category = "debloat", Group = "Sistema",
            Title = "Sensore memoria",
            Description = "Disattiva il Sensore memoria, che cancella in automatico file temporanei, Cestino e Download in base a regole sue. La pulizia la fai tu con Snello quando vuoi.",
            Profiles = B,
            Actions =
            [
                Dword($@"{Pol}\StorageSense", "AllowStorageSenseGlobal", 0),
                Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", "01", 0),
            ],
        },

        // ── Attività pianificate ──
        Tasks("telemetry", "Telemetria ed esperimenti di Microsoft",
            "Attività che raccolgono dati sull'uso delle funzioni, sull'hardware e sulle app installate per inviarli a Microsoft, e che scaricano le impostazioni degli \"esperimenti\" sulle nuove funzioni.",
            @"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataReporting", @"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataFlushing",
            @"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataReceiver", @"\Microsoft\Windows\Flighting\FeatureConfig\GovernedFeatureUsageProcessing",
            @"\Microsoft\Windows\Flighting\OneSettings\RefreshCache", @"\Microsoft\Windows\Device Information\Device", @"\Microsoft\Windows\Device Information\Device User",
            @"\Microsoft\Windows\Application Experience\MareBackup", @"\Microsoft\Windows\Application Experience\PcaPatchDbTask",
            @"\Microsoft\Windows\Sustainability\SustainabilityTelemetry", @"\Microsoft\Windows\Sustainability\PowerGridForecastTask"),
        Tasks("nags", "Promemoria e notifiche promozionali",
            "Attività che mostrano \"Completa la configurazione del PC\", inviti ad aggiungere un account Microsoft, notifiche di Mappe e richieste di feedback sulle prestazioni.",
            @"\Microsoft\Windows\CloudExperienceHost\CreateObjectTask", @"\Microsoft\Windows\AccountHealth\RecoverabilityToastTask",
            @"\Microsoft\Windows\Maps\MapsToastTask", @"\Microsoft\Windows\PerformanceTrace\ShowFeedbackToast", @"\Microsoft\Windows\PerformanceTrace\WhesvcToast"),
        Tasks("unused", "Attività di funzioni già spente",
            "Attività che servono a funzioni rimosse o disattivate (OneDrive, Cronologia file, Cartelle di lavoro, Family Safety, salvataggi Xbox, indicizzazione, Sensore memoria, SysMain, backup delle app sul cloud, protezione dati aziendale): senza queste funzioni girano a vuoto.",
            @"\Microsoft\OneDrive\OneDrive Per-Machine First Setup Task", @"\Microsoft\Windows\FileHistory\File History (maintenance mode)",
            @"\Microsoft\Windows\Work Folders\Work Folders Logon Synchronization", @"\Microsoft\Windows\Work Folders\Work Folders Maintenance Work",
            @"\Microsoft\Windows\Shell\FamilySafetyMonitor", @"\Microsoft\Windows\Shell\FamilySafetyRefreshTask", @"\Microsoft\XblGameSave\XblGameSaveTask",
            @"\Microsoft\Windows\Shell\IndexerAutomaticMaintenance", @"\Microsoft\Windows\DiskFootprint\StorageSense",
            @"\Microsoft\Windows\Sysmain\ResPriStaticDbSync", @"\Microsoft\Windows\Sysmain\WsSwapAssessmentTask",
            @"\Microsoft\Windows\CloudRestore\Backup", @"\Microsoft\Windows\CloudRestore\Restore",
            @"\Microsoft\Windows\AppListBackup\Backup", @"\Microsoft\Windows\AppListBackup\BackupNonMaintenance",
            @"\Microsoft\Windows\EDP\EDP App Launch Task", @"\Microsoft\Windows\EDP\EDP Auth Task",
            @"\Microsoft\Windows\EDP\EDP Inaccessible Credentials Task", @"\Microsoft\Windows\EDP\StorageCardEncryption Task"),
        Tasks("diagnostics", "Diagnostica automatica",
            "Valutazione delle prestazioni (WinSAT), analisi del consumo energetico, diagnosi pianificata, analisi dell'occupazione del disco e scanner della risoluzione problemi consigliata: girano quando il PC è inattivo usando CPU e disco.",
            @"\Microsoft\Windows\Maintenance\WinSAT", @"\Microsoft\Windows\Power Efficiency Diagnostics\AnalyzeSystem",
            @"\Microsoft\Windows\Diagnosis\Scheduled", @"\Microsoft\Windows\DiskFootprint\Diagnostics", @"\Microsoft\Windows\Diagnosis\RecommendedTroubleshootingScanner"),

        // ── Memoria e CPU ──
        new Tweak
        {
            Id = "mem.svchost_group", Category = "debloat", Group = "Memoria e CPU",
            Title = "Servizi raggruppati (meno processi)",
            Description = "Con più di 3,5 GB di RAM Windows avvia ogni servizio in un processo svchost separato (anche più di 80). Qui li raggruppa come su un PC con poca RAM, qualunque sia la memoria installata: 30-50 processi in meno e qualche centinaio di MB risparmiati. Richiede un riavvio.",
            Profiles = B, NeedsReboot = true,
            Actions = [Dword(@"HKLM\SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB", -1, 0x380000)],
        },
        new Tweak
        {
            Id = "mem.no_prelaunch", Category = "debloat", Group = "Memoria e CPU",
            Title = "Niente precaricamento delle app",
            Description = "Windows avvia in anticipo e tiene \"a riposo\" in memoria le app che pensa userai, e precarica i file dei programmi. Disattivandolo restano in memoria solo le app che apri tu; la prima apertura di un'app può essere un attimo più lenta.",
            Profiles = B,
            Actions =
            [
                new ScriptAction("mm_prelaunch", "disattiva prelaunch e prefetch delle app",
                    check: @"$m = Get-MMAgent; if (-not $m.ApplicationPreLaunch -and -not $m.ApplicationLaunchPrefetching) { '1' } else { '0' }",
                    apply: @"Disable-MMAgent -ApplicationPreLaunch; Disable-MMAgent -ApplicationLaunchPrefetching; 'ok'",
                    revert: @"Enable-MMAgent -ApplicationPreLaunch; Enable-MMAgent -ApplicationLaunchPrefetching; 'ok'"),
            ],
        },
        new Tweak
        {
            Id = "mem.page_combining", Category = "debloat", Group = "Memoria e CPU",
            Title = "Unione delle pagine di memoria uguali",
            Description = "Windows cerca pagine di RAM identiche usate da processi diversi e ne tiene una copia sola: meno RAM occupata in cambio di un po' di CPU ogni tanto. Funziona tramite il servizio SysMain, che resta attivo ma con il precaricamento spento.",
            Profiles = B,
            Actions =
            [
                new ServiceAction("SysMain", 2, 2),
                new ScriptAction("mm_pagecombining", "attiva l'unione delle pagine e la compressione della memoria",
                    check: @"$m = Get-MMAgent; if ($m.PageCombining -and $m.MemoryCompression) { '1' } else { '0' }",
                    apply: @"Start-Service SysMain -ErrorAction SilentlyContinue; Enable-MMAgent -PageCombining; Enable-MMAgent -MemoryCompression; 'ok'",
                    revert: @"Disable-MMAgent -PageCombining; 'ok'"),
            ],
        },
        new Tweak
        {
            Id = "mem.etw_telemetry", Category = "debloat", Group = "Memoria e CPU",
            Title = "Sessioni di tracciamento diagnostico",
            Description = "Registri di eventi che partono con Windows e scrivono continuamente dati di diagnostica e telemetria (DiagTrack, SQM, configurazione iniziale, ReadyBoot): CPU e disco in meno, nessun effetto sull'uso.",
            Profiles = B, NeedsReboot = true,
            Actions =
            [
                Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\WMI\Autologger\AutoLogger-Diagtrack-Listener", "Start", 0, 1),
                Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\WMI\Autologger\SQMLogger", "Start", 0, 1),
                Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\WMI\Autologger\CloudExperienceHostOobe", "Start", 0, 1),
                Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\WMI\Autologger\ReadyBoot", "Start", 0, 1),
            ],
        },
        new Tweak
        {
            Id = "mem.ntfs_lastaccess", Category = "debloat", Group = "Memoria e CPU",
            Title = "Niente \"ultimo accesso\" sui file",
            Description = "Windows smette di scrivere sul disco la data di ultimo accesso ogni volta che un file viene letto: meno scritture e meno lavoro per CPU e disco.",
            Profiles = B,
            Actions = [Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate", unchecked((int)0x80000001), unchecked((int)0x80000002))],
        },
        new Tweak
        {
            Id = "mem.ntfs_8dot3", Category = "debloat", Group = "Memoria e CPU",
            Title = "Niente nomi brevi 8.3 per i file nuovi",
            Description = "Windows non crea più il secondo nome in stile MS-DOS (es. PROGRA~1) per ogni file nuovo: creare file è più rapido, soprattutto in cartelle con migliaia di file.",
            Risk = Risk.Caution, Warning = "Qualche programma molto vecchio (anni '90) potrebbe non trovare i file.",
            Profiles = A,
            Actions = [Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisable8dot3NameCreation", 1, 2)],
        },

        // ── Spazio su disco ──
        new Tweak
        {
            Id = "sys.small_dump", Category = "debloat", Group = "Spazio su disco",
            Title = "Dump di memoria piccolo",
            Description = "Dopo una schermata blu Windows salva solo un piccolo file di diagnosi (pochi MB) invece di copiare tutta la RAM in MEMORY.DMP (anche diversi GB). Il file piccolo basta per capire quale driver ha causato il problema.",
            Profiles = B,
            Actions = [Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\CrashControl", "CrashDumpEnabled", 3, 7)],
        },
        new Tweak
        {
            Id = "sys.restore_limit", Category = "debloat", Group = "Spazio su disco",
            Title = "Punti di ripristino al massimo 3 GB",
            Description = "Limita lo spazio dei punti di ripristino a 3 GB: restano gli ultimi, i più vecchi vengono cancellati da soli.",
            Profiles = B,
            Actions =
            [
                new ScriptAction("restore_limit", "limita i punti di ripristino a 3 GB",
                    check: @"$l = vssadmin list shadowstorage /for=$env:SystemDrive 2>$null | ? { $_ -match 'massimo|Maximum' } | Select -First 1; if (-not $l) { '0' } elseif ($l -match ':\s*3((,|\.)00)?\s*GB') { '1' } else { '0' }",
                    apply: @"$l = vssadmin list shadowstorage /for=$env:SystemDrive 2>$null | ? { $_ -match 'massimo|Maximum' }
if (-not $l) { Enable-ComputerRestore -Drive ""$env:SystemDrive\"" }
vssadmin resize shadowstorage /for=$env:SystemDrive /on=$env:SystemDrive /maxsize=3GB | Out-Null; 'ok'",
                    revert: @"vssadmin resize shadowstorage /for=$env:SystemDrive /on=$env:SystemDrive /maxsize=10% | Out-Null; 'ok'"),
            ],
        },
        new Tweak
        {
            Id = "sys.pagefile_2gb", Category = "debloat", Group = "Spazio su disco",
            Title = "File di paging fisso a 2 GB",
            Description = "Windows di solito fa il file di paging grande quanto vuole (anche 16 GB). Qui è fisso a 2 GB. La dimensione si cambia quando vuoi in Snello > Impostazioni > Memoria virtuale. Richiede un riavvio.",
            Risk = Risk.Caution, Warning = "Con pochissima RAM e programmi molto pesanti potresti avere errori di \"memoria insufficiente\": in quel caso aumentalo.",
            Profiles = A, NeedsReboot = true,
            Actions = [new RegAction(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles", new[] { @"C:\pagefile.sys 2048 2048" }, new[] { @"?:\pagefile.sys" }, Microsoft.Win32.RegistryValueKind.MultiString)],
        },
        new Tweak
        {
            Id = "cap.speech", Category = "debloat", Group = "Spazio su disco",
            Title = "Riconoscimento vocale e voci della sintesi",
            Description = "Toglie i pacchetti per dettatura e comandi vocali e le voci della sintesi vocale (quelle dell'Assistente vocale).",
            Profiles = B,
            Actions = [new CapabilityAction("Language.Speech"), new CapabilityAction("Language.TextToSpeech")],
        },
        new Tweak
        {
            Id = "cap.handwriting", Category = "debloat", Group = "Spazio su disco",
            Title = "Riconoscimento della scrittura a mano",
            Description = "Toglie il pacchetto che trasforma in testo quello che scrivi con la penna.",
            Profiles = B,
            Actions = [new CapabilityAction("Language.Handwriting")],
        },
        new Tweak
        {
            Id = "cap.ocr", Category = "debloat", Group = "Spazio su disco",
            Title = "Riconoscimento del testo nelle immagini (OCR)",
            Description = "Toglie il pacchetto OCR, usato per copiare il testo da screenshot e foto (\"Azioni testo\" dello Strumento di cattura).",
            Profiles = B,
            Actions = [new CapabilityAction("Language.OCR")],
        },
        new Tweak
        {
            Id = "sys.only_italian", Category = "debloat", Group = "Spazio su disco",
            Title = "Solo lingua italiana",
            Description = "Toglie i pacchetti di lingua diversi dall'italiano (tastiere, correttori, font e funzioni di altre lingue). Per aggiungere una lingua: Impostazioni > Ora e lingua > Lingua.",
            Profiles = A,
            Actions =
            [
                new ScriptAction("only_italian", "toglie le lingue diverse dall'italiano",
                    check: @"$x=@(Get-WindowsCapability -Online | ? { $_.State -eq 'Installed' -and $_.Name -like 'Language.*' -and $_.Name -notlike '*~it-IT~*' }); if ($x.Count -eq 0) { '1' } else { '0' }",
                    apply: @"Get-WindowsCapability -Online | ? { $_.State -eq 'Installed' -and $_.Name -like 'Language.*' -and $_.Name -notlike '*~it-IT~*' } | Remove-WindowsCapability -Online | Out-Null; 'ok'"),
            ],
        },

        // ── Facoltative: utili, fuori da tutti i profili, decide l'utente ──
        new Tweak
        {
            Id = "opt.datausage", Category = "debloat", Group = "Facoltative (a tua scelta)",
            Title = "Contatore del consumo dati",
            Description = "Conta il traffico di rete per app, fa rispettare i limiti dati e avvisa Windows quando sei su una connessione a consumo (hotspot del telefono, SIM). Consuma pochissimo: spegnilo solo se usi sempre Wi-Fi o cavo senza limiti.",
            Risk = Risk.Caution, Warning = "Con l'hotspot del telefono Windows non saprà più di essere su una connessione a consumo.",
            Actions = [new ServiceAction("DusmSvc", 4, 2), new TaskAction(@"\Microsoft\Windows\DUSM\dusmtask")],
        },
        new Tweak
        {
            Id = "opt.defrag", Category = "debloat", Group = "Facoltative (a tua scelta)",
            Title = "Ottimizzazione automatica delle unità",
            Description = "Una volta a settimana esegue il TRIM sugli SSD (li mantiene veloci nel tempo) e deframmenta gli hard disk. Gira solo a PC inattivo.",
            Risk = Risk.Risky, Warning = "Senza TRIM gli SSD rallentano col tempo: dovrai ottimizzarli a mano da \"Deframmenta e ottimizza unità\".",
            Actions = [new TaskAction(@"\Microsoft\Windows\Defrag\ScheduledDefrag")],
        },
        new Tweak
        {
            Id = "opt.diskcheck", Category = "debloat", Group = "Facoltative (a tua scelta)",
            Title = "Controllo automatico del disco",
            Description = "Controlla in background il file system e l'integrità dei dati e ripara i piccoli errori prima che diventino problemi.",
            Risk = Risk.Caution, Warning = "Gli errori del disco verranno scoperti solo quando causano un problema.",
            Actions =
            [
                new TaskAction(@"\Microsoft\Windows\Chkdsk\ProactiveScan"), new TaskAction(@"\Microsoft\Windows\Chkdsk\SyspartRepair"),
                new TaskAction(@"\Microsoft\Windows\Data Integrity Scan\Data Integrity Scan"),
                new TaskAction(@"\Microsoft\Windows\Data Integrity Scan\Data Integrity Scan for Crash Recovery"),
                new TaskAction(@"\Microsoft\Windows\Data Integrity Scan\Data Integrity Check And Scan"),
            ],
        },
        new Tweak
        {
            Id = "opt.regbackup", Category = "debloat", Group = "Facoltative (a tua scelta)",
            Title = "Backup automatico del registro",
            Description = "Salva periodicamente una copia del registro di sistema, usata per riparare Windows se il registro si danneggia.",
            Risk = Risk.Caution, Warning = "Se il registro si danneggia non ci sarà una copia recente da cui ripartire.",
            Actions = [new TaskAction(@"\Microsoft\Windows\Registry\RegIdleBackup")],
        },
        new Tweak
        {
            Id = "opt.restorepoints", Category = "debloat", Group = "Facoltative (a tua scelta)",
            Title = "Punti di ripristino automatici",
            Description = "Crea punti di ripristino del sistema a intervalli regolari (quelli manuali e quelli di Snello continuano a funzionare).",
            Risk = Risk.Caution, Warning = "Avrai solo i punti di ripristino creati a mano o da Snello.",
            Actions = [new TaskAction(@"\Microsoft\Windows\SystemRestore\SR")],
        },
        new Tweak
        {
            Id = "opt.timesync", Category = "debloat", Group = "Facoltative (a tua scelta)",
            Title = "Sincronizzazione automatica dell'ora",
            Description = "Tiene l'orologio e il fuso orario allineati via Internet.",
            Risk = Risk.Risky, Warning = "Un orologio sbagliato di pochi minuti fa fallire siti HTTPS, accessi e attivazione di Windows.",
            Actions =
            [
                new TaskAction(@"\Microsoft\Windows\Time Synchronization\SynchronizeTime"),
                new TaskAction(@"\Microsoft\Windows\Time Synchronization\ForceSynchronizeTime"),
                new TaskAction(@"\Microsoft\Windows\Time Zone\SynchronizeTimeZone"),
            ],
        },

        // ── Interfaccia (senza toccare animazioni ed effetti) ──
        new Tweak
        {
            Id = "ui.taskbar_widgets", Category = "debloat", Group = "Interfaccia",
            Title = "Pulsante Widget sulla barra", Description = "Nasconde il pulsante Widget (meteo) dalla barra delle applicazioni.",
            Profiles = L, Actions = [Dword(Adv, "TaskbarDa", 0, 1)],
        },
        new Tweak
        {
            Id = "ui.taskbar_taskview", Category = "debloat", Group = "Interfaccia",
            Title = "Pulsante Visualizzazione attività", Description = "Nasconde il pulsante Visualizzazione attività. Win+Tab continua a funzionare.",
            Profiles = B, Actions = [Dword(Adv, "ShowTaskViewButton", 0, 1)],
        },
        new Tweak
        {
            Id = "ui.search_icon", Category = "debloat", Group = "Interfaccia",
            Title = "Ricerca come sola icona", Description = "Sostituisce la grande casella di ricerca della barra con una piccola icona.",
            Profiles = B, Actions = [Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 1, 2)],
        },
        new Tweak
        {
            Id = "ui.file_ext", Category = "debloat", Group = "Interfaccia",
            Title = "Mostra le estensioni dei file", Description = "Esplora file mostra .exe, .pdf, .jpg… Utile per riconoscere i file finti (es. fattura.pdf.exe).",
            Profiles = L, Actions = [Dword(Adv, "HideFileExt", 0, 1)],
        },
        new Tweak
        {
            Id = "ui.classic_menu", Category = "debloat", Group = "Interfaccia",
            Title = "Menu contestuale classico", Description = "Il tasto destro apre subito il menu completo, senza dover cliccare \"Mostra altre opzioni\".",
            Profiles = A,
            Actions =
            [
                new ScriptAction("classic_menu", "menu contestuale classico",
                    check: @"if (Test-Path 'HKCU:\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32') { '1' } else { '0' }",
                    apply: @"reg.exe add 'HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32' /f /ve | Out-Null; 'ok'",
                    revert: @"Remove-Item 'HKCU:\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}' -Recurse -Force -EA SilentlyContinue; 'ok'"),
            ],
        },
        new Tweak
        {
            Id = "ui.this_pc", Category = "debloat", Group = "Interfaccia",
            Title = "Esplora file apre \"Questo PC\"", Description = "Esplora file si apre su Questo PC invece che su Home (che carica file recenti e consigliati dal cloud).",
            Profiles = B, Actions = [Dword(Adv, "LaunchTo", 1, 2)],
        },
        new Tweak
        {
            Id = "ui.end_task", Category = "debloat", Group = "Interfaccia",
            Title = "\"Termina attività\" sulla barra", Description = "Aggiunge \"Termina attività\" al tasto destro sulle app nella barra delle applicazioni, per chiudere al volo un programma bloccato.",
            Profiles = L, Actions = [Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings", "TaskbarEndTask", 1)],
        },
    ];
}
