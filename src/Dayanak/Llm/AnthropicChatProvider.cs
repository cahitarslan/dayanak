using System.Runtime.CompilerServices;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Dayanak.Options;

namespace Dayanak.Llm;

/// <summary>Claude through the official SDK, with the company's own API key. The SDK retries 429/5xx itself.</summary>
public sealed class AnthropicChatProvider(AnthropicClient client, string model, int maxTokens) : IChatProvider
{
    public ChatProviderKind Kind => ChatProviderKind.Anthropic;
    public string Model => model;

    public async IAsyncEnumerable<ChatUpdate> StreamAsync(string system, string user, [EnumeratorCancellation] CancellationToken ct)
    {
        var parameters = new MessageCreateParams
        {
            Model = model,
            MaxTokens = maxTokens,
            System = system,
            // Answering from given passages is reading, not reasoning: low effort keeps time-to-first-token short.
            OutputConfig = new OutputConfig { Effort = Effort.Low },
            Messages = [new UserMessageParam { Content = user }],
        };

        long? input = null, output = null;
        var stream = client.Messages.CreateStreaming(parameters, cancellationToken: ct);
        await using var events = stream.GetAsyncEnumerator(ct);
        while (true)
        {
            RawMessageStreamEvent e;
            try
            {
                if (!await events.MoveNextAsync()) break;
                e = events.Current;
            }
            catch (AnthropicApiException ex)
            {
                throw new ChatProviderException($"Claude API error: {ex.Message}", ex);
            }

            if (e.TryPickStart(out var start)) input = start.Message.Usage.InputTokens;
            else if (e.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text)) yield return new ChatUpdate(text.Text);
            else if (e.TryPickDelta(out var messageDelta))
            {
                output = messageDelta.Usage.OutputTokens;
                if (messageDelta.Delta.StopReason == StopReason.Refusal)
                    throw new ChatProviderException("Claude declined to answer this question.");
            }
        }
        yield return new ChatUpdate(null, input, output);
    }
}
