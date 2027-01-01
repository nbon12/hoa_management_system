namespace HOAManagementCompany.Features.Board.Posts;

// 040 (specs/040-community-publishing/contracts/posts.md). Times in requests, and the ones named "…At" that
// are text in answers, are community-local "yyyy-MM-ddTHH:mm".

public static class PostStatus
{
    public const string Draft = "draft";
    public const string Scheduled = "scheduled";
    public const string Published = "published";

    public static string Of(DateTimeOffset? publishedAt, DateTimeOffset now) =>
        publishedAt is not { } at ? Draft : at > now ? Scheduled : Published;
}

public static class PublishChoice
{
    public const string Draft = "draft";
    public const string Now = "now";
    public const string At = "at";
}

public abstract record PostInput
{
    public Guid CommunityId { get; init; }
    public Guid PostId { get; init; }

    /// <summary>Made by the app when the form opens, so that a request sent twice adds one post.</summary>
    public Guid? Id { get; init; }
    public string? Title { get; init; }
    public string? Category { get; init; }
    public string? Publish { get; init; }
    public string? PublishAt { get; init; }

    /// <summary>Whether to email it to the residents when it is published. Once it is, this can only call off emails that aren't queued yet.</summary>
    public bool? EmailResidents { get; init; }

    /// <summary>The version that was opened. Needed when changing a post.</summary>
    public int? Version { get; init; }

    /// <summary>The zone the form showed. Times typed in it are refused once the community uses another.</summary>
    public string? TimeZoneId { get; init; }
}

public sealed record AnnouncementInput : PostInput
{
    public string? Body { get; init; }
    public bool Pinned { get; init; }
}

public sealed record EventInput : PostInput
{
    public string? StartsAt { get; init; }
    public string? Location { get; init; }
    public string? Description { get; init; }
    public bool RsvpEnabled { get; init; }
}

public sealed class PostsQuery
{
    public Guid CommunityId { get; set; }
    public string? Search { get; set; }
    public string? Filter { get; set; }
    public string? Sort { get; set; }
    public string? Dir { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

public sealed class PostRoute
{
    public Guid CommunityId { get; set; }
    public Guid PostId { get; set; }
}

/// <param name="Kind"><c>announcement</c> or <c>event</c>.</param>
/// <param name="Date">An event's start, an announcement's publishing time, or a draft announcement's last change.</param>
/// <param name="Going">Null unless the event asks for answers, or did and has some.</param>
public sealed record PostRowDto(Guid Id, string Kind, string Title, string Status, DateTimeOffset Date, DateTimeOffset? PublishAt, bool Pinned, int? Going);

public sealed record PostCounts(int All, int Published, int Scheduled, int Draft);

public sealed record PostsResponse(IReadOnlyList<PostRowDto> Items, int Total, int Limit, int Offset, PostCounts Counts, string TimeZoneId);

/// <summary>Someone who is going, as editors see them.</summary>
public sealed record GoingDto(string Name, string Address);

public sealed record GoingResponse(IReadOnlyList<GoingDto> Items, int Total, int Limit, int Offset);

/// <param name="Notified">How many people who were going get an email that the event won't take place.</param>
public sealed record PostRemovedDto(int Notified);

/// <summary>The zone to type times in, and how many residents an email of each kind would go to now.</summary>
public sealed record PostOptionsDto(string TimeZoneId, int AnnouncementRecipients, int EventRecipients);

/// <summary>How far the emails of one post are.</summary>
public sealed record PostMailProgressDto(int Total, int Sent, int Failed, int Remaining);

/// <param name="PublishedAt">The moment of <paramref name="PublishAt"/>.</param>
public sealed record AnnouncementDetailDto(Guid Id, string Status, int Version, string Title, string Body, string Category, bool Pinned,
    string? PublishAt, DateTimeOffset? PublishedAt, string AuthorName, string TimeZoneId, bool EmailResidents, int? EmailedCount,
    PostMailProgressDto? Emails = null);

/// <param name="EventDate">The moment of <paramref name="StartsAt"/>.</param>
/// <param name="Notified">After a change: how many people who are going get an email about it.</param>
public sealed record EventDetailDto(Guid Id, string Status, int Version, string Title, string StartsAt, DateTimeOffset EventDate, string Category, string Location,
    string Description, bool RsvpEnabled, int Going, string? PublishAt, DateTimeOffset? PublishedAt, string AuthorName, string TimeZoneId, bool EmailResidents, int? EmailedCount,
    PostMailProgressDto? Emails = null, int Notified = 0);
