using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Dayanak.Eval;

/// <summary>Talks to a running Dayanak over HTTP, exactly like the browser does. Timings include the network.</summary>
public sealed class DayanakClient(HttpClient http)
{
    public async Task<Dictionary<string, string>> DocumentTitlesAsync(CancellationToken ct)
    {
        var docs = await http.GetFromJsonAsync<JsonElement[]>("/api/documents", Json.Options, ct) ?? [];
        return docs.ToDictionary(d => Path.GetFileNameWithoutExtension(d.GetProperty("fileName").GetString()!), d => d.GetProperty("title").GetString()!);
    }

    public async Task<List<Source>> SearchAsync(string question, CancellationToken ct)
    {
        using var response = await SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Get, $"/api/search?q={Uri.EscapeDataString(question)}"), ct);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json.Options, ct);
        return body.GetProperty("sources").Deserialize<List<Source>>(Json.Options)!;
    }

    public async Task<Run> AskAsync(Question q, string provider, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        using var response = await SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Post, "/api/ask")
        {
            Content = JsonContent.Create(new { question = q.Q, provider }),
        }, ct);

        var answer = new StringBuilder();
        List<Source> sources = [];
        JsonElement? done = null;
        string? error = null, eventName = null;
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal)) { eventName = line[7..]; continue; }
            if (!line.StartsWith("data: ", StringComparison.Ordinal)) continue;
            var data = JsonDocument.Parse(line[6..]).RootElement.Clone();
            switch (eventName)
            {
                case "sources": sources = data.GetProperty("sources").Deserialize<List<Source>>(Json.Options)!; break;
                case "delta": answer.Append(data.GetProperty("text").GetString()); break;
                case "done": done = data; break;
                case "error": error = data.GetProperty("message").GetString(); break;
            }
        }

        if (done is not { } d)
            return new Run(q.Id, provider, "", answer.ToString(), sources, [], null, null, 0, sw.ElapsedMilliseconds, error ?? "stream ended without a result");
        return new Run(q.Id, provider, d.GetProperty("model").GetString()!, answer.ToString(), sources,
            d.GetProperty("cited").Deserialize<List<int>>()!, Long(d, "inputTokens"), Long(d, "outputTokens"),
            // Server-side timings: client time would include waiting out the per-IP rate limit.
            d.GetProperty("firstTokenMs").GetInt64(), d.GetProperty("totalMs").GetInt64(), error);
    }

    private static long? Long(JsonElement e, string name) => e.GetProperty(name).ValueKind == JsonValueKind.Number ? e.GetProperty(name).GetInt64() : null;

    /// <summary>The server rate-limits per IP; a long eval waits for the window instead of failing.</summary>
    private async Task<HttpResponseMessage> SendWithRetryAsync(Func<HttpRequestMessage> request, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var response = await http.SendAsync(request(), HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt == 10) return response.EnsureSuccessStatusCode();
            response.Dispose();
            Console.WriteLine("  rate limited, waiting 15 s (raise Dayanak__Limits__QuestionsPerMinutePerIp for eval runs)");
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
        }
    }
}
