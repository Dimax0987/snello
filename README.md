<p align="center"><img src="docs/logo.png" width="96" alt="Snello"></p>

<h1 align="center">Snello</h1>

<p align="center">
<b>Pannello di controllo "God Mode" per alleggerire e gestire Windows 11</b><br>
<i>A "God Mode" control panel to debloat, tune and manage Windows 11</i><br><br>
🇮🇹 <a href="#italiano">Italiano</a> · 🇬🇧 <a href="#english">English</a>
</p>

<p align="center"><img src="docs/screenshots/it/01-overview.png" width="800" alt="Snello"></p>

---

## Italiano

Snello è un programma portatile per Windows 11 con grafica nativa in stile Windows 11 (Mica, Fluent, tema chiaro/scuro) che riunisce in un'unica finestra quello che di solito richiede DefenderUI, Windows Update Blocker, BleachBit, un disinstallatore e una manciata di script di debloat.

**Principi**
- **Legge lo stato reale di Windows**: tutto quello che hai già fatto a mano o con altri programmi viene riconosciuto e l'interruttore risulta già acceso.
- **Disattiva, non cancella**: ogni modifica salva il valore originale e si può annullare (singolarmente o tutte insieme). Punto di ripristino automatico prima delle modifiche.
- **Spiega tutto**: ogni voce ha una descrizione in parole semplici e un livello di rischio (Sicuro / Attenzione / Rischioso).
- **Niente processi in background**: Snello lavora solo quando lo apri; le funzioni automatiche sono attività di Windows che durano meno di un secondo.
- **Italiano e inglese**, automatico in base alla lingua di Windows.

### Cosa sa fare

| Sezione | Funzioni |
|---|---|
| **Panoramica** | Stato del PC (Windows, CPU, RAM, disco) e di ogni sezione; segnala le modifiche già presenti fatte fuori da Snello. |
| **Defender** | Profili di protezione (Predefinito, Alto, Aggressivo, Massimo) come DefenderUI; 19 regole ASR una per una; protezione cloud, PUA, protezione di rete, anti-ransomware; **consumo minimo** (CPU delle scansioni al 10%, bassa priorità, solo a PC inattivo); esclusioni con suggerimenti; scansioni, aggiornamento definizioni, cronologia minacce. Gestisce anche i criteri di gruppo lasciati da altri programmi. |
| **Windows Update** | Interruttore acceso/spento (anche il servizio che lo riaccende da solo); le definizioni di Defender continuano ad aggiornarsi; "Aggiorna adesso" che poi lo rispegne; opzioni (niente driver, niente riavvii automatici, niente P2P, resta sulla versione attuale…). |
| **Pulizia** | 60+ voci in stile BleachBit: temporanei, cache di Windows, browser (Chrome, Edge, Brave, Helium, Vivaldi, Opera, Firefox) e programmi (Discord, VS Code, npm, Steam…), Cestino, log, dump; pulizia profonda (WinSxS, Windows.old, Pulizia disco). Non segue mai i collegamenti e salta i file in uso. |
| **Memoria** | RAM in tempo reale (in uso, compressa, modificata, in cache, libera); svuotamento della cache delicato (solo bassa priorità) o completo; **svuotamento automatico** ogni X minuti quando la cache supera X GB o la RAM libera scende sotto X%, anche solo a PC inattivo. |
| **Debloat** | Profili Leggero / Bilanciato / Aggressivo o interruttori singoli: Copilot, Recall, Widget, OneDrive, Edge, Xbox, app preinstallate, funzionalità facoltative, reinstallazioni automatiche, BitLocker automatico, spazio riservato, ibernazione, file di paging, attività pianificate di telemetria, RAM e CPU (servizi raggruppati, niente precaricamento, unione pagine…). Le animazioni non vengono mai toccate. |
| **Servizi** | 40+ servizi inutili da disattivare, divisi tra "inutili per tutti" e "dipende da cosa usi"; i servizi essenziali non sono nemmeno elencati. |
| **Privacy** | Telemetria, ID pubblicitario, suggerimenti e app sponsorizzate, ricerca Bing, cronologia attività, localizzazione, raccolta di scrittura e voce. |
| **Avvio** | Programmi, attività e servizi all'avvio, con lo stesso stato di Gestione attività; disattiva, elimina e ripristina. |
| **Disinstalla** | Disinstallazione multipla (anche silenziosa) di programmi e app dello Store, con ricerca e rimozione dei residui (cartelle nel Cestino, registro salvato prima). |
| **Reinstalla app** | Rimette dalle fonti ufficiali (Microsoft Store, winget) le app tolte dal debloat: Store, Xbox, Game Bar, Edge, OneDrive, Copilot, Teams, Outlook, Widget, Fotocamera e altre; prima riattiva criteri e servizi che le bloccavano. |
| **Registro** | Pulizia solo delle voci orfane sicure, con backup e ripristino. |
| **Impostazioni** | Punto di ripristino, "annulla tutto", memoria virtuale (dimensione del file di paging), esporta/importa la configurazione, tema, lingua. |

Al primo avvio come amministratore Snello crea un collegamento che lo apre **senza richiesta UAC** e un'esclusione ASR per la propria cartella. Non scavalca mai la Protezione dalle manomissioni di Defender.

### Download e uso
Scarica `Snello.zip` dalla pagina [Releases](../../releases), estrai la cartella e avvia `Snello.exe` (Windows 11 x64, nessuna installazione, .NET incluso). `Snello.Cli.exe` offre le stesse funzioni da riga di comando.

