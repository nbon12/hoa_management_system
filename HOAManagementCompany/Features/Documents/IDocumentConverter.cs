using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Features.Documents;

/// <summary>What a converter proposes about a whole document. Every field may be missing.</summary>
public sealed record DocumentDraft(
    string? Title, string? Summary, DocumentCategory? Category, DocumentAuthority? Authority, DateOnly? EffectiveDate,
    DocumentVisibility? Visibility);

/// <summary>A step that can't succeed by trying again. The message is shown to the people who manage documents.</summary>
public sealed class ConversionFailedException(string message) : Exception(message);

/// <summary>Turns PDF pages into Markdown (033 FR-006).</summary>
public interface IDocumentConverter
{
    /// <summary>False when the converter is switched off or has no key.</summary>
    bool IsAvailable { get; }

    /// <summary>One Markdown text per page of <paramref name="pdf"/>, in order.</summary>
    Task<IReadOnlyList<string>> ConvertPagesAsync(byte[] pdf, int pageCount, CancellationToken ct);

    /// <summary>Drafts the details from the converted text. Null when nothing usable came back.</summary>
    Task<DocumentDraft?> DraftAsync(IReadOnlyList<KnowledgePage> pages, CancellationToken ct);
}
