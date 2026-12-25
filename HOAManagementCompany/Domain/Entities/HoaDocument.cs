using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Domain.Entities;

// <!-- REPOWISE:START domain=entities -->
// HoaDocument: one association document (003) and, since 033, the root of its searchable text.
// Visibility decides who may read it and is enforced in every query by DocumentScopeResolver.
// ReferenceNumber is the short number people and AI tools cite, as [D12 p.3]. ConversionStatus is
// also the conversion queue: Pending and Converting rows are continued step by step under a lease.
// <!-- REPOWISE:END -->

public class HoaDocument
{
    public Guid Id { get; set; }

    /// <summary>Database-generated short number used in citations: <c>D12</c>.</summary>
    public int ReferenceNumber { get; private set; }

    public Guid CommunityId { get; set; }
    public Community Community { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public DocumentCategory Category { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public string FileSizeLabel { get; set; } = string.Empty;
    public bool Pinned { get; set; }
    public string StorageKey { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? CreatedByUserId { get; set; }

    public DocumentVisibility Visibility { get; set; } = DocumentVisibility.Board;
    public DocumentReviewStatus ReviewStatus { get; set; } = DocumentReviewStatus.Draft;
    public string? ReviewedByUserId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }

    public DocumentAuthority Authority { get; set; } = DocumentAuthority.Other;

    /// <summary>Three to five sentences on what the document covers. Null until drafted or written.</summary>
    public string? Summary { get; set; }

    /// <summary>True while the summary is the converter's own, so a new conversion may replace it.</summary>
    public bool SummaryIsDrafted { get; set; }

    /// <summary>The older document this one replaces.</summary>
    public Guid? SupersedesDocumentId { get; set; }

    public int? PageCount { get; set; }

    public DocumentConversionStatus ConversionStatus { get; set; } = DocumentConversionStatus.NotRequested;

    /// <summary>A plain-language reason, shown to the people who manage documents. Never document text.</summary>
    public string? ConversionError { get; set; }

    /// <summary>Consecutive failed steps; reset by each step that succeeds.</summary>
    public int ConversionAttempts { get; set; }

    /// <summary>While in the future, one request is working on this document.</summary>
    public DateTimeOffset? ConversionLeaseUntil { get; set; }

    /// <summary>After a failed step, when to try again.</summary>
    public DateTimeOffset? ConversionRetryAt { get; set; }

    /// <summary>The version new pages start at. Starting over raises it: pages below it wait to be converted again, and a version never names two texts.</summary>
    public int FirstPageVersion { get; set; } = 1;

    /// <summary>The uploaded file's own name; null for documents older than 033.</summary>
    public string? OriginalFileName { get; set; }

    /// <summary>The converter's suggestions, shown beside the choice and never applied by themselves.</summary>
    public DocumentVisibility? SuggestedVisibility { get; set; }
    public DocumentCategory? SuggestedCategory { get; set; }

    /// <summary>When the AI last proposed responsibility rows from this document (036).</summary>
    public DateTimeOffset? ResponsibilitiesDraftedAt { get; set; }

    public ICollection<DocumentPage> Pages { get; set; } = [];
}
