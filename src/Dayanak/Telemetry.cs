using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Dayanak;

/// <summary>One ActivitySource and Meter for the app. Exported over OTLP only when an endpoint is configured.</summary>
public sealed class Telemetry : IDisposable
{
    public const string Name = "Dayanak";
    public static readonly ActivitySource Source = new(Name);

    private readonly Meter _meter;
    public Counter<long> DocumentsIndexed { get; }
    public Counter<long> Questions { get; }
    public Histogram<double> AnswerSeconds { get; }
    public Histogram<double> SearchMilliseconds { get; }

    public Telemetry(IMeterFactory meters)
    {
        _meter = meters.Create(Name);
        DocumentsIndexed = _meter.CreateCounter<long>("dayanak.documents.indexed");
        Questions = _meter.CreateCounter<long>("dayanak.questions", description: "Questions answered, tagged by provider and outcome");
        AnswerSeconds = _meter.CreateHistogram<double>("dayanak.answer.duration", unit: "s");
        SearchMilliseconds = _meter.CreateHistogram<double>("dayanak.search.duration", unit: "ms");
    }

    public void Dispose() => _meter.Dispose();
}
