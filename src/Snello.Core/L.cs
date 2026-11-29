using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace Snello.Core;

/// <summary>
/// Traduzioni in stile gettext: il testo italiano è la chiave, l'inglese sta in i18n/en.json (risorsa incorporata).
/// Se manca una traduzione si mostra l'italiano.
/// </summary>
public static class L
{
    static Dictionary<string, string> _en = new();
    static HashSet<string> _enValues = new();

    /// <summary>true = interfaccia in inglese.</summary>
    public static bool English { get; private set; }

    /// <summary>Lingua scelta: "auto" | "it" | "en".</summary>
    public static string Choice { get; private set; } = "auto";

    /// <summary>Testi italiani arrivati a T/F senza traduzione (solo in inglese), per il controllo i18n.</summary>
    public static ConcurrentDictionary<string, byte> Missing { get; } = new();

    static L()
    {
        try
        {
            using var s = typeof(L).Assembly.GetManifestResourceStream("Snello.Core.i18n.en.json");
            if (s is not null) _en = JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? new();
        }
        catch { }
        _enValues = new HashSet<string>(_en.Values);
        string choice = "auto";
        try { choice = AppSettings.Current.Language; } catch { }
        Set(choice);
    }

    /// <summary>Lingua del sistema (Windows) senza la scelta dell'utente: true = inglese.</summary>
    public static bool SystemIsEnglish => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "it";

    /// <summary>Imposta la lingua per questa sessione ("auto" | "it" | "en").</summary>
    public static void Set(string? choice)
    {
        Choice = choice is "it" or "en" ? choice : "auto";
        English = Choice switch { "en" => true, "it" => false, _ => SystemIsEnglish };
    }

    /// <summary>Traduce un testo italiano (la chiave è il testo esatto).</summary>
    [return: NotNullIfNotNull(nameof(it))]
    public static string? T(string? it)
    {
        if (!English || string.IsNullOrEmpty(it)) return it;
        if (_en.TryGetValue(it, out var en)) return en;
        if (!_enValues.Contains(it) && !Produced.ContainsKey(it)) Missing.TryAdd(it, 0);
        return it;
    }

    /// <summary>Testi già prodotti da F (quindi già tradotti): T li lascia come sono.</summary>
    static readonly ConcurrentDictionary<string, byte> Produced = new();

    /// <summary>Come T ma con segnaposti {0}, {1}… nella chiave.</summary>
    public static string F(string itFormat, params object?[] args)
    {
        var fmt = T(itFormat);
        string s;
        try { s = string.Format(fmt, args); }
        catch (FormatException) { s = string.Format(itFormat, args); }
        if (Produced.Count < 20_000) Produced.TryAdd(s, 0);
        return s;
    }

    /// <summary>true se il testo è stato composto da F (cioè non è una chiave).</summary>
    public static bool IsProduced(string s) => Produced.ContainsKey(s);

    /// <summary>Numero di traduzioni caricate.</summary>
    public static int Count => _en.Count;

    /// <summary>true se esiste una traduzione per il testo.</summary>
    public static bool Has(string it) => _en.ContainsKey(it);
}
