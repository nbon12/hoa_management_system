namespace HOAManagementCompany.Features.Community.Models;

// 019-C FR-C2 / T095: list requests take `limit`/`offset` (1 ≤ limit ≤ 100, offset ≥ 0, default
// limit 50). `page`/`pageSize` remain as deprecated aliases, clamped the same way (PageWindow).
// Responses echo the applied window in both shapes.

public record AnnouncementListRequest(int? Page = null, int? PageSize = null, string? Category = null, bool? Pinned = null, int? Limit = null, int? Offset = null);

public record AnnouncementListResponse(IEnumerable<AnnouncementDto> Items, int TotalCount, int Page, int PageSize, int Limit, int Offset);

public record AnnouncementDto(Guid Id, string Title, string Body, string Category, DateTimeOffset PublishedAt, bool Pinned, int LikeCount, int CommentCount, string AuthorName, string? AuthorRole, string? ImageUrl, string TimeZoneId);

public record PollDto(Guid Id, string Question, string ClosingLabel, int TotalVotes, IEnumerable<PollOptionDto> Options);

public record PollOptionDto(int OptionIndex, string OptionText, int VoteCount, decimal Percentage);

public record PollVoteRequest(int OptionIndex);

public record ViolationListRequest(int? Page = null, int? PageSize = null, string? Status = null, string? Category = null, int? Limit = null, int? Offset = null);

public record ViolationListResponse(IEnumerable<ViolationDto> Items, int TotalCount, int Page, int PageSize, int Limit, int Offset, int OpenCount, int ClosedCount);

public record ViolationDto(Guid Id, string Title, string? Description, string Category, string Status, DateOnly IssuedDate, DateOnly? ResolvedDate, DateOnly? DueDate, decimal? FineAmount, string? ImageUrl, string? RuleCited, bool Overdue);

public record EventListRequest(int? Page = null, int? PageSize = null, string? StartDate = null, string? EndDate = null, string[]? Category = null, int? Limit = null, int? Offset = null);

public record EventListResponse(IEnumerable<EventDto> Items, int TotalCount, int Page, int PageSize, int Limit, int Offset);

public record EventDto(Guid Id, string Title, string? Description, DateTimeOffset EventDate, string? Location, string Category, bool RsvpEnabled, int RsvpCount, string TimeZoneId, bool? Attending);

public record EventRsvpRequest(bool Attending);

public record DocumentListRequest(int? Page = null, int? PageSize = null, string? Category = null, string? Search = null, bool? Pinned = null, int? Limit = null, int? Offset = null);

public record DocumentListResponse(IEnumerable<DocumentDto> Items, int TotalCount, int Page, int PageSize, int Limit, int Offset);

public record DocumentDto(Guid Id, string Name, string Category, DateOnly EffectiveDate, string FileSizeLabel, bool Pinned);

public record DocumentDownloadResponse(string Url, DateTimeOffset ExpiresAt);

public record NeighborDto(string Address, string? Name, string? Email, string? Phone);

public record CommunityDirectoryResponse(IEnumerable<NeighborDto> Neighbors, int TotalSharing, int TotalHouseholds);
