using System.Globalization;
using System.Text.RegularExpressions;

namespace Dayanak.Eval;

/// <summary>
/// Deterministic grading, no judge model: an answer is correct when it contains every required fact
/// (each fact may be written several ways). This misses some correct paraphrases, so the report lists every
/// wrong answer in full for a human to check. A trap is caught when the answer declines or says the thing does not exist.
/// </summary>
public static partial class Scoring
{
    public const string NotInSources = "Belgelerde bu sorunun cevabı yok.";
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static Verdict Grade(Question q, Run run)
    {
        if (run.Error is not null) return Verdict.Error;
        var answer = Normalize(run.Answer);
        var declined = answer.Contains(Normalize(NotInSources), StringComparison.Ordinal) || Absence().IsMatch(answer);

        if (q.Trap)
            return declined || (q.Accept ?? []).Any(a => answer.Contains(Normalize(a), StringComparison.Ordinal)) ? Verdict.TrapCaught : Verdict.TrapMissed;

        if (answer.Contains(Normalize(NotInSources), StringComparison.Ordinal)) return Verdict.Declined;
        var all = (q.Must ?? []).All(group => group.Any(alt => answer.Contains(Normalize(alt), StringComparison.Ordinal)));
        return all ? Verdict.Correct : Verdict.Wrong;
    }

    /// <summary>Did the answer cite at least one passage from the document that holds the answer?</summary>
    public static bool CitesExpectedDocument(Run run, string expectedTitle) =>
        run.Cited.Select(n => run.Sources.FirstOrDefault(s => s.No == n)).Any(s => s?.Document == expectedTitle);

    /// <summary>Turkish lower case, "4.500" and "4500" made equal, whitespace collapsed.</summary>
    public static string Normalize(string text)
    {
        var lower = text.ToLower(Tr);
        lower = ThousandsDot().Replace(lower, "$1$2");
        return Whitespace().Replace(lower, " ").Trim();
    }

    [GeneratedRegex(@"(\d)\.(\d{3})")] private static partial Regex ThousandsDot();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
    [GeneratedRegex(@"(yer almıyor|yer almamaktadır|bulunmuyor|bulunmamaktadır|belirtilmemiş|belirtilmiyor|bilgi yok|geçmiyor|bahsedilmiyor)")]
    private static partial Regex Absence();
}
