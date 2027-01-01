using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Domain.Entities;

/// <summary>What announcements and events have in common (040): when residents see it, and who did what to it.</summary>
public interface IPost
{
    Guid Id { get; set; }
    Guid CommunityId { get; set; }
    string Title { get; set; }

    /// <summary>When residents start to see it. Null is a draft, later than now is scheduled.</summary>
    DateTimeOffset? PublishedAt { get; set; }

    /// <summary>Goes up with every change, so that a save from an older copy is refused.</summary>
    int Version { get; set; }
    string? CreatedByUserId { get; set; }
    DateTimeOffset UpdatedAt { get; set; }
    string? UpdatedByUserId { get; set; }

    /// <summary>Removed posts are kept for the record and shown to nobody.</summary>
    DateTimeOffset? RemovedAt { get; set; }
    string? RemovedByUserId { get; set; }

    /// <summary>Whether to email it to the residents when it is published.</summary>
    bool EmailResidents { get; set; }

    /// <summary>When that was settled, and for how many people. Null until then.</summary>
    DateTimeOffset? EmailedAt { get; set; }
    int? EmailedCount { get; set; }
}

public class Announcement : IPost
{
    public Guid Id { get; set; }
    public Guid CommunityId { get; set; }
    public Community Community { get; set; } = null!;
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTimeOffset? PublishedAt { get; set; }
    public AnnouncementCategory Category { get; set; }
    public bool Pinned { get; set; }
    public int LikeCount { get; set; }
    public int CommentCount { get; set; }
    public string AuthorName { get; set; } = string.Empty;
    public string? AuthorRole { get; set; }
    public string? ImageUrl { get; set; }

    public int Version { get; set; } = 1;
    public string? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? UpdatedByUserId { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
    public string? RemovedByUserId { get; set; }
    public bool EmailResidents { get; set; }
    public DateTimeOffset? EmailedAt { get; set; }
    public int? EmailedCount { get; set; }
}
