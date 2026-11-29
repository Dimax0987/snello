using Snello.Core;

/// <summary>Comandi da riga di comando per disinstallatore e pulitore del registro (solo lettura).</summary>
public static class UninstallCli
{
    public static int Run(string[] args)
    {
        var cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        var flags = new HashSet<string>(args.Skip(1).Select(a => a.ToLowerInvariant()));
        switch (cmd)
        {
            case "list":
            {
                var apps = Uninstaller.List(includeStoreApps: !flags.Contains("--nostore"), includeSystemComponents: flags.Contains("--system"));
                foreach (var a in apps)
                    Console.WriteLine($"{(a.IsStoreApp ? "[Store]" : "[Win32]"),-8} {a.Name,-55} {a.Version,-18} {a.SizeText,10}  {a.Publisher}");
                Console.WriteLine();
                Console.WriteLine($"Totale: {apps.Count} programmi ({apps.Count(a => !a.IsStoreApp)} desktop, {apps.Count(a => a.IsStoreApp)} dallo Store).");
                return 0;
            }
            case "regscan":
            {
                var issues = RegistryCleaner.Scan();
                foreach (var g in issues.GroupBy(i => i.Category))
                {
                    Console.WriteLine($"== {g.Key} ({g.Count()}) ==");
                    foreach (var i in g)
                    {
                        Console.WriteLine($"  {i.KeyPath}{(i.ValueName is null ? "" : "  →  " + i.ValueName)}");
                        Console.WriteLine($"      {i.Description}");
                    }
                }
                Console.WriteLine();
                Console.WriteLine($"Totale: {issues.Count} voci trovate (nessuna modifica effettuata).");
                return 0;
            }
            default:
                Console.WriteLine("Uso: snello list [--nostore] [--system]   elenca i programmi installati");
                Console.WriteLine("     snello regscan                       analizza il registro (solo lettura)");
                return 1;
        }
    }
}
