using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dayanak.Options;

namespace Dayanak.Llm;

/// <summary>
/// Ollama's native HTTP API (/api/chat, /api/embed). Runs on the company's own machine: no key, no data leaves.
/// The HttpClient is typed and configured in Program.cs (base address, long timeout for CPU-only servers).
/// </summary>
public sealed class OllamaClient(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<IReadOnlyList<float[]>> EmbedAsync(string model, IReadOnlyList<string> texts, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("/api/embed", new EmbedRequest(model, texts), Json, ct);
        await EnsureSuccessAsync(response, model, ct);
        var body = await response.Content.ReadFromJsonAsync<EmbedResponse>(Json, ct)
                   ?? throw new ChatProviderException("Ollama returned an empty embedding response.");
        if (body.Embeddings.Count != texts.Count)
            throw new ChatProviderException($"Ollama returned {body.Embeddings.Count} embeddings for {texts.Count} inputs.");
        return body.Embeddings;
    }

    public async IAsyncEnumerable<ChatUpdate> ChatAsync(string model, string system, string user, int maxTokens,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var request = new ChatRequest(model, [new("system", system), new("user", user)], Stream: true,
            // Low temperature: answers should repeat the documents, not be creative. num_ctx fits ~6 passages + answer.
            new ChatModelOptions(Temperature: 0.1, NumCtx: 8192, NumPredict: maxTokens));
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/chat") { Content = JsonContent.Create(request, options: Json) };
        using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
        await EnsureSuccessAsync(response, model, ct);

        // Streamed as newline-delimited JSON, one object per token batch; the last one carries the counts.
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.Length == 0) continue;
            var chunk = JsonSerializer.Deserialize<ChatChunk>(line, Json);
            if (chunk is null) continue;
            if (chunk.Error is { } error) throw new ChatProviderException($"Ollama: {error}");
            if (chunk.Message?.Content is { Length: > 0 } text) yield return new ChatUpdate(text);
            if (chunk.Done) yield return new ChatUpdate(null, chunk.PromptEvalCount, chunk.EvalCount);
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, string model, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(ct);
        throw new ChatProviderException(response.StatusCode == System.Net.HttpStatusCode.NotFound
            ? $"Ollama model '{model}' is not downloaded. Run: ollama pull {model}"
            : $"Ollama returned {(int)response.StatusCode}: {body}");
    }

    private sealed record EmbedRequest(string Model, IReadOnlyList<string> Input);
    private sealed record EmbedResponse(List<float[]> Embeddings);
    private sealed record ChatMessage(string Role, string Content);
    private sealed record ChatModelOptions(
        double Temperature,
        [property: JsonPropertyName("num_ctx")] int NumCtx,
        [property: JsonPropertyName("num_predict")] int NumPredict);
    private sealed record ChatRequest(string Model, IReadOnlyList<ChatMessage> Messages, bool Stream, ChatModelOptions Options);
    private sealed record ChatChunk(
        ChatMessage? Message, bool Done, string? Error,
        [property: JsonPropertyName("prompt_eval_count")] long? PromptEvalCount,
        [property: JsonPropertyName("eval_count")] long? EvalCount);
}

public sealed class OllamaChatProvider(OllamaClient client, string model, int maxTokens) : IChatProvider
{
    public ChatProviderKind Kind => ChatProviderKind.Ollama;
    public string Model => model;
    public IAsyncEnumerable<ChatUpdate> StreamAsync(string system, string user, CancellationToken ct) =>
        client.ChatAsync(model, system, user, maxTokens, ct);
}

public sealed class OllamaEmbedder(OllamaClient client, string model) : IEmbedder
{
    public string Model => $"ollama/{model}";
    public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct) =>
        client.EmbedAsync(model, texts, ct);
}
