using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace Dayanak.Ingestion;

/// <summary>A paragraph or heading in reading order. Page is known for PDFs only.</summary>
public sealed record TextBlock(string Text, bool IsHeading, int? Page);

public enum DocumentKind { Pdf, Word, Text }

/// <summary>Turns an uploaded file into text blocks. The format is checked from the bytes, not trusted from the name.</summary>
public static partial class DocumentParser
{
    public static readonly IReadOnlyDictionary<string, DocumentKind> Extensions = new Dictionary<string, DocumentKind>(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = DocumentKind.Pdf, [".docx"] = DocumentKind.Word, [".txt"] = DocumentKind.Text, [".md"] = DocumentKind.Text,
    };

    public static string ContentType(DocumentKind kind) => kind switch
    {
        DocumentKind.Pdf => "application/pdf",
        DocumentKind.Word => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        _ => "text/plain; charset=utf-8",
    };

    /// <summary>Null when the file is not what its extension claims (or not a supported format at all).</summary>
    public static DocumentKind? Detect(string fileName, ReadOnlySpan<byte> head)
    {
        if (!Extensions.TryGetValue(Path.GetExtension(fileName), out var kind)) return null;
        return kind switch
        {
            DocumentKind.Pdf when head.StartsWith("%PDF-"u8) => kind,
            DocumentKind.Word when head.StartsWith("PK\x03\x04"u8) => kind, // .docx is a zip package
            DocumentKind.Text when !head.Contains((byte)0) => kind,     // a NUL byte means binary
            _ => null,
        };
    }

    public static IReadOnlyList<TextBlock> Parse(DocumentKind kind, byte[] content) => kind switch
    {
        DocumentKind.Pdf => ParsePdf(content),
        DocumentKind.Word => ParseWord(content),
        DocumentKind.Text => ParseText(Encoding.UTF8.GetString(content)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// PDFs have no paragraphs, only positioned letters. PdfPig's layout analysis groups them into words and
    /// blocks (Docstrum) and orders the blocks for reading. A block set in a larger or bold font than the page's
    /// body text is a heading.
    /// </summary>
    private static List<TextBlock> ParsePdf(byte[] content)
    {
        var blocks = new List<TextBlock>();
        using var pdf = PdfDocument.Open(content);
        foreach (var page in pdf.GetPages())
        {
            var letters = page.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)).ToList();
            if (letters.Count == 0) continue;
            var bodySize = letters.GroupBy(l => Math.Round(l.PointSize)).MaxBy(g => g.Count())!.Key;

            var words = NearestNeighbourWordExtractor.Instance.GetWords(page.Letters);
            var regions = UnsupervisedReadingOrderDetector.Instance.Get(DocstrumBoundingBoxes.Instance.GetBlocks(words));
            foreach (var region in regions)
            {
                var text = Normalize(HyphenatedLineBreak().Replace(string.Join("\n", region.TextLines.Select(t => t.Text)), "$1"));
                if (text.Length == 0) continue;
                var regionLetters = region.TextLines.SelectMany(t => t.Words).SelectMany(w => w.Letters).ToList();
                var larger = regionLetters.Average(l => l.PointSize) > bodySize * 1.1;
                var bold = regionLetters.All(l => l.FontName?.Contains("Bold", StringComparison.OrdinalIgnoreCase) == true);
                blocks.Add(new TextBlock(text, (larger || bold) && text.Length <= 120, page.Number));
            }
        }
        if (blocks.Count == 0) throw new InvalidDataException("PDF has no extractable text (scanned images need OCR first).");
        return blocks;
    }

    private static List<TextBlock> ParseWord(byte[] content)
    {
        using var stream = new MemoryStream(content, writable: false);
        WordprocessingDocument word;
        try { word = WordprocessingDocument.Open(stream, isEditable: false); }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or FileFormatException)
        {
            throw new InvalidDataException("Not a valid Word (.docx) file.", ex);
        }
        using (word)
        {
            var body = word.MainDocumentPart?.Document?.Body ?? throw new InvalidDataException("Word file has no body.");
            // Built-in style names stay English ("heading 1") in every Word language; style ids do not ("Balk1").
            var headingStyles = word.MainDocumentPart!.StyleDefinitionsPart?.Styles?.Elements<Style>()
                .Where(s => s.StyleName?.Val?.Value is { } n && (n.StartsWith("heading", StringComparison.OrdinalIgnoreCase) || n.Equals("title", StringComparison.OrdinalIgnoreCase)))
                .Select(s => s.StyleId?.Value).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];

            var blocks = new List<TextBlock>();
            foreach (var element in body.ChildElements)
            {
                switch (element)
                {
                    case Paragraph p when Normalize(p.InnerText) is { Length: > 0 } text:
                        var styleId = p.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
                        blocks.Add(new TextBlock(text, styleId is not null && headingStyles.Contains(styleId), null));
                        break;
                    case Table table:
                        // One block per row, cells joined: keeps a row's facts together in one passage.
                        foreach (var row in table.Elements<TableRow>())
                        {
                            var cells = row.Elements<TableCell>().Select(c => Normalize(c.InnerText)).Where(c => c.Length > 0);
                            var line = string.Join(" | ", cells);
                            if (line.Length > 0) blocks.Add(new TextBlock(line, false, null));
                        }
                        break;
                }
            }
            if (blocks.Count == 0) throw new InvalidDataException("Word file has no text.");
            return blocks;
        }
    }

    /// <summary>Plain text and Markdown: "#" lines are headings, blank lines separate paragraphs.</summary>
    internal static List<TextBlock> ParseText(string text)
    {
        var blocks = new List<TextBlock>();
        var paragraph = new StringBuilder();
        void Flush()
        {
            if (Normalize(paragraph.ToString()) is { Length: > 0 } p) blocks.Add(new TextBlock(p, false, null));
            paragraph.Clear();
        }
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('#'))
            {
                Flush();
                if (Normalize(line.TrimStart('#')) is { Length: > 0 } h) blocks.Add(new TextBlock(h, true, null));
            }
            else if (line.Length == 0) Flush();
            else paragraph.Append(line).Append(' ');
        }
        Flush();
        if (blocks.Count == 0) throw new InvalidDataException("Text file is empty.");
        return blocks;
    }

    internal static string Normalize(string text) => Whitespace().Replace(text, " ").Trim();

    [GeneratedRegex(@"(\p{L})-\n(?=\p{Ll})")] private static partial Regex HyphenatedLineBreak();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
}
