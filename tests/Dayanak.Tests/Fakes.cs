using System.Runtime.CompilerServices;
using Dayanak.Llm;
using Dayanak.Options;
using Dayanak.Search;

namespace Dayanak.Tests;

/// <summary>Deterministic stand-in for an embedding model: hashed bag of stemmed terms, L2-normalised.</summary>
public sealed class FakeEmbedder : IEmbedder
{
    public string Model => "fake/bag-of-terms";

    public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<float[]>>(texts.Select(Embed).ToList());

    private static float[] Embed(string text)
    {
        var v = new float[64];
        foreach (var term in TurkishText.Terms(text)) v[(int)((uint)StableHash(term) % 64)] += 1;
        var norm = MathF.Sqrt(v.Sum(x => x * x));
        return norm == 0 ? v.Select(_ => 1f / 8).ToArray() : v.Select(x => x / norm).ToArray();
    }

    private static int StableHash(string s) => s.Aggregate(17, (h, c) => unchecked(h * 31 + c));
}

/// <summary>Answers with the first source's first sentence and cites it, so tests can check the plumbing end to end.</summary>
public sealed class FakeChat(ChatProviderKind kind = ChatProviderKind.Ollama) : IChatProvider
{
    public ChatProviderKind Kind => kind;
    public string Model => "fake-model";
    public string? LastUserPrompt { get; private set; }

    public async IAsyncEnumerable<ChatUpdate> StreamAsync(string system, string user, [EnumeratorCancellation] CancellationToken ct)
    {
        LastUserPrompt = user;
        foreach (var word in "Kaynağa göre cevap budur [1].".Split(' '))
        {
            await Task.Yield();
            yield return new ChatUpdate(word + " ");
        }
        yield return new ChatUpdate(null, 120, 8);
    }
}
