using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Snello.Core;

/// <summary>Helper interni per il registro: apertura per percorso completo ed esportazione fedele in formato .reg.</summary>
internal static class RegX
{
    public static string BackupDir => Path.Combine(Log.Dir, "RegBackups");

    static readonly (string[] names, RegistryHive hive, string full)[] Roots =
    [
        (["HKEY_LOCAL_MACHINE", "HKLM"], RegistryHive.LocalMachine, "HKEY_LOCAL_MACHINE"),
        (["HKEY_CURRENT_USER", "HKCU"], RegistryHive.CurrentUser, "HKEY_CURRENT_USER"),
        (["HKEY_CLASSES_ROOT", "HKCR"], RegistryHive.ClassesRoot, "HKEY_CLASSES_ROOT"),
        (["HKEY_USERS", "HKU"], RegistryHive.Users, "HKEY_USERS"),
    ];

    /// <summary>Normalizza "HKLM\..." in "HKEY_LOCAL_MACHINE\...".</summary>
    public static string Normalize(string full)
    {
        var s = Split(full);
        if (s is null) return full;
        return s.Value.sub.Length == 0 ? s.Value.rootName : s.Value.rootName + "\\" + s.Value.sub;
    }

    public static (RegistryHive hive, string rootName, string sub)? Split(string full)
    {
        full = full.Trim().TrimEnd('\\');
        var i = full.IndexOf('\\');
        var root = i < 0 ? full : full[..i];
        var sub = i < 0 ? "" : full[(i + 1)..];
        foreach (var r in Roots)
            if (r.names.Any(n => n.Equals(root, StringComparison.OrdinalIgnoreCase)))
                return (r.hive, r.full, sub);
        return null;
    }

    public static string Join(RegistryKey baseKey, string sub) => Normalize(baseKey.Name + (sub.Length > 0 ? "\\" + sub : ""));

    public static RegistryKey? Open(string full, bool writable = false)
    {
        var s = Split(full);
        if (s is null) return null;
        try
        {
            var b = RegistryKey.OpenBaseKey(s.Value.hive, RegistryView.Registry64);
            return s.Value.sub.Length == 0 ? b : b.OpenSubKey(s.Value.sub, writable);
        }
        catch { return null; }
    }

    public static bool KeyExists(string full) { using var k = Open(full); return k is not null; }

    public static bool ValueExists(string full, string name)
    {
        using var k = Open(full);
        return k is not null && HasValue(k, name);
    }

    public static string? GetString(RegistryKey k, string name)
    {
        try
        {
            var v = k.GetValue(name, null, RegistryValueOptions.None);
            return v switch { string s => s, string[] a => string.Join(" ", a), null => null, _ => v.ToString() };
        }
        catch { return null; }
    }

    public static int? GetInt(RegistryKey k, string name)
    {
        try
        {
            return k.GetValue(name) switch { int i => i, long l => (int)l, string s when int.TryParse(s, out var x) => x, _ => null };
        }
        catch { return null; }
    }

    /// <summary>Elimina chiave (ValueName null) o valore. Restituisce null se OK, altrimenti il messaggio d'errore.</summary>
    public static string? Delete(string keyPath, string? valueName)
    {
        try
        {
            var s = Split(keyPath) ?? throw new InvalidOperationException("percorso non valido");
            using var b = RegistryKey.OpenBaseKey(s.hive, RegistryView.Registry64);
            if (valueName is null)
            {
                var i = s.sub.LastIndexOf('\\');
                if (i < 0) throw new InvalidOperationException("rifiuto di eliminare una chiave di primo livello");
                using var parent = b.OpenSubKey(s.sub[..i], true);
                if (parent is null) return null; // già sparita
                parent.DeleteSubKeyTree(s.sub[(i + 1)..], false);
            }
            else
            {
                using var k = b.OpenSubKey(s.sub, true);
                if (k is null) return null;
                k.DeleteValue(valueName, false);
            }
            return null;
        }
        catch (UnauthorizedAccessException) { return "accesso negato (servono i diritti di amministratore)"; }
        catch (System.Security.SecurityException) { return "accesso negato (servono i diritti di amministratore)"; }
        catch (Exception ex) { return ex.Message; }
    }

    // ---------------- esportazione .reg ----------------

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    static extern int RegQueryValueExW(SafeRegistryHandle hKey, string? lpValueName, IntPtr lpReserved, out uint lpType, byte[]? lpData, ref uint lpcbData);

    /// <summary>Il valore esiste? (veloce: non elenca tutti i valori della chiave)</summary>
    public static bool HasValue(RegistryKey k, string name)
    {
        uint cb = 0;
        try { return RegQueryValueExW(k.Handle, name, IntPtr.Zero, out _, null, ref cb) is 0 or 234; }
        catch { return false; }
    }

