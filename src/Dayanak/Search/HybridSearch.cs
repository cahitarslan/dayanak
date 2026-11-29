using System.Diagnostics;
using Microsoft.Extensions.Options;
using Dayanak.Llm;
using Dayanak.Options;
using Dayanak.Storage;

namespace Dayanak.Search;

public sealed record SearchResult(IReadOnlyList<Passage> Passages, bool UsedVectors, long ElapsedMs);

/// <summary>
/// Keyword search finds exact terms (article numbers, product codes, "14 gün"); vector search finds the same
/// meaning in other words ("tatil" for "yıllık izin"). Fusing both is more robust than either alone.
/// If the embedding model is down, search degrades to keyword-only instead of failing the question.
/// </summary>
public sealed class HybridSearch(DocumentStore store, IOptions<DayanakOptions> options, ILogger<HybridSearch> log, IEmbedder? embedder = null)
{
    public async Task<SearchResult> SearchAsync(string question, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var o = options.Value.Retrieval;
        var rankings = new List<IReadOnlyList<long>>(2);

        if (TurkishText.OrQuery(question) is { } tsQuery)
            rankings.Add(await store.KeywordSearchAsync(tsQuery, o.CandidatesPerLeg, ct));

        var usedVectors = false;
        if (embedder is not null)
        {
            try
            {
                var vector = (await embedder.EmbedAsync([question], ct))[0];
                rankings.Add(await store.VectorSearchAsync(vector, embedder.Model, o.CandidatesPerLeg, ct));
                usedVectors = true;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                log.LogWarning(ex, "Embedding model {Model} unavailable, falling back to keyword search", embedder.Model);
            }
        }

        var ids = ReciprocalRankFusion.Fuse(rankings, o.TopK);
        var passages = await store.GetPassagesAsync(ids, ct);
        return new SearchResult(passages, usedVectors, sw.ElapsedMilliseconds);
    }
}
