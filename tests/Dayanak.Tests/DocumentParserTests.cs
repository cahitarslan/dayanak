using System.Text;
using Dayanak.Ingestion;

namespace Dayanak.Tests;

public class DocumentParserTests
{
    private static byte[] Sample(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "samples", name));

    [Theory]
    [InlineData("a.pdf", "%PDF-1.7", DocumentKind.Pdf)]
    [InlineData("a.DOCX", "PK\u0003\u0004", DocumentKind.Word)]
    [InlineData("a.md", "# Başlık", DocumentKind.Text)]
    public void Detects_supported_files(string name, string head, DocumentKind expected) =>
        Assert.Equal(expected, DocumentParser.Detect(name, Encoding.Latin1.GetBytes(head)));

    [Theory]
    [InlineData("evil.pdf", "MZ\u0090\u0000")]   // an executable renamed to .pdf
    [InlineData("a.docx", "%PDF-1.7")]            // wrong container
    [InlineData("a.txt", "ab\u0000cd")]           // binary
    [InlineData("a.exe", "MZ")]                   // unsupported extension
    public void Rejects_files_that_are_not_what_they_claim(string name, string head) =>
        Assert.Null(DocumentParser.Detect(name, Encoding.Latin1.GetBytes(head)));

    [Fact]
    public void Markdown_headings_become_heading_blocks()
    {
        var blocks = DocumentParser.ParseText("# Başlık\n\nBirinci\nsatır.\n\n## Alt\nİkinci.");
        Assert.Equal([("Başlık", true), ("Birinci satır.", false), ("Alt", true), ("İkinci.", false)], blocks.Select(b => (b.Text, b.IsHeading)));
    }

    [Fact]
    public void Pdf_keeps_pages_headings_and_turkish_letters()
    {
        var blocks = DocumentParser.Parse(DocumentKind.Pdf, Sample("personel-yonetmeligi.pdf"));

        Assert.Contains(blocks, b => b is { IsHeading: true, Text: "5. Yıllık Ücretli İzin" });
        var remote = Assert.Single(blocks, b => b.Text.StartsWith("Ofis çalışanları, yöneticilerinin onayıyla", StringComparison.Ordinal));
        Assert.Equal(2, remote.Page);
        Assert.False(remote.IsHeading);
        Assert.Contains("haftada en fazla 2 gün uzaktan çalışabilir", remote.Text);
    }

    [Fact]
    public void Word_keeps_headings_and_table_rows()
    {
        var blocks = DocumentParser.Parse(DocumentKind.Word, Sample("masraf-ve-seyahat-politikasi.docx"));

        Assert.Contains(blocks, b => b is { IsHeading: true, Text: "Günlük Harcama Limitleri" });
        Assert.Contains(blocks, b => b is { IsHeading: false, Text: "Konaklama (gecelik) | 4.500 TL | 3.500 TL" });
    }

    [Fact]
    public void Broken_word_file_is_reported_as_invalid_data()
    {
        var notReallyDocx = "PK\u0003\u0004 not a zip"u8.ToArray();
        Assert.Throws<InvalidDataException>(() => DocumentParser.Parse(DocumentKind.Word, notReallyDocx));
    }
}
