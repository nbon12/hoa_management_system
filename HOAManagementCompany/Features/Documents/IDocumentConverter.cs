using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Features.Documents;

/// <summary>What a converter proposes about a whole document. Every field may be missing.</summary>
public sealed record DocumentDraft(
    string? Title, string? Summary, DocumentCategory? Category, DocumentAuthority? Authority, DateOnly? EffectiveDate,
    DocumentVisibility? Visibility);

/// <summary>One row of the responsibility list as the AI proposes it (036). Association names are the ones it was given, or null when the text doesn't settle which.</summary>
public sealed record DraftedResponsibility(
    string Item, IReadOnlyList<string> Aliases,
    ResponsibleParty Maintains, string? MaintainsAssociation, ResponsibleParty Pays, string? PaysAssociation,
    ResponsibleParty Insures, string? InsuresAssociation, bool Conflict, string? Notes, IReadOnlyList<DraftedSource> Sources);

public sealed record DraftedSource(int PageNumber, string? Section, string? Excerpt);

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

    /// <summary>Proposes who maintains, pays for and insures what, from some of a document's pages (036).</summary>
    Task<IReadOnlyList<DraftedResponsibility>> DraftResponsibilitiesAsync(string title, IReadOnlyList<KnowledgePage> pages,
        IReadOnlyList<string> associations, IReadOnlyList<string> alreadyListed, CancellationToken ct);
}
