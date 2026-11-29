using System.Globalization;
using System.Text;

namespace Dayanak.Eval;

public static class Report
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>List prices in USD per million tokens (input, output). Local models cost electricity, not tokens.</summary>
    private static readonly Dictionary<string, (decimal In, decimal Out)> Prices = new(StringComparer.Ordinal)
    {
        ["claude-opus-5-5"] = (4.00m, 20.00m),
        ["claude-sonnet-5-5"] = (2.00m, 10.00m),
        ["claude-haiku-5-5"] = (0.10m, 0.50m),
    };

    public static string Build(IReadOnlyList<Question> questions, IReadOnlyList<Run> runs, IReadOnlyDictionary<string, string> titles, double? recall)
    {
        var byId = questions.ToDictionary(q => q.Id);
        var sb = new StringBuilder();
        sb.AppendLine("# Dayanak eval report").AppendLine();
        sb.AppendLine($"{questions.Count(q => !q.Trap)} answerable questions, {questions.Count(q => q.Trap)} trap questions (answer not in the documents).");
        if (recall is { } r) sb.AppendLine($"Retrieval: the passage holding the answer is in the top results for {r.ToString("P0", Inv)} of answerable questions.");
        sb.AppendLine();
        sb.AppendLine("| Provider | Model | Correct | Declined | Wrong | Traps caught | Cites right doc | First token p50 / p90 | Total p50 / p90 | Cost per 100 questions |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");

        foreach (var group in runs.GroupBy(x => (x.Provider, x.Model)))
        {
            var graded = group.Select(x => (Run: x, Q: byId[x.QuestionId], V: Scoring.Grade(byId[x.QuestionId], x))).ToList();
            var answerable = graded.Where(g => !g.Q.Trap).ToList();
            var traps = graded.Where(g => g.Q.Trap).ToList();
            var correct = answerable.Where(g => g.V == Verdict.Correct).ToList();
            var cites = correct.Count(g => titles.TryGetValue(g.Q.Doc!, out var t) && Scoring.CitesExpectedDocument(g.Run, t));
            var ok = group.Where(x => x.Error is null).ToList();
            var cost = CostPer100(group.Key.Model, ok);

            sb.AppendLine(Inv, $"| {group.Key.Provider} | {group.Key.Model} | {Pct(correct.Count, answerable.Count)} | {Pct(answerable.Count(g => g.V == Verdict.Declined), answerable.Count)} | " +
                $"{Pct(answerable.Count(g => g.V == Verdict.Wrong), answerable.Count)} | {Pct(traps.Count(g => g.V == Verdict.TrapCaught), traps.Count)} | {Pct(cites, correct.Count)} | " +
                $"{Sec(ok.Select(x => x.FirstTokenMs), 0.5)} / {Sec(ok.Select(x => x.FirstTokenMs), 0.9)} | {Sec(ok.Select(x => x.TotalMs), 0.5)} / {Sec(ok.Select(x => x.TotalMs), 0.9)} | {cost} |");
        }

        sb.AppendLine().AppendLine("## Answers graded wrong, declined, missed or failed").AppendLine();
        sb.AppendLine("Grading is string matching, so read these: some may be correct answers worded differently.").AppendLine();
        foreach (var x in runs.OrderBy(x => x.Provider).ThenBy(x => x.QuestionId))
        {
            var q = byId[x.QuestionId];
            var v = Scoring.Grade(q, x);
            if (v is Verdict.Correct or Verdict.TrapCaught) continue;
            sb.AppendLine($"- **{x.Provider} · {q.Id} · {v}** — {q.Q}  ");
            sb.AppendLine($"  {(x.Error ?? x.Answer).ReplaceLineEndings(" ")}");
        }
        return sb.ToString();
    }

    private static string CostPer100(string model, IReadOnlyList<Run> runs)
    {
        if (runs.Count == 0) return "—";
        if (!Prices.TryGetValue(model, out var p)) return model.Contains(':', StringComparison.Ordinal) ? "0 (local)" : "—";
        var total = runs.Sum(x => (x.InputTokens ?? 0) * p.In + (x.OutputTokens ?? 0) * p.Out) / 1_000_000m;
        return "$" + (total / runs.Count * 100).ToString("F2", Inv);
    }

    private static string Pct(int n, int of) => of == 0 ? "—" : $"{(double)n / of:P0}".Replace(" ", "", StringComparison.Ordinal);

    private static string Sec(IEnumerable<long> ms, double quantile)
    {
        var sorted = ms.Order().ToArray();
        if (sorted.Length == 0) return "—";
        var value = sorted[(int)Math.Clamp(Math.Ceiling(quantile * sorted.Length) - 1, 0, sorted.Length - 1)];
        return (value / 1000.0).ToString("F1", Inv) + " s";
    }
}
