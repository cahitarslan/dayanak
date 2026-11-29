using System.ClientModel;
using System.Runtime.CompilerServices;
using OpenAI.Chat;
using OpenAI.Embeddings;
using Dayanak.Options;

namespace Dayanak.Llm;

/// <summary>OpenAI through the official SDK, with the company's own API key.</summary>
public sealed class OpenAIChatProvider(ChatClient client, string model, int maxTokens) : IChatProvider
{
    public ChatProviderKind Kind => ChatProviderKind.OpenAI;
    public string Model => model;

    public async IAsyncEnumerable<ChatUpdate> StreamAsync(string system, string user, [EnumeratorCancellation] CancellationToken ct)
    {
        ChatMessage[] messages = [new SystemChatMessage(system), new UserChatMessage(user)];
        var options = new ChatCompletionOptions { MaxOutputTokenCount = maxTokens };
        long? input = null, output = null;

        var updates = client.CompleteChatStreamingAsync(messages, options, ct).GetAsyncEnumerator(ct);
        await using (updates)
        {
            while (true)
            {
                StreamingChatCompletionUpdate update;
                try
                {
                    if (!await updates.MoveNextAsync()) break;
                    update = updates.Current;
                }
                catch (ClientResultException ex)
                {
                    throw new ChatProviderException($"OpenAI API error: {ex.Message}", ex);
                }
                foreach (var part in update.ContentUpdate)
                    if (!string.IsNullOrEmpty(part.Text)) yield return new ChatUpdate(part.Text);
                if (update.Usage is { } usage) (input, output) = (usage.InputTokenCount, usage.OutputTokenCount);
            }
        }
        yield return new ChatUpdate(null, input, output);
    }
}

public sealed class OpenAIEmbedder(EmbeddingClient client, string model) : IEmbedder
{
    public string Model => $"openai/{model}";

    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        var result = await client.GenerateEmbeddingsAsync(texts, cancellationToken: ct);
        return result.Value.OrderBy(e => e.Index).Select(e => e.ToFloats().ToArray()).ToList();
    }
}
