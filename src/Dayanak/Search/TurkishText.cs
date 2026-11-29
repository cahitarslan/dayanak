using System.Globalization;
using System.Text;

namespace Dayanak.Search;

/// <summary>
/// Turkish-aware normalisation for keyword search, carried over from the grounded-qa-benchmark experiment.
/// Turkish is agglutinative ("izin", "izni", "iznimi", "izinlerden"), so exact word matching misses most hits.
/// Cutting every word to its first five letters is a dependency-free stemmer that performs close to a full
/// morphological analyser for Turkish retrieval (Can et al., 2008). Lower-casing uses Turkish rules (I to ı, İ to i),
/// which Postgres would get wrong under a non-Turkish locale; that is why terms are built here, not in SQL.
/// </summary>
public static class TurkishText
{
    public const int PrefixLength = 5;
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "ve", "veya", "ile", "bir", "bu", "şu", "o", "da", "de", "ki", "mi", "mı", "mu", "mü", "için", "gibi",
        "olan", "olarak", "ise", "ya", "ne", "kaç", "nasıl", "hangi", "ben", "benim", "var", "yok", "her", "çok",
        "daha", "en", "kadar", "sonra", "önce", "göre", "üzere", "dair", "ilişkin", "nedir", "midir", "mıdır",
        "neler", "nelerdir", "hakkında", "olur", "olursa", "eder", "edilir", "yapılır", "mümkün"
    };

    /// <summary>Lower-cases with Turkish rules, splits on anything that is not a letter or digit, drops stop words, stems.</summary>
    public static IEnumerable<string> Terms(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var sb = new StringBuilder();
        foreach (var ch in text.ToLower(Tr))
        {
            if (char.IsLetterOrDigit(ch)) { sb.Append(ch); continue; }
            if (Flush(sb) is { } term) yield return term;
        }
        if (Flush(sb) is { } last) yield return last;
    }

    /// <summary>Space-separated terms, stored and indexed with Postgres' 'simple' configuration.</summary>
    public static string IndexText(string text) => string.Join(' ', Terms(text));

    /// <summary>
    /// An OR query over the distinct terms ("izin | yıllı | gün"). Terms contain only letters and digits,
    /// so they cannot inject tsquery operators. Returns null when nothing searchable is left.
    /// </summary>
    public static string? OrQuery(string question)
    {
        var terms = Terms(question).Distinct(StringComparer.Ordinal).ToArray();
        return terms.Length == 0 ? null : string.Join(" | ", terms);
    }

    private static string? Flush(StringBuilder sb)
    {
        if (sb.Length == 0) return null;
        var word = sb.ToString();
        sb.Clear();
        if (word.Length < 2 && !char.IsDigit(word[0])) return null;
        if (StopWords.Contains(word)) return null;
        return word.Length > PrefixLength && !char.IsDigit(word[0]) ? word[..PrefixLength] : word;
    }
}
