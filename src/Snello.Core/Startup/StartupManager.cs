using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Win32;
using TS = Microsoft.Win32.TaskScheduler;

namespace Snello.Core;

/// <summary>
/// Gestione dei programmi all'avvio. Lo stato attivo/disattivo delle voci Run e della cartella Esecuzione automatica
/// usa le stesse chiavi Explorer\StartupApproved di Gestione attività, quindi i due strumenti sono sempre allineati.
/// </summary>
public static class StartupManager
{
    const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunOncePath = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    const string Run32Path = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    const string ApprovedBase = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    /// <summary>Dove Snello parcheggia le voci RunOnce disattivate (Windows non ha un interruttore per RunOnce).</summary>
    const string RunOnceDisabledPath = @"Software\Snello\StartupDisabled\RunOnce";

    const string AdminMsg = "Per modificare questa voce bisogna avviare Snello come amministratore.";
    const string GoneMsg = "La voce non esiste più: aggiorna l'elenco.";

    // ================= ELENCO =================

    public static List<StartupEntry> List(bool includeMicrosoftTasks = false, bool includeServices = false)
    {
        var list = new List<StartupEntry>();
        void Safe(string what, Action a)
        {
            try { a(); }
            catch (Exception ex) { Log.Warn($"Avvio: impossibile leggere {what}: {ex.Message}"); }
        }
        foreach (var k in new[] { StartupKind.RunUser, StartupKind.RunMachine, StartupKind.RunMachine32 })
            Safe(k.ToString(), () => AddRun(list, k));
        foreach (var k in new[] { StartupKind.RunOnceUser, StartupKind.RunOnceMachine })
            Safe(k.ToString(), () => AddRunOnce(list, k));
        foreach (var k in new[] { StartupKind.StartupFolderUser, StartupKind.StartupFolderCommon })
            Safe(k.ToString(), () => AddFolder(list, k));
        Safe("attività pianificate", () => AddTasks(list, includeMicrosoftTasks));
        if (includeServices) Safe("servizi", () => AddServices(list));
        return list;
    }

    static RegistryKey Base(RegistryHive h) =>
        RegistryKey.OpenBaseKey(h, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);

    static RegistryHive HiveOf(StartupKind k) => k switch
    {
        StartupKind.RunUser or StartupKind.RunOnceUser or StartupKind.StartupFolderUser => RegistryHive.CurrentUser,
        _ => RegistryHive.LocalMachine,
    };

    static string RunKeyPath(StartupKind k) => k switch
    {
        StartupKind.RunUser or StartupKind.RunMachine => RunPath,
        StartupKind.RunMachine32 => Run32Path,
        StartupKind.RunOnceUser or StartupKind.RunOnceMachine => RunOncePath,
        _ => throw new ArgumentOutOfRangeException(nameof(k)),
    };

    /// <summary>Sottochiave StartupApproved usata da Gestione attività per questo tipo.</summary>
    static string? ApprovedSub(StartupKind k) => k switch
    {
        StartupKind.RunUser or StartupKind.RunMachine => "Run",
        StartupKind.RunMachine32 => "Run32",
        StartupKind.StartupFolderUser or StartupKind.StartupFolderCommon => "StartupFolder",
        _ => null,
    };

    static string FolderOf(StartupKind k) => Environment.GetFolderPath(k == StartupKind.StartupFolderUser
        ? Environment.SpecialFolder.Startup : Environment.SpecialFolder.CommonStartup);

    static bool IsRun(StartupKind k) => k is StartupKind.RunUser or StartupKind.RunMachine or StartupKind.RunMachine32;
    static bool IsRunOnce(StartupKind k) => k is StartupKind.RunOnceUser or StartupKind.RunOnceMachine;
    static bool IsFolder(StartupKind k) => k is StartupKind.StartupFolderUser or StartupKind.StartupFolderCommon;

    public static string LocationTextOf(StartupKind k, string? extra = null) => k switch
    {
        StartupKind.RunUser => "Registro (utente) – Run",
        StartupKind.RunMachine => "Registro (tutti gli utenti) – Run",
        StartupKind.RunMachine32 => "Registro (tutti gli utenti, programmi a 32 bit) – Run",
        StartupKind.RunOnceUser => "Registro (utente) – RunOnce (una sola volta)",
        StartupKind.RunOnceMachine => "Registro (tutti gli utenti) – RunOnce (una sola volta)",
        StartupKind.StartupFolderUser => "Cartella Esecuzione automatica (utente)",
        StartupKind.StartupFolderCommon => "Cartella Esecuzione automatica (tutti gli utenti)",
        StartupKind.ScheduledTask => L.T("Utilità di pianificazione – ") + (extra ?? ""),
        StartupKind.Service => "Servizio – avvio automatico",
        _ => k.ToString(),
    };

