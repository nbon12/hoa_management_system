using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Infrastructure.Persistence;

namespace HOAManagementCompany.Features.Board.Posts;

public static class PostVisibility
{
    /// <summary>
    /// What residents may see (040 FR-004): published by <paramref name="now"/> and not removed. Every
    /// resident query on announcements or events must go through this.
    /// </summary>
    public static IQueryable<T> VisibleToResidents<T>(this IQueryable<T> posts, DateTimeOffset now) where T : class, IPost =>
        posts.Where(p => p.RemovedAt == null && p.PublishedAt != null && p.PublishedAt <= now);

    /// <summary>
    /// The answers that count (040 FR-014): "Going", from people who still have a current home in the event's
    /// community. Counts, names and emails all use this, so they always agree.
    /// </summary>
    public static IQueryable<EventRsvp> Going(this ApplicationDbContext db) =>
        db.EventRsvps.Where(r => r.Attending && db.UserProperties.Any(up => up.UserId == r.UserId
            && up.Property.CommunityId == r.Event.CommunityId && up.Property.Status != PropertyStatuses.Retired));
}
