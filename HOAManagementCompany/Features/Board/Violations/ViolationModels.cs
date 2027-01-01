namespace HOAManagementCompany.Features.Board.Violations;

// 041 (specs/041-violations-management/contracts/violations.md). Dates are community days, "yyyy-MM-dd".

/// <summary>What a manager enters to record a violation. It comes as form data, next to the photos.</summary>
public sealed record ViolationInput(Guid Id, Guid? HomeId, string? Category, string? Title, string? RuleCited, string? Description, string? FixBy);

public sealed class ViolationRoute
{
    public Guid CommunityId { get; set; }
    public Guid ViolationId { get; set; }
    public Guid PhotoId { get; set; }
}

public abstract record ViolationAction
{
    public Guid CommunityId { get; init; }
    public Guid ViolationId { get; init; }
}

public sealed record ViolationMessageInput : ViolationAction
{
    /// <summary>Made by the app when the form opens, so that a message sent twice is added once.</summary>
    public Guid Id { get; init; }
    public string? Message { get; init; }
}

/// <summary>Changes that depend on what the manager saw carry the version they opened.</summary>
public sealed record FixByInput : ViolationAction
{
    public string? FixBy { get; init; }
    public string? Note { get; init; }
    public int? Version { get; init; }
}

public sealed record CloseInput : ViolationAction
{
    public string? Note { get; init; }
    public int? Version { get; init; }
}

public sealed record ReopenInput : ViolationAction
{
    public string? FixBy { get; init; }
    public string? Reason { get; init; }
    public int? Version { get; init; }
}

public sealed class ViolationsQuery
{
    public Guid CommunityId { get; set; }
    public string? Search { get; set; }
    public string? Filter { get; set; }
    public string? Sort { get; set; }
    public string? Dir { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

public sealed record LastEntryDto(string Kind, DateTimeOffset At);

public sealed record ViolationRowDto(Guid Id, string Title, string Category, string Address, string OwnerName, string Status, bool Overdue,
    bool OwnerSaysFixed, DateOnly? FixBy, DateOnly RecordedOn, LastEntryDto? LastEntry);

public sealed record ViolationCounts(int Open, int Overdue, int SaysFixed, int Closed, int All);

public sealed record ViolationsResponse(IReadOnlyList<ViolationRowDto> Items, int Total, int Limit, int Offset, ViolationCounts Counts, bool CanManage,
    string TimeZoneId);

/// <param name="Email">What became of the email to the owner: <c>sent</c>, <c>waiting</c>, <c>failed</c> or <c>noAddress</c>. Null on replies, and always for residents.</param>
public sealed record ViolationEntryDto(Guid Id, string Kind, string AuthorName, DateTimeOffset At, string? Text, DateOnly? PreviousFixBy,
    DateOnly? FixBy, bool? SaysFixed, string? Email);

public sealed record ViolationPhotoDto(Guid Id, Guid EntryId, string AddedBy, DateTimeOffset At);

public sealed record ViolationDetailDto(Guid Id, int Version, string Title, string Category, string? RuleCited, string? Description, string Address,
    string OwnerName, string Status, bool Overdue, bool OwnerSaysFixed, DateOnly? FixBy, DateOnly RecordedOn, DateOnly? ClosedOn, bool CanManage,
    IReadOnlyList<ViolationEntryDto> Entries, IReadOnlyList<ViolationPhotoDto> Photos, string TimeZoneId);