    static StartupEntry Make(StartupKind kind, string key, string name, string command, string? filePath, bool enabled)
    {
        var (pub, desc, isMs) = StartupFileInfo.ReadVersion(filePath);
        return new StartupEntry
        {
            Id = $"{kind}|{key}",
            Name = name,
            Command = command,
            FilePath = filePath,
            FileExists = !string.IsNullOrEmpty(filePath) && File.Exists(filePath),
            Publisher = pub,
            FileDescription = desc,
            Kind = kind,
            LocationText = LocationTextOf(kind),
            Enabled = enabled,
            IsMicrosoft = isMs,
            NeedsAdmin = HiveOf(kind) == RegistryHive.LocalMachine,
        };
    }

    /// <summary>Come Gestione attività: nessun valore = attivo; primo byte pari (02/06) = attivo, dispari (03/07) = disattivo.</summary>
    static bool ApprovedEnabled(byte[]? b) => b is null || b.Length == 0 || (b[0] & 1) == 0;

    static void AddRun(List<StartupEntry> list, StartupKind kind)
    {
        var hive = HiveOf(kind);
        using var root = Base(hive);
        using var k = root.OpenSubKey(RunKeyPath(kind));
        if (k is null) return;
        using var ak = root.OpenSubKey(ApprovedBase + ApprovedSub(kind));
        foreach (var name in k.GetValueNames())
        {
            if (string.IsNullOrEmpty(name)) continue;
            var cmd = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
            var enabled = ApprovedEnabled(ak?.GetValue(name) as byte[]);
            list.Add(Make(kind, name, name, cmd, StartupFileInfo.ResolvePath(cmd), enabled));
        }
    }

    static void AddRunOnce(List<StartupEntry> list, StartupKind kind)
    {
        using var root = Base(HiveOf(kind));
        foreach (var (path, enabled) in new[] { (RunOncePath, true), (RunOnceDisabledPath, false) })
        {
            using var k = root.OpenSubKey(path);
            if (k is null) continue;
            foreach (var name in k.GetValueNames())
            {
                if (string.IsNullOrEmpty(name)) continue;
                var cmd = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
                list.Add(Make(kind, name, name, cmd, StartupFileInfo.ResolvePath(cmd), enabled));
            }
        }
    }

    static void AddFolder(List<StartupEntry> list, StartupKind kind)
    {
        var dir = FolderOf(kind);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
        using var root = Base(HiveOf(kind));
        using var ak = root.OpenSubKey(ApprovedBase + "StartupFolder");
        foreach (var file in Directory.GetFiles(dir))
        {
            var fileName = Path.GetFileName(file);
            if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
            string cmd; string? target;
            if (Path.GetExtension(file).Equals(".lnk", StringComparison.OrdinalIgnoreCase) && StartupFileInfo.ReadShortcut(file) is { } lnk
                && !string.IsNullOrWhiteSpace(lnk.Target))
            {
                cmd = (lnk.Target.Contains(' ') ? $"\"{lnk.Target}\"" : lnk.Target) + (lnk.Args.Length > 0 ? " " + lnk.Args : "");
                target = StartupFileInfo.ResolvePath(cmd) ?? lnk.Target;
            }
            else { cmd = file; target = file; }
            var enabled = ApprovedEnabled(ak?.GetValue(fileName) as byte[]);
            var e = Make(kind, fileName, Path.GetFileNameWithoutExtension(file), cmd, target, enabled);
            list.Add(e);
        }
    }

    static bool IsMicrosoftFolder(string path) =>
        path.Equals(@"\Microsoft", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);

    static bool IsCurrentUser(string? userId)
    {
        if (string.IsNullOrEmpty(userId)) return true;
        var id = WindowsIdentity.GetCurrent();
        var me = Environment.UserName;
        return userId.Equals(me, StringComparison.OrdinalIgnoreCase)
            || userId.EndsWith("\\" + me, StringComparison.OrdinalIgnoreCase)
            || userId.Equals(id.Name, StringComparison.OrdinalIgnoreCase)
            || userId.Equals(id.User?.Value, StringComparison.OrdinalIgnoreCase);
    }

