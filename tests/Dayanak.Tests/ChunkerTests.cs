using Dayanak.Ingestion;

namespace Dayanak.Tests;

public class ChunkerTests
{
    [Fact]
    public void Passages_never_span_pages_or_sections()
    {
        TextBlock[] blocks =
        [
            new("Giriş", true, 1), new("Birinci paragraf.", false, 1), new("İkinci paragraf.", false, 2),
            new("Yıllık İzin", true, 2), new("On dört gün.", false, 2),
        ];
        var chunks = Chunker.Split(blocks, targetChars: 1000, maxChars: 1500);

        Assert.Collection(chunks,
            c => { Assert.Equal((1, "Giriş"), (c.Page!.Value, c.Heading!)); Assert.Equal("Birinci paragraf.", c.Text); },
            c => { Assert.Equal((2, "Giriş"), (c.Page!.Value, c.Heading!)); Assert.Equal("İkinci paragraf.", c.Text); },
            c => { Assert.Equal((2, "Yıllık İzin"), (c.Page!.Value, c.Heading!)); Assert.Equal("On dört gün.", c.Text); });
        Assert.Equal([0, 1, 2], chunks.Select(c => c.Ordinal));
    }

    [Fact]
    public void Long_paragraphs_are_cut_at_sentence_ends_within_the_limit()
    {
        var sentence = "Bu cümle tam olarak kırk karakterden oluşur. ";
        var text = string.Concat(Enumerable.Repeat(sentence, 40)).Trim();
        var chunks = Chunker.Split([new TextBlock(text, false, null)], targetChars: 300, maxChars: 400);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.InRange(c.Text.Length, 1, 400));
        Assert.All(chunks, c => Assert.EndsWith(".", c.Text));
        Assert.Equal(text.Replace(" ", ""), string.Concat(chunks.Select(c => c.Text)).Replace(" ", "").Replace("\n", ""));
    }

    [Fact]
    public void Small_paragraphs_are_grouped_up_to_the_target()
    {
        var blocks = Enumerable.Range(1, 10).Select(i => new TextBlock(new string('a', 90) + i, false, null)).ToArray();
        var chunks = Chunker.Split(blocks, targetChars: 300, maxChars: 500);
        Assert.True(chunks.Count is >= 2 and <= 4);
    }
}
