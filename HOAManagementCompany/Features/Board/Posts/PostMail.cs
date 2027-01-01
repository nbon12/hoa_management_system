using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Invitations;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Posts;

public static class PostMailKinds
{
    public const string Announcement = "post_announcement";
    public const string Event = "post_event";

    // To the people who are going. They always get these (FR-013), so IPostMailPreferences isn't asked.
    public const string EventChanged = "post_event_changed";
    public const string EventRemoved = "post_event_removed";
}

/// <summary>
/// Seam for spec 043 (chunk M09): which of these people want an email of this kind (040 FR-013). It works on a
/// query, so that counting and sending always agree. Until 043 lands, everyone gets them.
/// </summary>
public interface IPostMailPreferences
{
    /// <param name="kind"><see cref="PostMailKinds.Announcement"/> or <see cref="PostMailKinds.Event"/>.</param>
    IQueryable<ApplicationUser> WhoWant(IQueryable<ApplicationUser> residents, Guid communityId, string kind);
}

public sealed class EveryoneWantsPostMail : IPostMailPreferences
{
    public IQueryable<ApplicationUser> WhoWant(IQueryable<ApplicationUser> residents, Guid communityId, string kind) => residents;
}

// <!-- REPOWISE:START domain=posts -->
// Emails about announcements and events (040 US3). Queue adds the outbox rows in the caller's transaction,
// together with the mark that the post was emailed, so a post is mailed once whatever is retried. Nothing is
// sent here: OutboxDispatcher sends rows that have a PostId only when asked to, apart from receipts and alerts.
// <!-- REPOWISE:END -->
public sealed class PostMail(ApplicationDbContext db, IPostMailPreferences preferences, AppLinks links)
{
    public const int DailyLimit = 10;
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);

    /// <summary>People with a current home in the community, each once. Nobody while it isn't Active.</summary>
    public IQueryable<ApplicationUser> Residents(Guid communityId) => db.Users.Where(u => u.Email != null && u.Email != ""
        && u.UserProperties.Any(up => up.Property.CommunityId == communityId && up.Property.Status != PropertyStatuses.Retired
            && up.Property.Community.Status == CommunityStatus.Active));

    public Task<int> CountRecipientsAsync(Guid communityId, string kind, CancellationToken ct) =>
        preferences.WhoWant(Residents(communityId), communityId, kind).CountAsync(ct);

    /// <summary>Queues the email of a post that is published and waits for one. The caller saves, under the community lock.</summary>
    public async Task QueueAsync(IPost post, CommunityTime time, DateTimeOffset now, CancellationToken ct)
    {
        if (!post.EmailResidents || post.EmailedAt is not null || post.RemovedAt is not null || !(post.PublishedAt <= now))
            return;
        var kind = post is CalendarEvent ? PostMailKinds.Event : PostMailKinds.Announcement;
        var people = await preferences.WhoWant(Residents(post.CommunityId), post.CommunityId, kind).Select(u => new { u.Id, u.Email }).ToListAsync(ct);
        var (subject, body) = Render(post, await CommunityNameAsync(post.CommunityId, ct), time);
        foreach (var person in people)
            db.OutboxMessages.Add(new OutboxMessage
            {
                Kind = kind, RecipientUserId = person.Id, PostId = post.Id, DedupKey = $"post:{post.Id}:published:{person.Id}",
                PayloadJson = JsonSerializer.Serialize(new AlertMessage(person.Email!, subject, body)),
            });
        (post.EmailedAt, post.EmailedCount) = (now, people.Count);
    }

    /// <summary>
    /// Writes the emails that are still waiting again, after the post was changed: they can wait out an outage for
    /// hours, and must not tell people an old time. The caller saves, under the community lock.
    /// </summary>
    public async Task RefreshAsync(IPost post, CommunityTime time, CancellationToken ct)
    {
        var waiting = await db.OutboxMessages.Where(m => m.PostId == post.Id && m.Status == OutboxStatus.Pending
            && (m.Kind == PostMailKinds.Announcement || m.Kind == PostMailKinds.Event)).ToListAsync(ct);
        if (waiting.Count == 0)
            return;
        var (subject, body) = Render(post, await CommunityNameAsync(post.CommunityId, ct), time);
        foreach (var message in waiting)
        {
            var to = JsonSerializer.Deserialize<AlertMessage>(message.PayloadJson)!.Target;
            message.PayloadJson = JsonSerializer.Serialize(new AlertMessage(to, subject, body));
        }
    }

    /// <summary>Gives up on waiting emails about events that have started: nobody can use them any more.</summary>
    public Task<int> ExpireAsync(DateTimeOffset now, CancellationToken ct) =>
        db.OutboxMessages.Where(m => m.Status == OutboxStatus.Pending && m.PostId != null
                && db.CalendarEvents.Any(e => e.Id == m.PostId && e.EventDate <= now))
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, OutboxStatus.Failed).SetProperty(m => m.LastError, "The event had started."), ct);

    /// <summary>
    /// Queues an email to the people who are going to a published event that hasn't started: it moved, or it won't take
    /// place. The caller saves, under the community lock. Returns how many get one.
    /// </summary>
    /// <param name="changed">Names of the fields that changed. Null when the event was removed.</param>
    public async Task<int> QueueForGoingAsync(CalendarEvent e, IReadOnlyCollection<string>? changed, CommunityTime time, DateTimeOffset now, CancellationToken ct)
    {
        var moved = changed?.Where(f => f is "startsAt" or "location").ToArray();
        if (moved is { Length: 0 } || !(e.PublishedAt <= now) || e.EventDate <= now)
            return 0;
        var people = await db.Users.Where(u => u.Email != null && u.Email != "" && db.Going().Any(r => r.EventId == e.Id && r.UserId == u.Id))
            .Select(u => new { u.Id, u.Email }).ToListAsync(ct);
        if (people.Count == 0)
            return 0;
        var community = await CommunityNameAsync(e.CommunityId, ct);
        var when = LocalTimeText.Format(e.EventDate, time.ZoneId);
        string Mark(string field) => moved!.Contains(field) ? " (changed)" : string.Empty;
        var (kind, subject, body) = moved is null
            ? (PostMailKinds.EventRemoved, $"{community}: {e.Title} won't take place",
                $"{community}\n\n{e.Title} won't take place. It was planned for {when}, at {e.Location}.\n\n"
                + "You get this email because you said you were going.\n")
            : (PostMailKinds.EventChanged, $"{community}: {e.Title} has changed",
                $"{community}\n\n{e.Title} has changed.\n\nWhen: {when}{Mark("startsAt")}\nWhere: {e.Location}{Mark("location")}\n\n"
                + $"You said you are going. If you can't come now, change your answer on the calendar: {links.Link("/app/community/calendar")}\n");
        foreach (var person in people)
            db.OutboxMessages.Add(new OutboxMessage
            {
                Kind = kind, RecipientUserId = person.Id, PostId = e.Id, DedupKey = $"post:{e.Id}:v{e.Version}:{person.Id}",
                PayloadJson = JsonSerializer.Serialize(new AlertMessage(person.Email!, subject, body)),
            });
        return people.Count;
    }

    /// <summary>Refuses an eleventh emailed post in any 24 hours that include this one's publishing time (FR-012).</summary>
    public async Task RequireWithinLimitAsync(IPost post, CancellationToken ct)
    {
        if (!post.EmailResidents || post.EmailedAt is not null || post.PublishedAt is not { } at)
            return;
        var (from, to) = (at - Day, at + Day);
        var times = await Emailed(db.Announcements).Concat(Emailed(db.CalendarEvents)).ToListAsync(ct);
        times.Add(at);
        if (times.Where(start => start <= at).Any(start => times.Count(t => t >= start && t < start + Day) > DailyLimit))
            throw new DomainException("POST_EMAIL_LIMIT",
                $"This wasn't saved. Residents can be emailed about {DailyLimit} posts a day, and {DailyLimit} are already planned for that day. "
                + "Untick “Also email it to residents”, or choose a later day.", StatusCodes.Status409Conflict);

        // A removed post counts once its emails went out.
        IQueryable<DateTimeOffset> Emailed<T>(IQueryable<T> posts) where T : class, IPost => posts
            .Where(p => p.CommunityId == post.CommunityId && p.Id != post.Id && p.EmailResidents && (p.RemovedAt == null || p.EmailedAt != null)
                && p.PublishedAt > from && p.PublishedAt < to)
            .Select(p => p.PublishedAt!.Value);
    }

    /// <summary>Stops the emails of a removed post that haven't gone out. One that is being sent right now still goes.</summary>
    public Task<int> StopAsync(Guid postId, CancellationToken ct) =>
        db.OutboxMessages.Where(m => m.PostId == postId && m.Status == OutboxStatus.Pending).ExecuteDeleteAsync(ct);

    /// <summary>Stops all waiting emails about a community's posts. Called when it is archived.</summary>
    public Task<int> StopAllAsync(Guid communityId, CancellationToken ct) =>
        db.OutboxMessages.Where(m => m.Status == OutboxStatus.Pending && m.PostId != null
            && (db.Announcements.Any(a => a.Id == m.PostId && a.CommunityId == communityId)
                || db.CalendarEvents.Any(e => e.Id == m.PostId && e.CommunityId == communityId))).ExecuteDeleteAsync(ct);

    /// <summary>How far the email to all residents is. Null if there was none.</summary>
    public async Task<PostMailProgressDto?> ProgressAsync(Guid postId, CancellationToken ct)
    {
        var counts = await db.OutboxMessages
            .Where(m => m.PostId == postId && (m.Kind == PostMailKinds.Announcement || m.Kind == PostMailKinds.Event)).GroupBy(m => m.Status)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        return counts.Count == 0 ? null : new PostMailProgressDto(counts.Values.Sum(), counts.GetValueOrDefault(OutboxStatus.Sent),
            counts.GetValueOrDefault(OutboxStatus.Failed), counts.GetValueOrDefault(OutboxStatus.Pending));
    }

    private async Task<string> CommunityNameAsync(Guid communityId, CancellationToken ct) =>
        await db.Communities.Where(c => c.Id == communityId).Select(c => c.CommunityName == "" ? c.LegalName : c.CommunityName).FirstAsync(ct);

    private (string Subject, string Body) Render(IPost post, string community, CommunityTime time)
    {
        var b = new StringBuilder();
        b.AppendLine(community).AppendLine().AppendLine(post.Title).AppendLine();
        if (post is CalendarEvent e)
        {
            b.AppendLine($"When: {LocalTimeText.Format(e.EventDate, time.ZoneId)}");
            b.AppendLine($"Where: {e.Location}");
            if (!string.IsNullOrEmpty(e.Description)) b.AppendLine().AppendLine(e.Description);
            b.AppendLine().AppendLine($"{(e.RsvpEnabled ? "Are you coming? Answer on the calendar" : "See the calendar")}: {links.Link("/app/community/calendar")}");
        }
        else if (post is Announcement a)
        {
            b.AppendLine(a.Body).AppendLine();
            b.AppendLine($"Posted by {a.AuthorName}, {a.AuthorRole}");
            b.AppendLine($"See all announcements: {links.Link("/app/community/announcements")}");
        }
        b.AppendLine().AppendLine($"You get this email because you are a resident of {community}.");
        return ($"{community}: {post.Title}", b.ToString());
    }
}
