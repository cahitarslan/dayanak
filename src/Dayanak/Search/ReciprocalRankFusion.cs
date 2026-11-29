namespace Dayanak.Search;

/// <summary>
/// Merges ranked lists without having to make their scores comparable (ts_rank and cosine distance are not).
/// Each item scores sum(1 / (k + rank)); k = 60 is the value from the original paper (Cormack et al., 2009).
/// </summary>
public static class ReciprocalRankFusion
{
    public const int K = 60;

    public static IReadOnlyList<T> Fuse<T>(IEnumerable<IReadOnlyList<T>> rankings, int take) where T : notnull
    {
        var scores = new Dictionary<T, double>();
        var firstSeen = new Dictionary<T, int>();
        var order = 0;
        foreach (var ranking in rankings)
        {
            for (var rank = 0; rank < ranking.Count; rank++)
            {
                var item = ranking[rank];
                scores[item] = scores.GetValueOrDefault(item) + 1.0 / (K + rank + 1);
                firstSeen.TryAdd(item, order++);
            }
        }
        return scores
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => firstSeen[kv.Key]) // deterministic order for ties
            .Take(take)
            .Select(kv => kv.Key)
            .ToList();
    }
}
