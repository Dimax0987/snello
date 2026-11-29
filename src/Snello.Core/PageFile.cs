using Microsoft.Win32;

namespace Snello.Core;

/// <summary>Dimensione del file di paging (memoria virtuale) sul disco di sistema. Le modifiche valgono dal riavvio.</summary>
public static class PageFile
{
    const string Key = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";

    public sealed record State(bool Automatic, int? MinMb, int? MaxMb, string Raw, long CurrentFileBytes);

    public static State Get()
    {
        using var k = Registry.LocalMachine.OpenSubKey(Key);
        var v = k?.GetValue("PagingFiles") as string[] ?? [];
        var raw = string.Join(" | ", v);
        var file = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "pagefile.sys");
        long size = 0;
        try { size = new FileInfo(file).Length; } catch { }
        if (v.Length == 0 || v.Any(s => s.StartsWith("?:", StringComparison.Ordinal)))
            return new(true, null, null, raw, size);
        var parts = v[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int? min = parts.Length > 1 && int.TryParse(parts[1], out var a) ? a : null;
        int? max = parts.Length > 2 && int.TryParse(parts[2], out var b) ? b : null;
        // "0 0" = gestito dal sistema per quel disco
        return new(min is 0 or null && max is 0 or null, min, max, raw, size);
    }

    /// <summary>Dimensione fissa (minimo = massimo) in MB sul disco di sistema.</summary>
    public static void SetFixed(int mb)
    {
        if (mb < 256 || mb > 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(mb), "Dimensione non valida (minimo 256 MB).");
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
        Write([$"{drive}\\pagefile.sys {mb} {mb}"]);
        Log.Info($"File di paging fisso a {mb} MB (dal prossimo riavvio)");
    }

    /// <summary>Torna alla gestione automatica di Windows.</summary>
    public static void SetAutomatic()
    {
        Write([@"?:\pagefile.sys"]);
        Log.Info("File di paging gestito da Windows (dal prossimo riavvio)");
    }

    static void Write(string[] value)
    {
        using var k = Registry.LocalMachine.OpenSubKey(Key, true) ?? throw new InvalidOperationException("Chiave Memory Management non trovata");
        k.SetValue("PagingFiles", value, RegistryValueKind.MultiString);
    }
}
