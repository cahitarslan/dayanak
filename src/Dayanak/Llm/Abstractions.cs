using Dayanak.Options;

namespace Dayanak.Llm;

public interface IEmbedder
{
    /// <summary>Stored next to every vector: vectors from different models are not comparable.</summary>
    string Model { get; }
    Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct);
}

/// <summary>One streamed piece of an answer: text as it arrives, token counts at the end.</summary>
public sealed record ChatUpdate(string? Text, long? InputTokens = null, long? OutputTokens = null);

public interface IChatProvider
{
    ChatProviderKind Kind { get; }
    string Model { get; }
    IAsyncEnumerable<ChatUpdate> StreamAsync(string system, string user, CancellationToken ct);
}

/// <summary>The provider refused or failed in a way the user should see, not a bug.</summary>
public sealed class ChatProviderException(string message, Exception? inner = null) : Exception(message, inner);
