using Snello.Core;

/// <summary>
/// Comandi da riga di comando per i programmi all'avvio:
///   list [--microsoft] [--servizi]   elenca le voci
///   disable &lt;id&gt; / enable &lt;id&gt;       disattiva / attiva una voce
///   delete &lt;id&gt;                      elimina una voce (con copia di sicurezza)
///   deleted                          elenca le voci eliminate
///   restore &lt;id&gt;                     ripristina una voce eliminata
/// </summary>
public static class StartupCli
{
    public static int Run(string[] args)
    {
        if (args.Length > 0 && args[0].Equals("startup", StringComparison.OrdinalIgnoreCase)) args = args[1..];
        if (args.Length == 0) return Usage();
        var cmd = args[0].ToLowerInvariant();
        var rest = args[1..];
        bool ms = rest.Any(a => a is "--microsoft" or "--ms" or "--all");
        bool svc = rest.Any(a => a is "--servizi" or "--services" or "--all");
        var id = string.Join(" ", rest.Where(a => !a.StartsWith("--")));
        try
        {
            switch (cmd)
            {
                case "list":
                    Print(StartupManager.List(ms, svc));
                    return 0;
                case "deleted":
                    Print(StartupManager.ListDeleted());
                    return 0;
                case "disable":
                case "enable":
                {
                    if (id.Length == 0) return Usage();
                    var e = Find(id);
                    if (e is null) { Console.Error.WriteLine($"Voce non trovata: {id}"); return 2; }
                    StartupManager.SetEnabled(e, cmd == "enable");
                    Console.WriteLine($"{(cmd == "enable" ? "Attivata" : "Disattivata")}: {e.Name}");
                    return 0;
                }
                case "delete":
                {
                    if (id.Length == 0) return Usage();
                    var e = Find(id);
                    if (e is null) { Console.Error.WriteLine($"Voce non trovata: {id}"); return 2; }
                    StartupManager.Delete(e);
                    Console.WriteLine($"Eliminata: {e.Name} (si può ripristinare con 'restore')");
                    return 0;
                }
                case "restore":
                    if (id.Length == 0) return Usage();
                    StartupManager.RestoreDeleted(id);
                    Console.WriteLine("Ripristinata.");
                    return 0;
                default:
                    return Usage();
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Errore: " + ex.Message);
            return 1;
        }
    }

    static StartupEntry? Find(string id)
    {
        bool svc = id.StartsWith(nameof(StartupKind.Service) + "|", StringComparison.OrdinalIgnoreCase);
        var all = StartupManager.List(includeMicrosoftTasks: true, includeServices: svc);
        return all.FirstOrDefault(x => x.Id.Equals(id, StringComparison.Ordinal))
            ?? all.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    static void Print(List<StartupEntry> list)
    {
        foreach (var g in list.GroupBy(x => x.Kind))
        {
            Console.WriteLine($"== {g.Key} ({g.Count()})");
            foreach (var e in g)
            {
                var flags = (e.IsMicrosoft ? " [Microsoft]" : "") + (e.NeedsAdmin ? " [admin]" : "") + (e.FileExists ? "" : " [file mancante]");
                Console.WriteLine($"  [{(e.Enabled ? "ATTIVO" : "DISATT.")}] {e.Id}{flags}");
                Console.WriteLine($"      {e.Name} | {e.Publisher ?? "editore sconosciuto"} | {e.FileDescription ?? "-"}");
                Console.WriteLine($"      {e.LocationText} | {e.FilePath ?? "-"}");
                Console.WriteLine($"      comando: {e.Command}");
            }
        }
        Console.WriteLine($"Totale: {list.Count} (attive {list.Count(x => x.Enabled)}, disattivate {list.Count(x => !x.Enabled)})");
    }

    static int Usage()
    {
        Console.WriteLine("""
            Uso:
              list [--microsoft] [--servizi]   elenca i programmi all'avvio
              disable <id>                     disattiva una voce
              enable <id>                      attiva una voce
              delete <id>                      elimina una voce (con copia di sicurezza)
              deleted                          elenca le voci eliminate
              restore <id>                     ripristina una voce eliminata
            """);
        return 1;
    }
}
