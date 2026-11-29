using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Snello.Core;

/// <summary>
/// Pulitore del registro PRUDENTE: solo voci che puntano a file o cartelle che non esistono più,
/// solo su dischi fissi locali, mai nulla dentro la cartella di Windows. Ogni voce viene ricontrollata
/// subito prima della rimozione e tutto viene salvato in un file .reg ripristinabile.
/// </summary>
public static class RegistryCleaner
{
    const string CatUninstall = "Programmi disinstallati";
    const string CatAppPaths = "Percorsi dei programmi";
    const string CatRun = "Avvio automatico";
    const string CatMui = "Nomi dei programmi in cache";
    const string CatCompat = "Assistente compatibilità programmi";
    const string CatShared = "DLL condivise";
    const string CatFolders = "Cartelle di installazione";

    static readonly string[] UninstallKeys =
    [
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall",
    ];
    static readonly string[] AppPathKeys =
    [
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths",
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\App Paths",
    ];
    static readonly string[] RunKeys =
    [
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run",
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\RunOnce",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce",
    ];
    const string MuiCacheKey = @"HKEY_CURRENT_USER\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache";
    const string CompatStoreKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store";
    static readonly string[] SharedDllKeys =
    [
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\SharedDLLs",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\SharedDLLs",
    ];
    const string InstallerFoldersKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\Folders";

    static readonly string[] MuiSuffixes = [".FriendlyAppName", ".ApplicationCompany"];

    public static List<RegIssue> Scan()
    {
        var sw = Stopwatch.StartNew();
        var res = new List<RegIssue>();
        void Add(RegCheck chk, string cat, string key, string? value, Func<string, string> describe)
        {
            string? missing;
            try { missing = Evaluate(chk, key, value); } catch { missing = null; }
            if (missing is null) return;
            res.Add(new RegIssue
            {
                Id = MakeId(key, value), Category = cat, KeyPath = key, ValueName = value,
                // le cartelle di Windows Installer servono alla riparazione MSI dei programmi ancora installati: mai preselezionate
                MissingPath = missing, Description = describe(missing), Selected = key != InstallerFoldersKey, Check = chk,
            });
        }

        foreach (var root in UninstallKeys)
            foreach (var sub in SubKeys(root))
            {
                using var k = RegX.Open(sub);
                var dn = k is null ? null : RegX.GetString(k, "DisplayName");
                Add(RegCheck.UninstallEntry, CatUninstall, sub, null,
                    m => L.F("\"{0}\" compare tra i programmi installati, ma il suo programma di disinstallazione e la sua cartella non esistono più ({1}).", dn ?? Path.GetFileName(sub), m));
            }

        foreach (var root in AppPathKeys)
            foreach (var sub in SubKeys(root))
                Add(RegCheck.AppPath, CatAppPaths, sub, null, m => L.F("Il comando \"{0}\" punta a un programma che non esiste più ({1}).", Path.GetFileName(sub), m));

        foreach (var rk in RunKeys)
            foreach (var vn in ValueNames(rk))
                Add(RegCheck.RunValue, CatRun, rk, vn, m => L.F("\"{0}\" dovrebbe avviarsi con Windows, ma il file non esiste più ({1}).", vn, m));

        foreach (var vn in ValueNames(MuiCacheKey))
            Add(RegCheck.MuiCacheName, CatMui, MuiCacheKey, vn, m => L.F("Nome memorizzato per un programma che non esiste più ({0}).", m));

        foreach (var vn in ValueNames(CompatStoreKey))
            Add(RegCheck.ValueNameIsPath, CatCompat, CompatStoreKey, vn, m => L.F("Informazioni di compatibilità per un programma che non esiste più ({0}).", m));

        foreach (var sk in SharedDllKeys)
            foreach (var vn in ValueNames(sk))
                Add(RegCheck.ValueNameIsPath, CatShared, sk, vn, m => L.F("Contatore di una DLL condivisa che non esiste più ({0}).", m));

        foreach (var vn in ValueNames(InstallerFoldersKey))
            Add(RegCheck.ValueNameIsPath, CatFolders, InstallerFoldersKey, vn, m => L.F("Cartella registrata da Windows Installer che non esiste più ({0}).", m));

        Log.Info($"RegistryCleaner.Scan: {res.Count} voci in {sw.ElapsedMilliseconds} ms");
        return res;
    }

