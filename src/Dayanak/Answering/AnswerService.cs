using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Dayanak.Llm;
using Dayanak.Options;
using Dayanak.Search;
using Dayanak.Storage;

namespace Dayanak.Answering;

public abstract record AnswerEvent;
public sealed record SourcesEvent(IReadOnlyList<SourceView> Sources, bool HybridSearch, long SearchMs) : AnswerEvent;
public sealed record DeltaEvent(string Text) : AnswerEvent;
public sealed record DoneEvent(string Provider, string Model, IReadOnlyList<int> Cited, long? InputTokens, long? OutputTokens,
    long FirstTokenMs, long TotalMs, bool Answered) : AnswerEvent;
public sealed record ErrorEvent(string Message) : AnswerEvent;

/// <summary>What the browser gets for each source: enough to show the passage and where it came from.</summary>
public sealed record SourceView(int No, Guid DocumentId, string Document, int? Page, string? Heading, string Text);

/// <summary>Retrieve, then let the chosen model write an answer from those passages only, streamed as it is written.</summary>
public sealed class AnswerService(HybridSearch search, ChatProviders providers, CloudBudget budget, Telemetry telemetry, ILogger<AnswerService> log)
{
    public async IAsyncEnumerable<AnswerEvent> AskAsync(string question, ChatProviderKind? kind, [EnumeratorCancellation] CancellationToken ct)
    {
        var provider = kind is { } k ? providers.Find(k) : providers.Default;
        if (provider is null)
        {
            yield return new ErrorEvent($"'{kind}' bu kurulumda tanımlı değil.");
            yield break;
        }

        var cloud = provider.Kind != ChatProviderKind.Ollama;
        if (cloud && await budget.IsExhaustedAsync(ct))
        {
            telemetry.Questions.Add(1, new("provider", provider.Kind.ToString()), new("outcome", "budget_exhausted"));
            yield return new ErrorEvent("Bugün bulut modeli için ayrılan bütçe doldu. Yerel modeli seçerek deneyebilirsin.");
            yield break;
        }

        using var activity = Telemetry.Source.StartActivity("ask");
        activity?.SetTag("llm.provider", provider.Kind.ToString());
        activity?.SetTag("llm.model", provider.Model);
        var total = Stopwatch.StartNew();

        var found = await search.SearchAsync(question, ct);
        telemetry.SearchMilliseconds.Record(found.ElapsedMs);
        var sources = found.Passages.Select((p, i) => new SourceView(i + 1, p.DocumentId, p.DocumentTitle, p.Page, p.Heading, p.Text)).ToList();
        yield return new SourcesEvent(sources, found.UsedVectors, found.ElapsedMs);

        // Nothing matched at all: answering would only invite the model to guess.
        if (sources.Count == 0)
        {
            yield return new DeltaEvent(Prompts.NotInSources);
            yield return Finish(provider, [], null, null, 0, total, answered: false);
            yield break;
        }

        var answer = new StringBuilder();
        long? input = null, output = null, firstToken = null;
        string? error = null;

        var stream = provider.StreamAsync(Prompts.System, Prompts.User(question, found.Passages), ct).GetAsyncEnumerator(ct);
        await using (stream)
        {
            while (true)
            {
                ChatUpdate update;
                try
                {
                    if (!await stream.MoveNextAsync()) break;
                    update = stream.Current;
                }
                catch (Exception ex) when (ex is ChatProviderException or HttpRequestException && !ct.IsCancellationRequested)
                {
                    log.LogWarning(ex, "{Provider} failed to answer", provider.Kind);
                    error = ex is ChatProviderException ? ex.Message : $"{provider.Kind} sunucusuna ulaşılamadı.";
                    break;
                }
                if (update.Text is { } text)
                {
                    firstToken ??= total.ElapsedMilliseconds;
                    answer.Append(text);
                    yield return new DeltaEvent(text);
                }
                input = update.InputTokens ?? input;
                output = update.OutputTokens ?? output;
            }
        }

        // Charged even when the stream failed midway: the tokens were still billed.
        if (cloud) await budget.ChargeAsync(budget.CostUsd(input, output), CancellationToken.None);

        if (error is not null)
        {
            telemetry.Questions.Add(1, new("provider", provider.Kind.ToString()), new("outcome", "error"));
            yield return new ErrorEvent(error);
            yield break;
        }

        var full = answer.ToString();
        var answered = !full.Contains(Prompts.NotInSources, StringComparison.Ordinal);
        yield return Finish(provider, Prompts.CitedSources(full, sources.Count), input, output, firstToken ?? total.ElapsedMilliseconds, total, answered);
    }

    private DoneEvent Finish(IChatProvider provider, IReadOnlyList<int> cited, long? input, long? output, long firstTokenMs, Stopwatch total, bool answered)
    {
        telemetry.Questions.Add(1, new("provider", provider.Kind.ToString()), new("outcome", answered ? "answered" : "not_in_sources"));
        telemetry.AnswerSeconds.Record(total.Elapsed.TotalSeconds, new KeyValuePair<string, object?>("provider", provider.Kind.ToString()));
        return new DoneEvent(provider.Kind.ToString(), provider.Model, cited, input, output, firstTokenMs, total.ElapsedMilliseconds, answered);
    }
}
