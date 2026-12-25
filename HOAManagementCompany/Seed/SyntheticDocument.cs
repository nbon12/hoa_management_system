using System.Globalization;
using System.Text.RegularExpressions;
using HOAManagementCompany.Domain.Enums;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace HOAManagementCompany.Seed;

/// <summary>
/// One invented document from <c>Seed/Documents</c>: its details, its pages as Markdown, and a PDF
/// drawn from those pages. The repository is public, so these are the only association documents in it.
/// </summary>
public sealed partial record SyntheticDocument(
    string Title, DocumentCategory Category, DocumentAuthority Authority, DocumentVisibility Visibility,
    DateOnly Effective, string Summary, IReadOnlyList<string> Pages)
{
    public static SyntheticDocument Load(string name)
    {
        using var reader = new StreamReader(Resource($"{name}.txt"));
        var parts = PageMarker().Split(reader.ReadToEnd().ReplaceLineEndings("\n"));
        var fields = parts[0].Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(": ", 2)).ToDictionary(kv => kv[0], kv => kv[1].Trim());
        return new SyntheticDocument(fields["Title"], Enum.Parse<DocumentCategory>(fields["Category"]),
            Enum.Parse<DocumentAuthority>(fields["Authority"]), Enum.Parse<DocumentVisibility>(fields["Visibility"]),
            DateOnly.ParseExact(fields["Effective"], "yyyy-MM-dd", CultureInfo.InvariantCulture), fields["Summary"],
            parts[1..].Select(p => p.Trim()).ToList());
    }

    public byte[] ToPdf() => RenderPdf(Pages);

    /// <summary>Draws Markdown pages as a plain letter-size PDF with a real text layer.</summary>
    public static byte[] RenderPdf(IReadOnlyList<string> pages)
    {
        using var builder = new PdfDocumentBuilder();
        var regular = builder.AddStandard14Font(Standard14Font.Helvetica);
        var bold = builder.AddStandard14Font(Standard14Font.HelveticaBold);
        foreach (var markdown in pages)
        {
            var page = builder.AddPage(PageSize.Letter);
            var y = 720.0;
            foreach (var raw in markdown.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0)
                {
                    y -= 8;
                    continue;
                }
                if (line.StartsWith("|--", StringComparison.Ordinal))
                    continue;
                var heading = line.StartsWith('#');
                var text = line.TrimStart('#', ' ').Replace("**", string.Empty);
                var size = heading ? 14.0 : 11.0;
                var font = heading ? bold : regular;
                if (text.StartsWith('|'))
                {
                    var x = 72.0;
                    foreach (var cell in text.Trim('|').Split('|'))
                    {
                        page.AddText(cell.Trim(), size, new PdfPoint(x, y), font);
                        x += 300;
                    }
                    y -= size + 6;
                    continue;
                }
                foreach (var wrapped in Wrap(text, heading ? 58 : 84))
                {
                    page.AddText(wrapped, size, new PdfPoint(72, y), font);
                    y -= size + 4;
                }
            }
        }
        return builder.Build();
    }

    /// <summary>A one-page PDF holding only a picture of text, as an office scanner makes.</summary>
    public static byte[] ScanPdf()
    {
        using var image = new MemoryStream();
        using (var resource = Resource("sakura-pool-notice-scan.jpg"))
            resource.CopyTo(image);
        using var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(PageSize.Letter);
        page.AddJpeg(image.ToArray(), new PdfRectangle(0, 0, 612, 792));
        return builder.Build();
    }

    private static Stream Resource(string name) =>
        typeof(SyntheticDocument).Assembly.GetManifestResourceStream($"Seed.Documents.{name}")
        ?? throw new InvalidOperationException($"Missing seed document {name}.");

    private static IEnumerable<string> Wrap(string text, int width)
    {
        var line = string.Empty;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + word.Length + 1 > width)
            {
                yield return line;
                line = string.Empty;
            }
            line = line.Length == 0 ? word : $"{line} {word}";
        }
        if (line.Length > 0)
            yield return line;
    }

    [GeneratedRegex(@"^<!-- page \d+ -->\n", RegexOptions.Multiline)]
    private static partial Regex PageMarker();
}
