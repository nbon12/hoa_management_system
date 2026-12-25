using System.Text.Json;
using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Features.Board.Documents;

public sealed class LibraryListRequest
{
    public Guid CommunityId { get; set; }

    /// <summary><c>needsReview</c>, <c>failed</c>, or nothing for every document.</summary>
    public string? Filter { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

public class LibraryDocumentRoute
{
    public Guid CommunityId { get; set; }
    public Guid DocumentId { get; set; }
}

public sealed class LibraryPagesRequest : LibraryDocumentRoute
{
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

public sealed class LibraryPageEditRequest : LibraryDocumentRoute
{
    public int PageNumber { get; set; }
    public string? Markdown { get; set; }

    /// <summary>The version the edit started from.</summary>
    public int Version { get; set; }
}

public sealed class ConversionRequest : LibraryDocumentRoute
{
    /// <summary>Throw away the converted pages, edits included, and convert from the beginning.</summary>
    public bool StartOver { get; set; }
}

public sealed class ReviewRequest : LibraryDocumentRoute
{
    /// <summary>True marks the document Reviewed; false reopens it as a Draft.</summary>
    public bool Reviewed { get; set; }
}

/// <summary>Any subset of the details. Raw JSON tells "not sent" from "cleared".</summary>
public sealed class LibraryPatchRequest : LibraryDocumentRoute
{
    public string? Title { get; set; }
    public string? Category { get; set; }
    public string? Authority { get; set; }
    public string? Visibility { get; set; }
    public DateOnly? EffectiveDate { get; set; }
    public JsonElement Summary { get; set; }
    public JsonElement SupersedesDocumentId { get; set; }
}

public sealed record LibraryDocumentDto(
    Guid Id, int Number, string Title, string Category, string Authority, string Visibility, DateOnly EffectiveDate,
    string FileSizeLabel, int? PageCount, int PagesConverted, string ConversionStatus, string? ConversionError,
    DateTimeOffset? ConversionRetryAt, string ReviewStatus, DateTimeOffset CreatedAt);

public sealed record LibraryCounts(int All, int NeedsReview, int Failed);

public sealed record LibraryListResponse(
    IReadOnlyList<LibraryDocumentDto> Items, int Total, int Limit, int Offset, LibraryCounts Counts,
    IReadOnlyList<string> AllowedVisibilities, bool AiConversion, long MaxFileBytes);

public sealed record LibraryReference(Guid Id, int Number, string Title);

public sealed record LibraryDetailDto(
    LibraryDocumentDto Document, string? Summary, string? SuggestedCategory, string? SuggestedVisibility,
    LibraryReference? Supersedes, LibraryReference? SupersededBy, string? ReviewedBy, DateTimeOffset? ReviewedAt,
    IReadOnlyList<string> AllowedVisibilities, bool AiConversion, IReadOnlyList<int> EmptyPages);

public sealed record LibraryPageDto(int PageNumber, string Markdown, int Version, DateTimeOffset? EditedAt, string? EditedBy);

public sealed record ConversionStepResponse(string Outcome, LibraryDocumentDto Document);

public sealed class WordGroupRoute
{
    public Guid CommunityId { get; set; }
    public Guid GroupId { get; set; }
}

public sealed class WordGroupListRequest
{
    public Guid CommunityId { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

public sealed class WordGroupCreateRequest
{
    public Guid CommunityId { get; set; }
    public string[]? Terms { get; set; }
}

public sealed record WordGroupDto(Guid Id, IReadOnlyList<string> Terms);
