using System.Runtime.InteropServices;
using System.Diagnostics;

namespace Snello.Core;

internal enum PathState { Exists, Missing, Unknown }

/// <summary>Helper interni per percorsi: espansione, esistenza "prudente", parsing delle righe di comando, cartelle protette.</summary>
internal static class PathX
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFileAttributesW(string lpFileName);

    static readonly string Windir = Sys.Windir.TrimEnd('\\');

    public static string Expand(string s) => Environment.ExpandEnvironmentVariables(s.Trim());

    /// <summary>Rimuove virgolette, indice icona (",0") e argomenti tipo "@...". Restituisce null se non è un percorso assoluto locale.</summary>
    public static string? CleanPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = Expand(raw).Trim();
        if (s.StartsWith('@')) s = s[1..];
        if (s.StartsWith('"')) { var e = s.IndexOf('"', 1); s = e > 0 ? s[1..e] : s.Trim('"'); }
        // indice risorsa/icona: "C:\x\app.exe,0" o ",-101"
        var c = s.LastIndexOf(',');
        if (c > 2 && int.TryParse(s[(c + 1)..].Trim(), out _)) s = s[..c];
        s = s.Trim().Trim('"');
        if (s.StartsWith(@"\\?\")) s = s[4..];
        if (s.Contains('%')) return null;               // variabile non espandibile
        if (s.Length < 3) return null;
        if (s.StartsWith(@"\\")) return s;               // UNC: lo decide IsLocalFixed
        if (!(char.IsLetter(s[0]) && s[1] == ':' && s[2] == '\\')) return null;
        try { return Path.GetFullPath(s); } catch { return null; }
    }

    /// <summary>True solo per percorsi su un disco fisso locale presente (mai rete, rimovibili, CD o unità scollegate).</summary>
    public static bool IsLocalFixed(string path)
    {
        if (path.StartsWith(@"\\")) return false;
        if (path.Length < 3 || path[1] != ':') return false;
        try { return new DriveInfo(path[..1]).DriveType == DriveType.Fixed; }
        catch { return false; }
    }

    /// <summary>
    /// Esistenza prudente: Missing solo se Windows risponde "file/percorso non trovato" su un disco fisso locale.
    /// Accesso negato, unità rimovibili/di rete o percorsi strani → Unknown (mai segnalati come mancanti).
    /// </summary>
    public static PathState State(string? path)
    {
        if (path is null || !IsLocalFixed(path)) return PathState.Unknown;
        var a = GetFileAttributesW(path);
        if (a != 0xFFFFFFFF) return PathState.Exists;
        var err = Marshal.GetLastWin32Error();
        return err is 2 or 3 ? PathState.Missing : PathState.Unknown; // 2 FILE_NOT_FOUND, 3 PATH_NOT_FOUND
    }

    public static bool UnderWindows(string path) => IsUnder(path, Windir);

    public static bool IsUnder(string path, string dir)
    {
        if (string.IsNullOrEmpty(dir)) return false;
        dir = dir.TrimEnd('\\');
        path = path.TrimEnd('\\');
        return path.Equals(dir, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Cerca un eseguibile senza percorso come farebbe Windows (System32, Windows, PATH).</summary>
    public static string? Resolve(string exe)
    {
        if (exe.Contains('\\')) return exe;
        var names = Path.HasExtension(exe) ? [exe] : new[] { exe + ".exe", exe };
        var dirs = new List<string> { Sys.System32, Sys.Windir };
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries));
        foreach (var d in dirs)
            foreach (var n in names)
            {
                try { var p = Path.Combine(Expand(d), n); if (File.Exists(p)) return p; } catch { }
            }
        return null;
    }

    /// <summary>
    /// Divide una riga di comando in eseguibile + argomenti. Gestisce percorsi tra virgolette e
    /// percorsi con spazi senza virgolette (prova i prefissi finché trova un file esistente, altrimenti taglia a ".exe").
    /// </summary>
    public static (string exe, string args)? SplitCommand(string? cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd)) return null;
        var s = Expand(cmd).Trim();
        if (s.StartsWith('"'))
        {
            var e = s.IndexOf('"', 1);
            if (e < 0) return (s.Trim('"'), "");
            return (s[1..e], s[(e + 1)..].Trim());
        }
        var parts = s.Split(' ');
        for (int i = 1; i <= parts.Length; i++)
        {
            var cand = string.Join(' ', parts.Take(i));
            if (cand.Length > 3 && (File.Exists(cand) || (!Path.HasExtension(cand) && File.Exists(cand + ".exe"))))
                return (File.Exists(cand) ? cand : cand + ".exe", string.Join(' ', parts.Skip(i)).Trim());
        }
        foreach (var ext in new[] { ".exe", ".cmd", ".bat", ".com" })
        {
            var x = s.IndexOf(ext + " ", StringComparison.OrdinalIgnoreCase);
            if (x < 0 && s.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) x = s.Length - ext.Length;
            if (x > 0) return (s[..(x + ext.Length)], s[(x + ext.Length)..].Trim());
        }
        return (parts[0], string.Join(' ', parts.Skip(1)).Trim());
    }

    /// <summary>
    /// Il "file bersaglio" di un comando (per Run, Uninstall ecc.), come percorso assoluto locale.
    /// Per rundll32 restituisce la DLL. Null se non determinabile con certezza.
    /// </summary>
    public static string? CommandTarget(string? cmd)
    {
        var sp = SplitCommand(cmd);
        if (sp is null) return null;
        var (exe, args) = sp.Value;
        var name = Path.GetFileName(exe).ToLowerInvariant();
        if (name is "rundll32.exe" or "rundll32")
        {
            var a = args.Trim();
            string dll;
            if (a.StartsWith('"')) { var e = a.IndexOf('"', 1); if (e < 0) return null; dll = a[1..e]; }
            else { var c = a.IndexOf(','); dll = (c > 0 ? a[..c] : a.Split(' ')[0]).Trim(); }
            if (!dll.Contains('\\')) return null;
            return CleanPath(dll);
        }
        if (!exe.Contains('\\'))
        {
            var r = Resolve(exe);
            return r is null ? null : CleanPath(r);
        }
        return CleanPath(exe);
    }

    // ---------------- cartelle protette ----------------

    static HashSet<string>? _protected;
    /// <summary>Cartelle che non devono MAI essere eliminate in blocco (radici e cartelle di sistema).</summary>
    public static HashSet<string> Protected
    {
        get
        {
            if (_protected is not null) return _protected;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(string? p) { if (!string.IsNullOrWhiteSpace(p)) set.Add(p.TrimEnd('\\')); }
            foreach (Environment.SpecialFolder f in Enum.GetValues<Environment.SpecialFolder>())
            {
                try { Add(Environment.GetFolderPath(f)); } catch { }
            }
            var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var ra = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Add(Path.Combine(la, "Programs")); Add(Path.Combine(la, "Temp")); Add(Path.Combine(la, "Packages"));
            Add(Path.Combine(la, "Microsoft")); Add(Path.Combine(ra, "Microsoft")); Add(Path.Combine(pd, "Microsoft"));
            Add(Path.Combine(la, "Programs", "Common")); Add(Path.Combine(prof, "AppData")); Add(Path.Combine(prof, "AppData", "LocalLow"));
            Add(Path.Combine(prof, "Downloads")); Add(Path.Combine(prof, ".config"));
            Add(Path.GetDirectoryName(prof)); // C:\Users
            foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles") })
            {
                if (pf is null) continue;
                Add(pf); Add(Path.Combine(pf, "Common Files")); Add(Path.Combine(pf, "WindowsApps")); Add(Path.Combine(pf, "Microsoft"));
                Add(Path.Combine(pf, "Windows Defender")); Add(Path.Combine(pf, "Windows NT")); Add(Path.Combine(pf, "Common Files", "microsoft shared"));
                Add(Path.Combine(pf, "dotnet")); Add(Path.Combine(pf, "Internet Explorer"));
            }
            foreach (var d in DriveInfo.GetDrives()) Add(d.Name);
            Add(Path.Combine(Path.GetPathRoot(Windir) ?? "C:\\", "ProgramData"));
            _protected = set;
            return set;
        }
    }

    /// <summary>True se eliminare questa cartella/file sarebbe pericoloso (radici, cartelle di sistema, o contiene una di esse).</summary>
    public static bool IsProtectedFsPath(string path)
    {
        path = path.TrimEnd('\\');
        if (path.Length <= 3) return true;
        if (UnderWindows(path)) return true;
        if (Protected.Contains(path)) return true;
        // non eliminare mai una cartella che CONTIENE una cartella protetta
        foreach (var p in Protected) if (IsUnder(p, path)) return true;
        // profondità minima: C:\X\Y (salvo C:\NomeApp sul disco con match esatto, gestito dal chiamante)
        return path.Count(ch => ch == '\\') < 1;
    }

    // ---------------- dimensione cartelle ----------------

    /// <summary>Somma le dimensioni dei file; si ferma dopo maxFiles o alla scadenza (restituisce quanto contato, partial=true).</summary>
    public static long FolderSize(string dir, int maxFiles, TimeSpan budget, out bool partial)
    {
        partial = false;
        long total = 0; int n = 0;
        var sw = Stopwatch.StartNew();
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", opts))
            {
                try { total += f.Length; } catch { }
                if (++n >= maxFiles || (n % 200 == 0 && sw.Elapsed > budget)) { partial = true; break; }
            }
        }
        catch { partial = true; }
        return total;
    }
}
