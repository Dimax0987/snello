using System.IO;
using Snello.Core;

namespace Snello;

/// <summary>
/// Controllo traduzioni: Snello.exe --i18n-check &lt;file&gt; elenca i testi italiani dei cataloghi
/// (modifiche, Defender, Windows Update, Pulizia) che non hanno una traduzione inglese in i18n/en.json.
/// </summary>
static class I18nCheck
{
    public static int Run(string outFile)
    {
        L.Set("it"); // i testi composti nel Core restano in italiano, cioè le chiavi
        var all = new List<string>();
        void Add(string? s) { if (!string.IsNullOrWhiteSpace(s) && s.Any(char.IsLetter)) all.Add(s); }

        foreach (var t in Catalog.All) { Add(t.Group); Add(t.Title); Add(t.Description); Add(t.Warning); }
        foreach (var s in Defender.Settings)
        {
            Add(s.Group); Add(s.Title); Add(s.Description); Add(s.Warning); Add(s.Unit);
            foreach (var o in s.Options) Add(o.Label);
        }
        foreach (var p in Defender.ProfileNames) { Add(p); Add(Defender.ProfileDescription(p)); }
        Add(Defender.TamperHelp);
        foreach (var s in WindowsUpdate.Services) Add(s.Desc);
        foreach (var st in Enum.GetValues<WuState>()) Add(WindowsUpdate.StateText(st));
        for (int i = 0; i <= 4; i++) Add(ServiceAction.StartName(i));
        foreach (var c in Cleaner.Items) { Add(c.Group); Add(c.Title); Add(c.Description); Add(c.Warning); }

        all = all.Where(s => !L.IsProduced(s)).ToList(); // testi composti da L.F: le chiavi sono i modelli
        var missing = all.Distinct().Where(s => !L.Has(s)).ToList();
        var lines = new List<string> { $"stringhe controllate: {all.Distinct().Count()} · traduzioni caricate: {L.Count} · mancanti: {missing.Count}" };
        lines.AddRange(missing);
        File.WriteAllLines(outFile, lines);
        // elenco completo (per generare/aggiornare en.json)
        File.WriteAllLines(Path.ChangeExtension(outFile, ".all.txt"), all.Distinct());
        return missing.Count == 0 ? 0 : 1;
    }
}