    static string MakeId(string key, string? value)
        => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key.ToLowerInvariant() + "|" + (value ?? "\u0001"))))[..16];

    static IEnumerable<string> SubKeys(string root)
    {
        using var k = RegX.Open(root);
        if (k is null) return [];
        try { return k.GetSubKeyNames().Select(n => root + "\\" + n).ToList(); } catch { return []; }
    }

    static IEnumerable<string> ValueNames(string key)
    {
        using var k = RegX.Open(key);
        if (k is null) return [];
        try { return k.GetValueNames().Where(n => n.Length > 0).ToList(); } catch { return []; }
    }

    /// <summary>Un percorso è "sicuramente mancante" solo se assoluto, locale su disco fisso, fuori da Windows e il sistema dice "non trovato".</summary>
    static bool SurelyMissing(string? path)
        => path is not null && !PathX.UnderWindows(path) && PathX.State(path) == PathState.Missing;

    /// <summary>Controlla (o ricontrolla) una voce: restituisce il percorso mancante se è ancora un problema, altrimenti null.</summary>
    static string? Evaluate(RegCheck chk, string key, string? valueName)
    {
        using var k = RegX.Open(key);
        if (k is null) return null;
        switch (chk)
        {
            case RegCheck.UninstallEntry:
            {
                if (!RegSafety.IsDeletableUninstallOrAppPath(key)) return null;
                if (RegX.GetInt(k, "SystemComponent") == 1 || RegX.GetInt(k, "WindowsInstaller") == 1) return null; // gestiti da Windows/MSI
                if (!string.IsNullOrEmpty(RegX.GetString(k, "ParentKeyName"))) return null;
                var us = RegX.GetString(k, "UninstallString");
                if (string.IsNullOrWhiteSpace(us) || us.Contains("msiexec", StringComparison.OrdinalIgnoreCase)) return null;
                var target = PathX.CommandTarget(us);
                if (!SurelyMissing(target)) return null;
                var loc = RegX.GetString(k, "InstallLocation");
                if (!string.IsNullOrWhiteSpace(loc))
                {
                    var lp = PathX.CleanPath(loc.Trim().Trim('"'));
                    if (lp is null || !SurelyMissing(lp)) return null;
                }
                else
                {
                    // senza InstallLocation: deve mancare anche la cartella del programma di disinstallazione
                    var dir = Path.GetDirectoryName(target!);
                    if (dir is null || PathX.IsProtectedFsPath(dir) || !SurelyMissing(dir)) return null;
                }
                return target;
            }
            case RegCheck.AppPath:
            {
                if (!RegSafety.IsDeletableUninstallOrAppPath(key)) return null;
                var def = RegX.GetString(k, "");
                var p = PathX.CleanPath(def);
                return SurelyMissing(p) ? p : null;
            }
            case RegCheck.RunValue:
            {
                if (valueName is null || !RegX.HasValue(k, valueName)) return null;
                var t = PathX.CommandTarget(RegX.GetString(k, valueName));
                return SurelyMissing(t) ? t : null;
            }
            case RegCheck.MuiCacheName:
            {
                if (valueName is null || valueName.StartsWith('@') || !RegX.HasValue(k, valueName)) return null;
                var suf = MuiSuffixes.FirstOrDefault(s => valueName.EndsWith(s, StringComparison.OrdinalIgnoreCase));
                if (suf is null) return null;
                var p = PathX.CleanPath(valueName[..^suf.Length]);
                return SurelyMissing(p) ? p : null;
            }
            case RegCheck.ValueNameIsPath:
            {
                if (valueName is null || !RegX.HasValue(k, valueName)) return null;
                var p = PathX.CleanPath(valueName);
                return SurelyMissing(p) ? p : null;
            }
        }
        return null;
    }

    /// <summary>
    /// Rimuove le voci selezionate (Selected = true). Prima ricontrolla ognuna, poi salva un backup .reg
    /// di tutto ciò che sta per eliminare. Restituisce il percorso del backup ("" se non c'era nulla da rimuovere).
    /// </summary>
    public static string Fix(IEnumerable<RegIssue> issues)
    {
        var todo = new List<RegIssue>();
        foreach (var i in issues.Where(i => i.Selected))
        {
            i.Fixed = false; i.Error = null;
            string? still;
            try { still = Evaluate(i.Check, i.KeyPath, i.ValueName); } catch { still = null; }
            bool locationOk = i.ValueName is null ? RegSafety.IsDeletableUninstallOrAppPath(i.KeyPath)
                                                  : RegSafety.IsDeletableValueLocation(i.KeyPath);
            if (still is null) { i.Error = "Non è più un problema (il file esiste di nuovo o la voce è già stata rimossa): lasciata com'è."; continue; }
            if (!locationOk) { i.Error = "Percorso del registro protetto: lasciato com'è."; continue; }
            todo.Add(i);
        }
        if (todo.Count == 0) { Log.Info("RegistryCleaner.Fix: nulla da rimuovere"); return ""; }

        var sb = new StringBuilder();
        foreach (var i in todo)
        {
            bool ok = i.ValueName is null ? RegX.AppendKey(sb, i.KeyPath) : RegX.AppendValue(sb, i.KeyPath, i.ValueName);
            if (!ok) i.Error = "Voce non più presente.";
        }
        var backup = RegX.NewBackupPath("pulizia_registro");
        RegX.WriteRegFile(backup, sb); // se fallisce lancia l'eccezione: nulla viene eliminato
        Log.Info("Backup pulizia registro: " + backup);

        int n = 0;
        foreach (var i in todo.Where(i => i.Error is null))
        {
            var err = RegX.Delete(i.KeyPath, i.ValueName);
            if (err is null) { i.Fixed = true; n++; Log.Info($"Registro: rimosso {i.KeyPath}{(i.ValueName is null ? "" : " → " + i.ValueName)}"); }
            else { i.Error = err; Log.Warn($"Registro: non rimosso {i.KeyPath} {i.ValueName}: {err}"); }
        }
        Log.Info($"RegistryCleaner.Fix: rimosse {n}/{todo.Count} voci");
        return backup;
    }

    /// <summary>Reimporta un backup .reg (le chiavi di HKEY_LOCAL_MACHINE richiedono i diritti di amministratore).</summary>
    public static void Restore(string backupFile)
    {
        if (!File.Exists(backupFile)) throw new FileNotFoundException("File di backup non trovato.", backupFile);
        var err = RegX.Import(backupFile);
        if (err is not null)
        {
            Log.Error($"Ripristino di {backupFile} non riuscito: {err}");
            throw new InvalidOperationException(L.T("Ripristino non riuscito: ") + err + (Sys.IsAdmin ? "" : L.T(" (prova ad avviare Snello come amministratore)")));
        }
        Log.Info("Ripristinato backup del registro: " + backupFile);
    }

    /// <summary>Tutti i backup .reg (pulizia registro e residui), dal più recente.</summary>
    public static List<string> ListBackups()
    {
        if (!Directory.Exists(RegX.BackupDir)) return [];
        return new DirectoryInfo(RegX.BackupDir).GetFiles("*.reg")
            .OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).ToList();
    }
}
