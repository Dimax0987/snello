using Snello.Core;

namespace Snello.Cli;

/// <summary>
/// Comandi da riga di comando per la pulizia:
///   scan [gruppo|id]           analizza tutte le voci (o quelle filtrate)
///   plan &lt;id&gt;                  mostra cosa verrebbe eliminato/eseguito, senza toccare nulla
///   clean &lt;id&gt; [--yes]        pulisce una voce (chiede conferma senza --yes)
/// </summary>
public static class CleanerCli
{
    public static int Run(string[] args)
    {
        var a = args.SkipWhile(x => x.Equals("cleaner", StringComparison.OrdinalIgnoreCase) || x.Equals("cleanup", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (a.Length == 0) return Usage();
        try
        {
            switch (a[0].ToLowerInvariant())
            {
                case "scan": return Scan(a.Skip(1).FirstOrDefault());
                case "plan": return a.Length >= 2 ? Plan(a[1]) : Usage();
                case "clean": return a.Length >= 2 ? Clean(a[1], a.Any(x => x is "--yes" or "-y")) : Usage();
                default: return Usage();
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Errore: " + ex.Message);
            return 1;
        }
    }

    static int Usage()
    {
        Console.WriteLine("Uso:");
        Console.WriteLine("  scan [gruppo|id]        analizza le voci di pulizia");
        Console.WriteLine("  plan <id>               mostra cartelle/comandi, senza modificare nulla");
        Console.WriteLine("  clean <id> [--yes]      pulisce la voce indicata");
        return 2;
    }

    static string Size(long b) => b < 0 ? "?" : Sys.FormatSize(b);

    static int Scan(string? filter)
    {
        var items = Cleaner.Items.Where(i => filter == null
            || i.Group.Equals(filter, StringComparison.OrdinalIgnoreCase)
            || i.Id.StartsWith(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        Console.WriteLine($"{"ID",-28} {"GRUPPO",-17} {"DISP",-4} {"DIMENSIONE",11} {"FILE",8}  DEF RISCHIO  ADMIN  NOTA");
        long total = 0;
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        foreach (var i in items)
        {
            var s = Cleaner.Scan(i, cts.Token);
            if (s.Available && s.Bytes > 0) total += s.Bytes;
            Console.WriteLine($"{i.Id,-28} {i.Group,-17} {(s.Available ? "si" : "no"),-4} {Size(s.Bytes),11} {s.Files,8}  {(i.DefaultSelected ? "x" : " "),-3} {i.Risk,-8} {(i.NeedsAdmin ? "si" : ""),-6} {s.Note}");
        }
        Console.WriteLine($"Totale stimato: {Sys.FormatSize(total)}");
        return 0;
    }

    static int Plan(string id)
    {
        var item = Cleaner.Find(id);
        if (item == null) { Console.Error.WriteLine($"Voce '{id}' non trovata."); return 3; }
        Console.WriteLine($"{item.Title} [{item.Id}]  rischio={item.Risk} admin={item.NeedsAdmin}");
        Console.WriteLine(item.Description);
        if (item.Warning != null) Console.WriteLine("ATTENZIONE: " + item.Warning);
        Console.WriteLine(Cleaner.Plan(item));
        return 0;
    }

    static int Clean(string id, bool yes)
    {
        var item = Cleaner.Find(id);
        if (item == null) { Console.Error.WriteLine($"Voce '{id}' non trovata."); return 3; }
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

        var s = Cleaner.Scan(item, cts.Token);
        Console.WriteLine($"{item.Title}: {Size(s.Bytes)} in {s.Files} file. {s.Note}");
        if (!s.Available) { Console.WriteLine("Voce non disponibile su questo PC."); return 0; }
        if (item.Warning != null) Console.WriteLine("ATTENZIONE: " + item.Warning);
        if (!yes)
        {
            if (Console.IsInputRedirected) { Console.Error.WriteLine("Aggiungi --yes per confermare."); return 4; }
            Console.Write("Procedere? [s/N] ");
            var k = Console.ReadLine()?.Trim().ToLowerInvariant();
            if (k is not ("s" or "si" or "sì" or "y" or "yes")) { Console.WriteLine("Annullato."); return 0; }
        }
        var r = Cleaner.Clean(item, cts.Token);
        Console.WriteLine($"Liberati {Sys.FormatSize(Math.Max(0, r.FreedBytes))}, eliminati {r.Deleted}, saltati {r.Skipped}.");
        if (r.Error != null) { Console.WriteLine("Errore: " + r.Error); return 1; }
        return 0;
    }
}
