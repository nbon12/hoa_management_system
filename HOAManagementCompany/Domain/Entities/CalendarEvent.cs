using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Domain.Entities;

public class CalendarEvent : IPost
{
    public Guid Id { get; set; }
    public Guid CommunityId { get; set; }
    public Community Community { get; set; } = null!;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTimeOffset EventDate { get; set; }
    public string? Location { get; set; }
    public EventCategory Category { get; set; }
    public bool RsvpEnabled { get; set; }

    /// <summary>Unused since 040: the number going is counted from <see cref="Rsvps"/>. Kept so that an older revision keeps running.</summary>
    public int RsvpCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>The name of whoever added it, as on announcements. Empty on events from before 040.</summary>
    public string AuthorName { get; set; } = string.Empty;

    public DateTimeOffset? PublishedAt { get; set; }
    public int Version { get; set; } = 1;
    public string? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? UpdatedByUserId { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
    public string? RemovedByUserId { get; set; }
    public bool EmailResidents { get; set; }
    public DateTimeOffset? EmailedAt { get; set; }
    public int? EmailedCount { get; set; }

    public ICollection<EventRsvp> Rsvps { get; set; } = [];
}
