using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Snello.Core;

/// <summary>Ricava il file eseguibile da una riga di comando e ne legge editore e descrizione.</summary>
internal static class StartupFileInfo
{
    static readonly string[] ExeExts = [".exe", ".com", ".bat", ".cmd"];

    /// <summary>Estrae il percorso del programma da una riga di comando (virgolette, spazi, variabili, rundll32...).</summary>
    public static string? ResolvePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var s = Environment.ExpandEnvironmentVariables(command.Trim());

        string first, rest;
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            if (end < 0) { first = s[1..]; rest = ""; }
            else { first = s[1..end]; rest = s[(end + 1)..].TrimStart(); }
        }
        else
        {
            // Come CreateProcess: prova prefissi sempre più lunghi fino agli spazi ("C:\Program Files\x y\a.exe arg").
            first = null!; rest = "";
            int idx = 0;
            while (true)
            {
                var sp = s.IndexOf(' ', idx);
                var cand = sp < 0 ? s : s[..sp];
                if (FindExisting(cand) is not null) { first = cand; rest = sp < 0 ? "" : s[(sp + 1)..].TrimStart(); break; }
                if (sp < 0) break;
                idx = sp + 1;
            }
            if (first is null)
            {
                var sp = s.IndexOf(' ');
                first = sp < 0 ? s : s[..sp];
                rest = sp < 0 ? "" : s[(sp + 1)..].TrimStart();
            }
        }

        var exe = FindExisting(first) ?? first;
        var exeName = Path.GetFileName(exe).ToLowerInvariant();

        // rundll32 "C:\x\y.dll",Entry  -> la DLL è il vero programma
        if ((exeName == "rundll32.exe" || exeName == "rundll32") && rest.Length > 0)
        {
            string dll;
            if (rest.StartsWith('"'))
            {
                var end = rest.IndexOf('"', 1);
                dll = end < 0 ? rest[1..] : rest[1..end];
            }
            else
            {
                var stop = rest.IndexOfAny([',', ' ']);
                dll = stop < 0 ? rest : rest[..stop];
            }
            dll = dll.Trim().TrimEnd(',');
            if (dll.Length > 0)
            {
                var found = FindExisting(dll, ".dll");
                if (found is not null) return LongPath(found);
            }
        }
        return File.Exists(exe) ? LongPath(exe) : exe;
    }

    /// <summary>Restituisce il percorso completo se il file esiste (cerca anche in System32, Windows e PATH, aggiunge .exe).</summary>
    static string? FindExisting(string p, string defaultExt = ".exe")
    {
        p = p.Trim().Trim('"');
        if (p.Length == 0 || p.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
        try
        {
            var hasExt = Path.HasExtension(p);
            IEnumerable<string> Variants(string basePath)
            {
                yield return basePath;
                if (!hasExt || !ExeExts.Contains(Path.GetExtension(basePath).ToLowerInvariant()))
                {
                    yield return basePath + defaultExt;
                    if (defaultExt != ".exe") yield return basePath + ".exe";
                }
            }
            if (Path.IsPathRooted(p))
            {
                foreach (var v in Variants(p)) if (File.Exists(v)) return Path.GetFullPath(v);
                return null;
            }
            if (p.Contains('\\') || p.Contains('/')) return null;
            var dirs = new List<string> { Sys.System32, Sys.Windir, Path.Combine(Sys.Windir, "SysWOW64") };
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries));
            foreach (var d in dirs)
                foreach (var v in Variants(p))
                {
                    try { var f = Path.Combine(Environment.ExpandEnvironmentVariables(d.Trim()), v); if (File.Exists(f)) return Path.GetFullPath(f); }
                    catch { }
                }
        }
        catch { }
        return null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetLongPathNameW(string shortPath, StringBuilder longPath, uint bufSize);

    /// <summary>Converte i nomi brevi 8.3 (C:\PROGRA~2\...) nel nome lungo.</summary>
    static string LongPath(string p)
    {
        if (!p.Contains('~')) return p;
        var sb = new StringBuilder(1024);
        var n = GetLongPathNameW(p, sb, (uint)sb.Capacity);
        return n > 0 && n < sb.Capacity ? sb.ToString() : p;
    }

    /// <summary>Editore, descrizione e se è un file Microsoft (informazioni di versione, poi firma digitale).</summary>
    public static (string? Publisher, string? Description, bool IsMicrosoft) ReadVersion(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return (null, null, false);
        string? company = null, desc = null;
        try
        {
            var vi = FileVersionInfo.GetVersionInfo(path);
            company = Clean(vi.CompanyName);
            desc = Clean(vi.FileDescription);
        }
        catch { }
        // "Windows (R) Win 7 DDK provider" è il testo di esempio del kit driver: non dice chi ha fatto il file.
        if (company is not null && company.StartsWith("Windows (R) Win", StringComparison.OrdinalIgnoreCase)) company = null;
        string? signer = null;
        if (company is null || !IsMicrosoftName(company)) signer = SignerName(path);
        var pub = company ?? signer;
        return (pub, desc, IsMicrosoftName(company) || IsMicrosoftName(signer));
    }

    static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Nome dell'azienda dal certificato Authenticode incorporato (O=..., altrimenti CN=...).</summary>
    static string? SignerName(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            var o = cert.GetNameInfo(X509NameType.SimpleName, false);
            // I driver di terze parti certificati WHQL sono firmati da Microsoft ma non sono di Microsoft.
            if (o.Contains("Hardware Compatibility Publisher", StringComparison.OrdinalIgnoreCase)) return null;
            foreach (var part in cert.Subject.Split(','))
            {
                var t = part.Trim();
                if (t.StartsWith("O=", StringComparison.OrdinalIgnoreCase)) return t[2..].Trim('"', ' ');
            }
            return Clean(o);
        }
        catch { return null; }
    }

    public static bool IsMicrosoftName(string? s) =>
        s is not null && s.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);

    // ---------- collegamenti .lnk ----------

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class CShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
    }

    /// <summary>Legge destinazione e argomenti di un collegamento. Null se non è leggibile.</summary>
    public static (string Target, string Args)? ReadShortcut(string lnkPath)
    {
        object? obj = null;
        try
        {
            obj = new CShellLink();
            ((IPersistFile)obj).Load(lnkPath, 0);
            var link = (IShellLinkW)obj;
            var t = new StringBuilder(1024);
            link.GetPath(t, t.Capacity, IntPtr.Zero, 0x4 /* SLGP_RAWPATH */);
            var a = new StringBuilder(4096);
            link.GetArguments(a, a.Capacity);
            var target = Environment.ExpandEnvironmentVariables(t.ToString());
            return (target, a.ToString());
        }
        catch { return null; }
        finally { if (obj is not null) try { Marshal.FinalReleaseComObject(obj); } catch { } }
    }
}