### Compilare
Serve il [.NET 10 SDK](https://dotnet.microsoft.com/). `dotnet publish src/Snello -c Release` crea un unico `Snello.exe` che chiede i privilegi di amministratore.

---

## English

Snello is a portable Windows 11 app with a native Windows 11 look (Mica, Fluent, light/dark) that brings together, in one window, what usually takes DefenderUI, Windows Update Blocker, BleachBit, an uninstaller and a handful of debloat scripts.

**Principles**
- **Reads the real state of Windows**: anything you already changed by hand or with other tools is detected and shown as active.
- **Disables, doesn't delete**: every change stores the original value and can be undone, one by one or all at once. Automatic restore point before changes.
- **Explains everything**: every item has a plain-language description and a risk level (Safe / Caution / Risky).
- **No background processes**: Snello only works while it's open; automatic features are Windows tasks that run for less than a second.
- **English and Italian**, picked automatically from the Windows language.

### Features

| Section | What it does |
|---|---|
| **Overview** | PC status (Windows, CPU, RAM, disk) and the state of every section; flags changes made outside Snello. |
| **Defender** | DefenderUI-style protection profiles (Default, High, Aggressive, Max); 19 ASR rules individually; cloud protection, PUA, network protection, ransomware protection; **minimal resource usage** (10% scan CPU, low priority, idle only); exclusions with suggestions; scans, signature updates, threat history. Also handles group policies left by other tools. |
| **Windows Update** | On/off switch (including the service that re-enables it); Defender signatures keep updating; "Update now" that turns it back off afterwards; options (no drivers, no auto-reboot, no P2P, stay on the current release…). |
| **Cleanup** | 60+ BleachBit-style items: temp files, Windows caches, browsers (Chrome, Edge, Brave, Helium, Vivaldi, Opera, Firefox) and apps (Discord, VS Code, npm, Steam…), Recycle Bin, logs, dumps; deep cleanup (WinSxS, Windows.old, Disk Cleanup). Never follows links, skips files in use. |
| **Memory** | Live RAM view (in use, compressed, modified, cached, free); gentle (low-priority only) or full standby-cache purge; **automatic purge** every X minutes when the cache exceeds X GB or free RAM drops below X%, optionally only when idle. |
| **Debloat** | Light / Balanced / Aggressive profiles or individual toggles: Copilot, Recall, Widgets, OneDrive, Edge, Xbox, preinstalled apps, optional features, automatic reinstalls, automatic BitLocker, reserved storage, hibernation, page file, telemetry scheduled tasks, RAM & CPU (grouped services, no prelaunch, page combining…). Animations are never touched. |
| **Services** | 40+ unneeded services to disable, split into "useless for everyone" and "depends on what you use"; essential services aren't even listed. |
| **Privacy** | Telemetry, advertising ID, suggestions and sponsored apps, Bing search, activity history, location, inking and speech collection. |
| **Startup** | Startup programs, tasks and services with the same state as Task Manager; disable, delete and restore. |
| **Uninstall** | Bulk (optionally silent) uninstall of programs and Store apps, with leftover scan and removal (folders to the Recycle Bin, registry backed up first). |
| **Reinstall apps** | Brings back, from official sources (Microsoft Store, winget), the apps removed by the debloat: Store, Xbox, Game Bar, Edge, OneDrive, Copilot, Teams, Outlook, Widgets, Camera and more; it first re-enables the policies and services that blocked them. |
| **Registry** | Cleans only safe orphaned entries, with backup and restore. |
| **Settings** | Restore point, "undo everything", virtual memory (page file size), export/import configuration, theme, language. |

On its first elevated run Snello creates a shortcut that opens it **without a UAC prompt** and an ASR exclusion for its own folder. It never bypasses Defender's Tamper Protection.

### Download
Get `Snello.zip` from [Releases](../../releases), extract it and run `Snello.exe` (Windows 11 x64, no install, .NET included). `Snello.Cli.exe` provides the same features from the command line.

### Build
Requires the [.NET 10 SDK](https://dotnet.microsoft.com/). `dotnet publish src/Snello -c Release` produces a single `Snello.exe` that requests administrator rights.

---

## Screenshot

| | |
|---|---|
| ![Defender](docs/screenshots/it/02-defender.png) | ![Windows Update](docs/screenshots/it/03-windows-update.png) |
| ![Pulizia](docs/screenshots/it/04-cleanup.png) | ![Memoria](docs/screenshots/it/05-memory.png) |
| ![Debloat](docs/screenshots/it/06-debloat.png) | ![Servizi](docs/screenshots/it/07-services.png) |
| ![Privacy](docs/screenshots/it/08-privacy.png) | ![Impostazioni](docs/screenshots/it/10-settings.png) |
| ![Reinstalla app](docs/screenshots/it/11-reinstall.png) | ![Registro](docs/screenshots/it/09-registry.png) |

English screenshots: [`docs/screenshots/en`](docs/screenshots/en).

---

## Crediti / Credits

Ideato e testato da **Dimax0987**, progettato e scritto in collaborazione con **Claude** (Anthropic) tramite Claude Code.
*Designed and tested by **Dimax0987**, built in collaboration with **Claude** (Anthropic) using Claude Code.*

Librerie di terze parti / third-party libraries: vedi [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Licenza / License

[MIT](LICENSE). Usalo a tuo rischio: Snello modifica impostazioni di sistema; crea sempre un punto di ripristino o un'immagine del disco. *Use at your own risk: Snello changes system settings; always keep a restore point or a disk image.*