    static bool ReadRaw(RegistryKey k, string name, out uint type, out byte[] data)
    {
        data = [];
        uint cb = 0;
        int rc = RegQueryValueExW(k.Handle, name, IntPtr.Zero, out type, null, ref cb);
        if (rc != 0 && rc != 234) return false;
        for (int tries = 0; tries < 4; tries++)
        {
            data = new byte[cb];
            rc = RegQueryValueExW(k.Handle, name, IntPtr.Zero, out type, data, ref cb);
            if (rc == 0) { if (cb != data.Length) Array.Resize(ref data, (int)cb); return true; }
            if (rc != 234) return false; // 234 = ERROR_MORE_DATA
        }
        return false;
    }

    static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    static string NameToken(string name) => name.Length == 0 ? "@" : "\"" + Esc(name) + "\"";

    static void AppendHex(StringBuilder sb, string prefix, byte[] data)
    {
        // formato regedit: righe spezzate con ",\" e indentazione di 2 spazi
        var line = new StringBuilder(prefix);
        for (int i = 0; i < data.Length; i++)
        {
            var tok = data[i].ToString("x2") + (i < data.Length - 1 ? "," : "");
            if (line.Length + tok.Length > 77 && i < data.Length)
            {
                sb.Append(line).Append("\\\r\n");
                line.Clear().Append("  ");
            }
            line.Append(tok);
        }
        sb.Append(line).Append("\r\n");
    }

    static void AppendValueLine(StringBuilder sb, RegistryKey k, string name)
    {
        if (!ReadRaw(k, name, out var type, out var data)) return;
        var head = NameToken(name) + "=";
        switch (type)
        {
            case 1 when data.Length % 2 == 0: // REG_SZ
                var s = Encoding.Unicode.GetString(data);
                var t = s.EndsWith('\0') ? s[..^1] : null;
                if (t is not null && !t.Contains('\0') && !t.Contains('\r') && !t.Contains('\n'))
                { sb.Append(head).Append('"').Append(Esc(t)).Append("\"\r\n"); return; }
                AppendHex(sb, head + "hex(1):", data); return;
            case 4 when data.Length == 4: // REG_DWORD
                sb.Append(head).Append("dword:").Append(BitConverter.ToUInt32(data, 0).ToString("x8")).Append("\r\n"); return;
            case 3: AppendHex(sb, head + "hex:", data); return;
            default: AppendHex(sb, head + $"hex({type:x}):", data); return;
        }
    }

    /// <summary>Aggiunge al file .reg una chiave (con tutte le sottochiavi se recursive).</summary>
    public static bool AppendKey(StringBuilder sb, string full, bool recursive = true)
    {
        using var k = Open(full);
        if (k is null) return false;
        AppendKeyCore(sb, k, Normalize(full), recursive);
        return true;
    }

    static void AppendKeyCore(StringBuilder sb, RegistryKey k, string full, bool recursive)
    {
        sb.Append('[').Append(full).Append("]\r\n");
        foreach (var n in k.GetValueNames().OrderBy(n => n.Length == 0 ? 0 : 1)) AppendValueLine(sb, k, n);
        sb.Append("\r\n");
        if (!recursive) return;
        foreach (var sn in k.GetSubKeyNames())
        {
            try
            {
                using var c = k.OpenSubKey(sn);
                if (c is not null) AppendKeyCore(sb, c, full + "\\" + sn, true);
            }
            catch (Exception ex) { Log.Warn($"Backup registro: impossibile leggere {full}\\{sn}: {ex.Message}"); }
        }
    }

    /// <summary>Aggiunge al file .reg un solo valore della chiave.</summary>
    public static bool AppendValue(StringBuilder sb, string full, string valueName)
    {
        using var k = Open(full);
        if (k is null || !HasValue(k, valueName)) return false;
        sb.Append('[').Append(Normalize(full)).Append("]\r\n");
        AppendValueLine(sb, k, valueName);
        sb.Append("\r\n");
        return true;
    }

    public static string NewBackupPath(string prefix)
    {
        Directory.CreateDirectory(BackupDir);
        var safe = new string(prefix.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        if (safe.Length > 40) safe = safe[..40];
        var p = Path.Combine(BackupDir, $"{safe}_{DateTime.Now:yyyyMMdd_HHmmss}.reg");
        for (int i = 2; File.Exists(p); i++) p = Path.Combine(BackupDir, $"{safe}_{DateTime.Now:yyyyMMdd_HHmmss}_{i}.reg");
        return p;
    }

    /// <summary>Scrive il file .reg (UTF-16 LE con BOM, come regedit).</summary>
    public static void WriteRegFile(string path, StringBuilder body)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "Windows Registry Editor Version 5.00\r\n\r\n" + body, new UnicodeEncoding(false, true));
    }

    /// <summary>Importa un file .reg con reg.exe. Restituisce null se OK, altrimenti l'errore.</summary>
    public static string? Import(string file)
    {
        var r = Sys.Run(Path.Combine(Sys.System32, "reg.exe"), $"import \"{file}\"", 120_000);
        if (r.Ok) return null;
        var msg = (r.Err + " " + r.Out).Trim();
        return string.IsNullOrEmpty(msg) ? $"reg import exit {r.ExitCode}" : msg;
    }
}