    static void AddTasks(List<StartupEntry> list, bool includeMicrosoft)
    {
        using var ts = new TS.TaskService();
        void Walk(TS.TaskFolder f)
        {
            if (!includeMicrosoft && IsMicrosoftFolder(f.Path)) return;
            TS.TaskCollection tasks;
            try { tasks = f.GetTasks(); } catch { return; }
            foreach (var t in tasks)
            {
                try
                {
                    using (t)
                    {
                        var def = t.Definition;
                        if (!def.Triggers.Any(tr => tr is TS.LogonTrigger || tr is TS.BootTrigger)) continue;
                        var exec = def.Actions.OfType<TS.ExecAction>().FirstOrDefault();
                        string cmd; string? path;
                        if (exec is not null)
                        {
                            var p = exec.Path ?? "";
                            cmd = (p.Contains(' ') && !p.StartsWith('"') ? $"\"{p}\"" : p) + (string.IsNullOrEmpty(exec.Arguments) ? "" : " " + exec.Arguments);
                            path = StartupFileInfo.ResolvePath(cmd);
                        }
                        else if (def.Actions.OfType<TS.ComHandlerAction>().FirstOrDefault() is { } com)
                        {
                            var clsid = com.ClassId.ToString("B");
                            cmd = L.F("Gestore COM {0}", clsid) + (string.IsNullOrEmpty(com.Data) ? "" : " " + com.Data);
                            path = ComServerPath(clsid);
                        }
                        else
                        {
                            cmd = def.Actions.Count > 0 ? def.Actions[0].ToString() : "";
                            path = null;
                        }
                        var (pub, desc, fileMs) = StartupFileInfo.ReadVersion(path);
                        var isMs = IsMicrosoftFolder(f.Path) || fileMs
                                   || StartupFileInfo.IsMicrosoftName(def.RegistrationInfo.Author);
                        if (isMs && !includeMicrosoft) continue;
                        var pr = def.Principal;
                        var needsAdmin = pr.RunLevel == TS.TaskRunLevel.Highest
                                         || pr.LogonType == TS.TaskLogonType.ServiceAccount
                                         || !IsCurrentUser(pr.UserId);
                        list.Add(new StartupEntry
                        {
                            Id = $"{StartupKind.ScheduledTask}|{t.Path}",
                            Name = t.Name,
                            Command = cmd,
                            FilePath = path,
                            FileExists = !string.IsNullOrEmpty(path) && File.Exists(path),
                            Publisher = pub,
                            FileDescription = desc ?? NullIfEmpty(def.RegistrationInfo.Description),
                            Kind = StartupKind.ScheduledTask,
                            LocationText = LocationTextOf(StartupKind.ScheduledTask, t.Path),
                            Enabled = t.Enabled,
                            IsMicrosoft = isMs,
                            NeedsAdmin = needsAdmin,
                        });
                    }
                }
                catch (Exception ex) { Log.Warn($"Avvio: attività illeggibile in {f.Path}: {ex.Message}"); }
            }
            TS.TaskFolderCollection subs;
            try { subs = f.SubFolders; } catch { return; }
            foreach (var sub in subs) { try { Walk(sub); } catch { } }
        }
        Walk(ts.RootFolder);
    }

    /// <summary>DLL (o EXE) che implementa una classe COM, per le attività con azione "gestore COM".</summary>
    static string? ComServerPath(string clsid)
    {
        try
        {
            using var root = Base(RegistryHive.ClassesRoot);
            foreach (var sub in new[] { "InprocServer32", "LocalServer32" })
            {
                using var k = root.OpenSubKey($@"CLSID\{clsid}\{sub}");
                if (k?.GetValue(null, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() is { Length: > 0 } v)
                    return StartupFileInfo.ResolvePath(v.Contains(' ') && !v.StartsWith('"') && File.Exists(Environment.ExpandEnvironmentVariables(v)) ? $"\"{v}\"" : v);
            }
        }
        catch { }
        return null;
    }

    static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) || s.StartsWith("$(") ? null : s;

