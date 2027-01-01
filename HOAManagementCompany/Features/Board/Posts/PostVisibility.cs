using HOAManagementCompany.Domain.Entities;

namespace HOAManagementCompany.Features.Board.Posts;

public static class PostVisibility
{
    /// <summary>
    /// What residents may see (040 FR-004): published by <paramref name="now"/> and not removed. Every
    /// resident query on announcements or events must go through this.
    /// </summary>
    public static IQueryable<T> VisibleToResidents<T>(this IQueryable<T> posts, DateTimeOffset now) where T : class, IPost =>
        posts.Where(p => p.RemovedAt == null && p.PublishedAt != null && p.PublishedAt <= now);
}
