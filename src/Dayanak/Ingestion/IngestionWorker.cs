using System.Diagnostics;
using Microsoft.Extensions.Options;
using Dayanak.Llm;
using Dayanak.Options;
using Dayanak.Storage;

namespace Dayanak.Ingestion;

/// <summary>Parses, chunks, embeds and stores one document at a time. One at a time keeps a small server responsive.</summary>
public sealed class IngestionWorker(
    IngestionQueue queue, DocumentStore store, IOptions<DayanakOptions> options,
    Telemetry telemetry, ILogger<IngestionWorker> log, IEmbedder? embedder = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await SeedAsync(ct);
        foreach (var id in await store.UnfinishedAsync(ct)) await queue.EnqueueAsync(id, ct);

        await foreach (var id in queue.ReadAllAsync(ct))
        {
            try { await IndexAsync(id, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                // Parsing errors are the uploader's to fix; anything else is logged with the stack trace for us.
                var message = ex is InvalidDataException ? ex.Message : $"Indexing failed: {ex.Message}";
                log.LogError(ex, "Indexing document {DocumentId} failed", id);
                await store.SetStatusAsync(id, DocumentStatus.Failed, message, CancellationToken.None);
            }
        }
    }

    /// <summary>Loads the seed folder into an empty library; files are queued like normal uploads.</summary>
    private async Task SeedAsync(CancellationToken ct)
    {
        var dir = options.Value.SeedDirectory;
        if (dir.Length == 0 || !Directory.Exists(dir) || (await store.ListAsync(ct)).Count > 0) return;
        foreach (var path in Directory.EnumerateFiles(dir).Order(StringComparer.Ordinal))
        {
            var content = await File.ReadAllBytesAsync(path, ct);
            var name = Path.GetFileName(path);
            if (DocumentParser.Detect(name, content.AsSpan(0, Math.Min(content.Length, 512))) is not { } kind) continue;
            var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content));
            await store.AddAsync(name, Path.GetFileNameWithoutExtension(name), DocumentParser.ContentType(kind), content, sha, ct);
            log.LogInformation("Seeded {FileName}", name);
        }
    }

    internal async Task IndexAsync(Guid id, CancellationToken ct)
    {
        var doc = await store.GetAsync(id, ct);
        if (doc is null) return; // deleted while queued
        var content = await store.GetContentAsync(id, ct) ?? throw new InvalidOperationException("Document content missing.");
        var kind = DocumentParser.Detect(doc.FileName, content.AsSpan(0, Math.Min(content.Length, 512)))
                   ?? throw new InvalidDataException("Unsupported file type.");

        using var activity = Telemetry.Source.StartActivity("ingest");
        activity?.SetTag("document.id", id);
        var sw = Stopwatch.StartNew();
        await store.SetStatusAsync(id, DocumentStatus.Processing, null, ct);

        var o = options.Value;
        var blocks = DocumentParser.Parse(kind, content);
        var chunks = Chunker.Split(blocks, o.Retrieval.ChunkTargetChars, o.Retrieval.ChunkMaxChars);

        List<float[]>? vectors = null;
        if (embedder is not null)
        {
            vectors = new List<float[]>(chunks.Count);
            foreach (var batch in chunks.Chunk(o.Embeddings.BatchSize))
                // Same text the keyword index sees: heading + passage.
                vectors.AddRange(await embedder.EmbedAsync(batch.Select(c => $"{c.Heading}\n{c.Text}".Trim()).ToList(), ct));
        }

        // A document that opens with a heading is titled by it ("Personel Yönetmeliği", not "personel-yonetmeligi").
        var title = blocks[0] is { IsHeading: true, Text.Length: <= 200 } first ? first.Text : null;
        await store.ReplaceChunksAsync(id, title, chunks, vectors, embedder?.Model, ct);
        telemetry.DocumentsIndexed.Add(1);
        log.LogInformation("Indexed {Title}: {Chunks} passages in {Ms} ms", doc.Title, chunks.Count, sw.ElapsedMilliseconds);
    }
}
