using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Features.Board.Responsibilities;

// 036: shapes of the "Who's responsible" endpoints.

public sealed class ResponsibilityListRequest
{
    public Guid CommunityId { get; set; }

    /// <summary>Proposed (the default), Accepted or Rejected.</summary>
    public string? Status { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

public class ResponsibilityRoute
{
    public Guid CommunityId { get; set; }
    public Guid ItemId { get; set; }
}

/// <summary>Who does one thing. <paramref name="CommunityId"/> only with Community, and null there means the documents don't say which association.</summary>
public sealed record PartyInput(string? Party, Guid? CommunityId);

public sealed record SourceInput(Guid DocumentId, int PageNumber, string? Section);

/// <summary>Creates a row (no ItemId, no Version) or replaces one.</summary>
public sealed class ResponsibilitySaveRequest : ResponsibilityRoute
{
    public string? Item { get; set; }
    public List<string>? Aliases { get; set; }
    public PartyInput? Maintains { get; set; }
    public PartyInput? Pays { get; set; }
    public PartyInput? Insures { get; set; }
    public string? Confidence { get; set; }
    public string? Notes { get; set; }
    public string? Visibility { get; set; }
    public List<SourceInput>? Sources { get; set; }
    public int Version { get; set; }
}

public sealed class ResponsibilityDecisionRequest : ResponsibilityRoute
{
    public bool Accept { get; set; }
    public int Version { get; set; }
}

public sealed class ResponsibilityDraftRequest
{
    public Guid CommunityId { get; set; }
    public Guid DocumentId { get; set; }
}

public sealed record PartyDto(string Party, Guid? CommunityId, string Label);

public sealed record ResponsibilitySourceDto(Guid DocumentId, int Number, string Title, int PageNumber, string? Section, string? Excerpt);

public sealed record ResponsibilityDto(
    Guid Id, string Item, IReadOnlyList<string> Aliases, PartyDto Maintains, PartyDto Pays, PartyDto Insures, string Confidence,
    string? Notes, string Visibility, string Status, bool Drafted, string? DecidedBy, DateTimeOffset? DecidedAt, int Version,
    IReadOnlyList<ResponsibilitySourceDto> Sources);

public sealed record AssociationDto(Guid Id, string Name);

public sealed class CitableDocumentsRequest
{
    public Guid CommunityId { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

/// <param name="Association">The master association, when the document is its and not this community's.</param>
public sealed record CitableDocumentDto(Guid Id, int Number, string Title, string? Association);

public sealed record CitableDocumentsResponse(IReadOnlyList<CitableDocumentDto> Items, int Total, int Limit, int Offset);

public sealed record ResponsibilityCounts(int Proposed, int Accepted, int Rejected);

/// <param name="CanDecide">The caller is a board member here.</param>
/// <param name="Associations">This association, its master and its sub-associations: the ones a row may name.</param>
public sealed record ResponsibilityListResponse(
    IReadOnlyList<ResponsibilityDto> Items, int Total, int Limit, int Offset, ResponsibilityCounts Counts, bool CanDecide,
    bool DraftingAvailable, IReadOnlyList<AssociationDto> Associations, IReadOnlyList<string> AllowedVisibilities);

/// <param name="Added">New rows to check.</param>
/// <param name="AlreadyListed">Things the AI found that already have a row, a rejected one included.</param>
/// <param name="PagesRead">Pages that mention maintenance, cost or insurance. The rest aren't sent to the AI.</param>
/// <param name="PagesLeft">Such pages that didn't fit, or that the AI didn't get through.</param>
/// <param name="Differing">Listed rows that these pages add to or contradict. The rows themselves aren't changed.</param>
public sealed record ResponsibilityDraftResponse(int Added, int AlreadyListed, int PagesRead, int PagesLeft, IReadOnlyList<ResponsibilityDifferenceDto> Differing);

public sealed record ResponsibilityDifferenceDto(string Item, IReadOnlyList<int> Pages);
