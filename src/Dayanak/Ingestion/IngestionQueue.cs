using System.Threading.Channels;

namespace Dayanak.Ingestion;

/// <summary>
/// In-process queue of documents to index. Upload returns at once; parsing and embedding run in the background
/// because a CPU-only embedding model can take minutes on a long PDF. The database is the source of truth:
/// a restart re-queues anything still pending, so an in-memory channel loses nothing.
/// </summary>
public sealed class IngestionQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });

    public ValueTask EnqueueAsync(Guid documentId, CancellationToken ct) => _channel.Writer.WriteAsync(documentId, ct);
    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}
