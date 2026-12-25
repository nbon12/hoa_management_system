using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Writer;

namespace HOAManagementCompany.Features.Documents;

/// <summary>Why a PDF can't be used, in words for the person who added it.</summary>
public sealed class UnusablePdfException(string message) : Exception(message);

/// <summary>
/// Reads a PDF locally (033 FR-007): counts and splits its pages, so page numbers come from the file
/// and never from a model, and extracts the text layer when AI conversion is off.
/// </summary>
public sealed class PdfFile : IDisposable
{
    private readonly PdfDocument _pdf;

    private PdfFile(PdfDocument pdf) => _pdf = pdf;

    public int PageCount => _pdf.NumberOfPages;

    public static bool LooksLikePdf(ReadOnlySpan<byte> bytes) => bytes.StartsWith("%PDF-"u8);

    public static PdfFile Open(byte[] bytes)
    {
        if (!LooksLikePdf(bytes))
            throw new UnusablePdfException("Only PDF files can be added.");
        try
        {
            var pdf = PdfDocument.Open(bytes);
            if (pdf.NumberOfPages > 0)
                return new PdfFile(pdf);
            pdf.Dispose();
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new UnusablePdfException("This PDF is password-protected. Save a copy without the password and add that.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The parser throws many types on damaged files; the reason is always the same to the person.
        }
        throw new UnusablePdfException("This PDF is damaged or can't be read. Try saving it again from the program that made it.");
    }

    /// <summary>A new PDF holding only these pages, in this order.</summary>
    public byte[] Extract(IReadOnlyList<int> pageNumbers)
    {
        using var builder = new PdfDocumentBuilder();
        foreach (var page in pageNumbers)
            builder.AddPage(_pdf, page);
        return builder.Build();
    }

    /// <summary>The page's text layer as paragraphs; empty for a scanned page.</summary>
    public string Text(int pageNumber)
    {
        var text = ContentOrderTextExtractor.GetText(_pdf.GetPage(pageNumber), true);
        var clean = new StringBuilder(text.Length);
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
            // Postgres text can't hold NUL, which broken fonts produce.
            clean.Append(line.Replace("\0", string.Empty).TrimEnd()).Append('\n');
        return clean.ToString().Trim();
    }

    public void Dispose() => _pdf.Dispose();
}