    /// <summary>Percorso del file del servizio (per svchost: la ServiceDll).</summary>
    static (string? Image, string? File) ServiceFile(string serviceName)
    {
        using var root = Base(RegistryHive.LocalMachine);
        using var k = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName);
        var img = k?.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString();
        if (string.IsNullOrWhiteSpace(img)) return (img, null);
        var norm = img.Trim();
        if (norm.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) norm = "%SystemRoot%" + norm[11..];
        else if (norm.StartsWith(@"\??\")) norm = norm[4..];
        else if (norm.StartsWith(@"system32\", StringComparison.OrdinalIgnoreCase)) norm = @"%SystemRoot%\" + norm;
        var file = StartupFileInfo.ResolvePath(norm);
        if (file is not null && Path.GetFileName(file).Equals("svchost.exe", StringComparison.OrdinalIgnoreCase))
        {
            using var pk = k!.OpenSubKey("Parameters");
            var dll = (pk?.GetValue("ServiceDll") ?? k.GetValue("ServiceDll"))?.ToString();
            if (!string.IsNullOrWhiteSpace(dll)) file = Environment.ExpandEnvironmentVariables(dll);
        }
        return (img, file);
    }

    static void AddServices(List<StartupEntry> list)
    {
        var state = StartupState.Load();
        foreach (var sc in ServiceController.GetServices())
        {
            using (sc)
            {
                try
                {
                    var start = sc.StartType;
                    var ours = state.DisabledServices.ContainsKey(sc.ServiceName);
                    if (start != ServiceStartMode.Automatic && !(ours && start == ServiceStartMode.Disabled)) continue;
                    var (img, file) = ServiceFile(sc.ServiceName);
                    var (pub, desc, isMs) = StartupFileInfo.ReadVersion(file);
                    if (isMs) continue;
                    list.Add(new StartupEntry
                    {
                        Id = $"{StartupKind.Service}|{sc.ServiceName}",
                        Name = sc.DisplayName,
                        Command = img ?? "",
                        FilePath = file,
                        FileExists = !string.IsNullOrEmpty(file) && File.Exists(file),
                        Publisher = pub,
                        FileDescription = desc,
                        Kind = StartupKind.Service,
                        LocationText = LocationTextOf(StartupKind.Service),
                        Enabled = start != ServiceStartMode.Disabled,
                        IsMicrosoft = false,
                        NeedsAdmin = true,
                    });
                }
                catch (Exception ex) { Log.Warn($"Avvio: servizio {sc.ServiceName} illeggibile: {ex.Message}"); }
            }
        }
    }

    // ================= ATTIVA / DISATTIVA =================

    static string KeyOf(StartupEntry e)
    {
        var prefix = e.Kind + "|";
        if (!e.Id.StartsWith(prefix, StringComparison.Ordinal))
            throw new ArgumentException("Identificativo della voce non valido: " + e.Id);
        return e.Id[prefix.Length..];
    }

    static void RequireAdmin(bool needsAdmin)
    {
        if (needsAdmin && !Sys.IsAdmin) throw new UnauthorizedAccessException(AdminMsg);
    }

    public static void SetEnabled(StartupEntry e, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(e);
        var key = KeyOf(e);
        try
        {
            switch (e.Kind)
            {
                case var k when IsRun(k):
                    RequireAdmin(HiveOf(k) == RegistryHive.LocalMachine);
                    using (var root = Base(HiveOf(k)))
                    using (var rk = root.OpenSubKey(RunKeyPath(k)))
                        if (rk?.GetValue(key) is null) throw new InvalidOperationException(GoneMsg);
                    WriteApproved(HiveOf(k), ApprovedSub(k)!, key, enabled);
                    break;

                case var k when IsFolder(k):
                    RequireAdmin(HiveOf(k) == RegistryHive.LocalMachine);
                    if (!File.Exists(Path.Combine(FolderOf(k), key))) throw new InvalidOperationException(GoneMsg);
                    WriteApproved(HiveOf(k), "StartupFolder", key, enabled);
                    break;

                case var k when IsRunOnce(k):
                    RequireAdmin(HiveOf(k) == RegistryHive.LocalMachine);
                    MoveValue(HiveOf(k), enabled ? RunOnceDisabledPath : RunOncePath, enabled ? RunOncePath : RunOnceDisabledPath, key);
                    break;

                case StartupKind.ScheduledTask:
                    using (var ts = new TS.TaskService())
                    {
                        using var t = ts.GetTask(key) ?? throw new InvalidOperationException(GoneMsg);
                        t.Enabled = enabled;
                    }
                    break;

                case StartupKind.Service:
                    RequireAdmin(true);
                    SetServiceEnabled(key, enabled);
                    break;
            }
        }
        catch (UnauthorizedAccessException ex) when (ex.Message != AdminMsg) { throw new UnauthorizedAccessException(AdminMsg, ex); }
        catch (System.Security.SecurityException ex) { throw new UnauthorizedAccessException(AdminMsg, ex); }
        e.Enabled = enabled;
        Log.Info($"Avvio: {(enabled ? "attivata" : "disattivata")} la voce {e.Id}");
    }

    /// <summary>Scrive il valore StartupApproved esattamente come Gestione attività (12 byte: stato + FILETIME di disattivazione).</summary>
    static void WriteApproved(RegistryHive hive, string sub, string name, bool enabled)
    {
        using var root = Base(hive);
        using var k = root.CreateSubKey(ApprovedBase + sub, true);
        var old = k.GetValue(name) as byte[];
        // Mantiene la "famiglia" 02/03 oppure 06/07 se già presente, come fa Gestione attività.
        byte b0 = old is { Length: > 0 } && (old[0] & ~0x05) == 0x02 ? old[0] : (byte)0x02;
        b0 = enabled ? (byte)(b0 & ~1) : (byte)(b0 | 1);
        var data = new byte[12];
        data[0] = b0;
        if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
        k.SetValue(name, data, RegistryValueKind.Binary);
    }

    static void MoveValue(RegistryHive hive, string from, string to, string name)
    {
        using var root = Base(hive);
        using var src = root.OpenSubKey(from, true);
        var val = src?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (src is null || val is null)
        {
            using var dst0 = root.OpenSubKey(to);
            if (dst0?.GetValue(name) is not null) return; // già nello stato voluto
            throw new InvalidOperationException(GoneMsg);
        }
        var kind = src.GetValueKind(name);
        using (var dst = root.CreateSubKey(to, true)) dst.SetValue(name, val, kind);
        src.DeleteValue(name, false);
    }

    static void SetServiceEnabled(string name, bool enabled)
    {
        var state = StartupState.Load();
        string mode;
        if (enabled)
        {
            mode = state.DisabledServices.TryGetValue(name, out var orig) ? orig : "auto";
        }
        else
        {
            using var root = Base(RegistryHive.LocalMachine);
            using var k = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name) ?? throw new InvalidOperationException(GoneMsg);
            var delayed = k.GetValue("DelayedAutostart") is int d && d == 1;
            if (!state.DisabledServices.ContainsKey(name)) state.DisabledServices[name] = delayed ? "delayed-auto" : "auto";
            state.Save();
            mode = "disabled";
        }
        var r = Sys.Run("sc.exe", $"config \"{name}\" start= {mode}", 60_000);
        if (!r.Ok)
        {
            if (r.ExitCode == 5) throw new UnauthorizedAccessException(AdminMsg);
            throw new InvalidOperationException(L.F("Impossibile modificare il servizio {0}: {1} {2}", name, r.Out.Trim(), r.Err.Trim()));
        }
        if (enabled && state.DisabledServices.Remove(name)) state.Save();
    }

    // ================= ELIMINA / RIPRISTINA =================

    public static void Delete(StartupEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Kind == StartupKind.Service)
            throw new InvalidOperationException("I servizi non si possono eliminare da qui: puoi solo disattivarli.");
        var key = KeyOf(e);
        RequireAdmin(e.Kind != StartupKind.ScheduledTask && HiveOf(e.Kind) == RegistryHive.LocalMachine);

        var rec = new DeletedStartupRecord
        {
            BackupId = Guid.NewGuid().ToString("N")[..12],
            DeletedAt = DateTime.Now,
            OriginalId = e.Id,
            Kind = e.Kind,
            Name = e.Name,
            Command = e.Command,
            FilePath = e.FilePath,
            Publisher = e.Publisher,
            FileDescription = e.FileDescription,
            IsMicrosoft = e.IsMicrosoft,
            Enabled = e.Enabled,
            NeedsAdmin = e.NeedsAdmin,
            LocationText = e.LocationText,
        };

        Action destroy;
        try
        {
            if (IsRun(e.Kind) || IsRunOnce(e.Kind))
            {
                var hive = HiveOf(e.Kind);
                var path = RunKeyPath(e.Kind);
                using (var root = Base(hive))
                {
                    using var k0 = root.OpenSubKey(path);
                    if (IsRunOnce(e.Kind) && k0?.GetValue(key) is null) path = RunOnceDisabledPath;
                    using var k = root.OpenSubKey(path);
                    var val = k?.GetValue(key, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (k is null || val is null) throw new InvalidOperationException(GoneMsg);
                    rec.ValueName = key;
                    rec.ValueData = val is string[] arr ? string.Join(" ", arr) : val.ToString();
                    rec.ValueExpand = k.GetValueKind(key) == RegistryValueKind.ExpandString;
                    rec.Enabled = IsRunOnce(e.Kind) ? path == RunOncePath : rec.Enabled;
                    if (ApprovedSub(e.Kind) is { } sub)
                    {
                        using var ak = root.OpenSubKey(ApprovedBase + sub);
                        if (ak?.GetValue(key) is byte[] b) rec.ApprovedHex = Convert.ToHexString(b);
                    }
                }
                var finalPath = path;
                destroy = () =>
                {
                    using var root = Base(hive);
                    using (var k = root.OpenSubKey(finalPath, true)) k?.DeleteValue(key, false);
                    if (ApprovedSub(e.Kind) is { } sub)
                        using (var ak = root.OpenSubKey(ApprovedBase + sub, true)) ak?.DeleteValue(key, false);
                };
            }
            else if (IsFolder(e.Kind))
            {
                var file = Path.Combine(FolderOf(e.Kind), key);
                if (!File.Exists(file)) throw new InvalidOperationException(GoneMsg);
                Directory.CreateDirectory(StartupState.BackupFilesDir);
                var backup = Path.Combine(StartupState.BackupFilesDir, rec.BackupId + "_" + key);
                File.Copy(file, backup, true);
                rec.OriginalFile = file;
                rec.BackupFile = backup;
                using (var root = Base(HiveOf(e.Kind)))
                using (var ak = root.OpenSubKey(ApprovedBase + "StartupFolder"))
                    if (ak?.GetValue(key) is byte[] b) rec.ApprovedHex = Convert.ToHexString(b);
                destroy = () =>
                {
                    File.Delete(file);
                    try
                    {
                        using var root = Base(HiveOf(e.Kind));
                        using var ak = root.OpenSubKey(ApprovedBase + "StartupFolder", true);
                        ak?.DeleteValue(key, false);
                    }
                    catch (Exception ex) { Log.Warn("Avvio: valore StartupApproved non rimosso: " + ex.Message); }
                };
            }
            else // ScheduledTask
            {
                using var ts = new TS.TaskService();
                using var t = ts.GetTask(key) ?? throw new InvalidOperationException(GoneMsg);
                rec.TaskPath = t.Path;
                rec.TaskXml = t.Xml;
                rec.Enabled = t.Enabled;
                destroy = () =>
                {
                    using var ts2 = new TS.TaskService();
                    using var t2 = ts2.GetTask(key) ?? throw new InvalidOperationException(GoneMsg);
                    t2.Folder.DeleteTask(t2.Name, true);
                };
            }
        }
        catch (System.Security.SecurityException ex) { throw new UnauthorizedAccessException(AdminMsg, ex); }

        // Prima si salva il backup, poi si elimina: se l'eliminazione fallisce il backup viene tolto.
        var state = StartupState.Load();
        state.Deleted.Add(rec);
        state.Save();
        try { destroy(); }
        catch (Exception ex)
        {
            state.Deleted.Remove(rec);
            state.Save();
            if (rec.BackupFile is not null) try { File.Delete(rec.BackupFile); } catch { }
            if (ex is UnauthorizedAccessException or System.Security.SecurityException) throw new UnauthorizedAccessException(AdminMsg, ex);
            throw;
        }
        Log.Info($"Avvio: eliminata la voce {e.Id} (backup {rec.BackupId})");
    }

    public static List<StartupEntry> ListDeleted() =>
        StartupState.Load().Deleted
            .OrderByDescending(r => r.DeletedAt)
            .Select(r => new StartupEntry
            {
                Id = r.BackupId,
                Name = r.Name,
                Command = r.Command,
                FilePath = r.FilePath,
                FileExists = !string.IsNullOrEmpty(r.FilePath) && File.Exists(r.FilePath),
                Publisher = r.Publisher,
                FileDescription = r.FileDescription,
                Kind = r.Kind,
                LocationText = L.T(r.LocationText) + L.F(" – eliminata il {0:dd/MM/yyyy HH:mm}", r.DeletedAt),
                Enabled = r.Enabled,
                IsMicrosoft = r.IsMicrosoft,
                NeedsAdmin = r.NeedsAdmin,
            })
            .ToList();

    /// <summary>Rimette al suo posto una voce eliminata. <paramref name="id"/> è l'Id restituito da <see cref="ListDeleted"/>.</summary>
    public static void RestoreDeleted(string id)
    {
        var state = StartupState.Load();
        var rec = state.Deleted.FirstOrDefault(r => r.BackupId == id)
                  ?? state.Deleted.LastOrDefault(r => r.OriginalId == id)
                  ?? throw new InvalidOperationException("Non trovo questa voce tra quelle eliminate.");
        RequireAdmin(rec.Kind != StartupKind.ScheduledTask && HiveOf(rec.Kind) == RegistryHive.LocalMachine);
        try
        {
            if (IsRun(rec.Kind) || IsRunOnce(rec.Kind))
            {
                var name = rec.ValueName!;
                var path = IsRunOnce(rec.Kind) && !rec.Enabled ? RunOnceDisabledPath : RunKeyPath(rec.Kind);
                using var root = Base(HiveOf(rec.Kind));
                using var k = root.CreateSubKey(path, true);
                var existing = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString();
                if (existing is not null && existing != rec.ValueData)
                    throw new InvalidOperationException(L.F("Esiste già una voce di avvio chiamata \"{0}\" con un comando diverso.", name));
                k.SetValue(name, rec.ValueData ?? "", rec.ValueExpand ? RegistryValueKind.ExpandString : RegistryValueKind.String);
                if (rec.ApprovedHex is not null && ApprovedSub(rec.Kind) is { } sub)
                {
                    using var ak = root.CreateSubKey(ApprovedBase + sub, true);
                    ak.SetValue(name, Convert.FromHexString(rec.ApprovedHex), RegistryValueKind.Binary);
                }
            }
            else if (IsFolder(rec.Kind))
            {
                if (rec.BackupFile is null || !File.Exists(rec.BackupFile))
                    throw new InvalidOperationException("La copia di sicurezza del collegamento non c'è più.");
                if (File.Exists(rec.OriginalFile))
                    throw new InvalidOperationException("Nella cartella Esecuzione automatica c'è già un file con questo nome.");
                Directory.CreateDirectory(Path.GetDirectoryName(rec.OriginalFile!)!);
                File.Copy(rec.BackupFile, rec.OriginalFile!);
                if (rec.ApprovedHex is not null)
                {
                    using var root = Base(HiveOf(rec.Kind));
                    using var ak = root.CreateSubKey(ApprovedBase + "StartupFolder", true);
                    ak.SetValue(Path.GetFileName(rec.OriginalFile!), Convert.FromHexString(rec.ApprovedHex), RegistryValueKind.Binary);
                }
                try { File.Delete(rec.BackupFile); } catch { }
            }
            else if (rec.Kind == StartupKind.ScheduledTask)
            {
                using var ts = new TS.TaskService();
                if (ts.GetTask(rec.TaskPath!) is { } exists) { exists.Dispose(); throw new InvalidOperationException("Esiste già un'attività con questo nome."); }
                var cut = rec.TaskPath!.LastIndexOf('\\');
                var folderPath = cut <= 0 ? @"\" : rec.TaskPath[..cut];
                var taskName = rec.TaskPath[(cut + 1)..];
                TS.TaskFolder? folder = null;
                try { folder = ts.GetFolder(folderPath); } catch { }
                folder ??= ts.RootFolder.CreateFolder(folderPath.TrimStart('\\'), (string?)null, false);
                var td = ts.NewTask();
                td.XmlText = rec.TaskXml!;
                folder.RegisterTaskDefinition(taskName, td);
            }
            else throw new InvalidOperationException("Questo tipo di voce non si può ripristinare.");
        }
        catch (System.Security.SecurityException ex) { throw new UnauthorizedAccessException(AdminMsg, ex); }
        catch (UnauthorizedAccessException ex) when (ex.Message != AdminMsg) { throw new UnauthorizedAccessException(AdminMsg, ex); }

        state.Deleted.Remove(rec);
        state.Save();
        Log.Info($"Avvio: ripristinata la voce {rec.OriginalId} (backup {rec.BackupId})");
    }
}
