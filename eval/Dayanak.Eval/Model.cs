using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dayanak.Eval;

public sealed record Question(string Id, string Q, string? Doc = null, bool Trap = false,
    IReadOnlyList<IReadOnlyList<string>>? Must = null, IReadOnlyList<string>? Accept = null);

public sealed record Source(int No, string Document, int? Page, string? Heading, string Text);

/// <summary>Everything one /api/ask call produced, stored as one JSON line so a run can be checked and resumed.</summary>
public sealed record Run(string QuestionId, string Provider, string Model, string Answer, IReadOnlyList<Source> Sources, IReadOnlyList<int> Cited,
    long? InputTokens, long? OutputTokens, long FirstTokenMs, long TotalMs, string? Error);

public enum Verdict { Correct, Wrong, Declined, TrapCaught, TrapMissed, Error }

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
