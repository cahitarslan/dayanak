using System.Text;
using System.Text.RegularExpressions;
using Dayanak.Storage;

namespace Dayanak.Ingestion;

/// <summary>
/// Groups blocks into passages of about <c>targetChars</c>. A passage never spans two pages (so a citation points
/// at one page) and never spans two sections (so its heading is true for all of it). Each passage remembers the
/// last heading above it; the heading is indexed and shown to the model as context.
/// </summary>
public static partial class Chunker
{
    public static IReadOnlyList<ChunkDraft> Split(IReadOnlyList<TextBlock> blocks, int targetChars, int maxChars)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChars, targetChars);
        var chunks = new List<ChunkDraft>();
        var current = new StringBuilder();
        string? heading = null;
        int? page = null;

        void Flush()
        {
            if (current.Length > 0) chunks.Add(new ChunkDraft(chunks.Count, page, heading, current.ToString().Trim()));
            current.Clear();
        }

        foreach (var block in blocks)
        {
            if (block.Page != page) { Flush(); page = block.Page; }
            if (block.IsHeading) { Flush(); heading = block.Text; continue; }

            foreach (var piece in block.Text.Length > maxChars ? SplitLong(block.Text, targetChars) : new[] { block.Text })
            {
                if (current.Length > 0 && current.Length + piece.Length + 1 > maxChars) Flush();
                if (current.Length > 0) current.Append('\n');
                current.Append(piece);
                if (current.Length >= targetChars) Flush();
            }
        }
        Flush();
        return chunks;
    }

    /// <summary>An overlong paragraph is cut at sentence ends; a sentence longer than the target stays whole.</summary>
    private static IEnumerable<string> SplitLong(string text, int targetChars)
    {
        var sb = new StringBuilder();
        foreach (var sentence in SentenceEnd().Split(text))
        {
            if (sb.Length > 0 && sb.Length + sentence.Length > targetChars) { yield return sb.ToString().Trim(); sb.Clear(); }
            sb.Append(sentence).Append(' ');
        }
        if (sb.Length > 0) yield return sb.ToString().Trim();
    }

    [GeneratedRegex(@"(?<=[.!?])\s+(?=\p{Lu}|\d)")] private static partial Regex SentenceEnd();
}
