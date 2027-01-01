using System.Linq.Expressions;
using System.Security.Claims;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Posts;

// <!-- REPOWISE:START domain=posts -->
// Announcements and events as their editors see them (040): list, read, write, change and remove. The
// caller has authorized the request; a write decides again under the community lock. A post's status is
// never stored: it follows from PublishedAt and the clock. Residents read through CommunityService and
// PostVisibility instead.
// <!-- REPOWISE:END -->
public sealed class PostService(ApplicationDbContext db, ICommunityScopeResolver scope, PostMail mail, OutboxDispatcher dispatcher, TimeProvider clock, ILogger<PostService> logger)
{
    /// <summary>One announcement or event, in the shape both tables are listed in.</summary>
    private sealed class Row
    {
        public Guid Id { get; init; }
        public bool IsEvent { get; init; }
        public string Title { get; init; } = string.Empty;
        public DateTimeOffset? PublishedAt { get; init; }
        public DateTimeOffset Date { get; init; }
        public bool Pinned { get; init; }
        public bool Asks { get; init; }
    }

    public async Task<PostsResponse> ListAsync(PostsQuery q, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var search = string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim().ToLowerInvariant();
        if (search is { Length: > 100 })
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("search", "Search can be at most 100 characters."));
        Expression<Func<Row, bool>> filter = q.Filter switch
        {
            null or "" or "all" => _ => true,
            PostStatus.Published => r => r.PublishedAt <= now,
            PostStatus.Scheduled => r => r.PublishedAt > now,
            PostStatus.Draft => r => r.PublishedAt == null,
            _ => throw CompanyErrors.Validation(new CompanyErrors.FieldError("filter", "filter must be all, published, scheduled or draft.")),
        };
        if (q.Sort is not (null or "" or "date" or "title"))
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("sort", "sort must be date or title."));
        if (q.Dir is not (null or "" or "asc" or "desc"))
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("dir", "dir must be asc or desc."));
        var (limit, offset) = Paging.Normalize(q.Limit, q.Offset);

        var rows = db.Announcements.Where(a => a.CommunityId == q.CommunityId && a.RemovedAt == null)
            .Select(a => new Row
            {
                Id = a.Id, IsEvent = false, Title = a.Title, PublishedAt = a.PublishedAt,
                Date = a.PublishedAt ?? a.UpdatedAt, Pinned = a.Pinned, Asks = false,
            })
            .Concat(db.CalendarEvents.Where(e => e.CommunityId == q.CommunityId && e.RemovedAt == null)
                .Select(e => new Row
                {
                    Id = e.Id, IsEvent = true, Title = e.Title, PublishedAt = e.PublishedAt,
                    Date = e.EventDate, Pinned = false, Asks = e.RsvpEnabled,
                }));
        // The counts ignore the search and the filter, so the filters always show the whole community.
        var counts = await rows.GroupBy(_ => 1).Select(g => new PostCounts(
            g.Count(), g.Count(r => r.PublishedAt <= now), g.Count(r => r.PublishedAt > now), g.Count(r => r.PublishedAt == null))).FirstOrDefaultAsync(ct)
            ?? new PostCounts(0, 0, 0, 0);

        var matches = rows.Where(filter);
        if (search is not null)
            matches = matches.Where(r => r.Title.ToLower().Contains(search));
        var total = await matches.CountAsync(ct);
        var ordered = (q.Sort == "title", q.Dir == "asc") switch
        {
            (true, false) => matches.OrderByDescending(r => EF.Functions.Collate(r.Title, "natural_sort")),
            (true, true) => matches.OrderBy(r => EF.Functions.Collate(r.Title, "natural_sort")),
            (false, true) => matches.OrderBy(r => r.Date),
            _ => matches.OrderByDescending(r => r.Date),
        };
        var page = await ordered.ThenBy(r => r.Id).Skip(offset).Take(limit).ToListAsync(ct);
        var events = page.Where(r => r.IsEvent).Select(r => r.Id).ToList();
        var going = await db.Going().Where(r => events.Contains(r.EventId))
            .GroupBy(r => r.EventId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

        var time = await CommunityTime.ForAsync(db, q.CommunityId, ct);
        return new PostsResponse(
            page.Select(r => new PostRowDto(r.Id, r.IsEvent ? "event" : "announcement", r.Title, PostStatus.Of(r.PublishedAt, now), r.Date, r.PublishedAt,
                r.Pinned, going.TryGetValue(r.Id, out var count) ? count : r.Asks ? 0 : null)).ToList(),
            total, limit, offset, counts, time.ZoneId);
    }

    public async Task<PostOptionsDto> OptionsAsync(Guid communityId, CancellationToken ct) =>
        new((await CommunityTime.ForAsync(db, communityId, ct)).ZoneId,
            await mail.CountRecipientsAsync(communityId, PostMailKinds.Announcement, ct),
            await mail.CountRecipientsAsync(communityId, PostMailKinds.Event, ct));

    /// <summary>
    /// Sends the waiting emails of one post for a few seconds (FR-010). The app calls this until none remain, because
    /// Cloud Run gives a request no CPU once it has answered. The job sends what is left if the app is closed.
    /// </summary>
    public async Task<PostMailProgressDto> SendMailAsync(Guid communityId, Guid postId, CancellationToken ct)
    {
        if (!await db.Announcements.AnyAsync(p => p.Id == postId && p.CommunityId == communityId, ct)
            && !await db.CalendarEvents.AnyAsync(p => p.Id == postId && p.CommunityId == communityId, ct))
            throw CompanyErrors.Forbidden();
        await dispatcher.DispatchPostsAsync(postId, TimeSpan.FromSeconds(5), ct);
        // Progress is about the email to all residents. What remains also counts the ones to people who are going.
        var remaining = await db.OutboxMessages.CountAsync(m => m.PostId == postId && m.Status == OutboxStatus.Pending, ct);
        return (await mail.ProgressAsync(postId, ct) ?? new PostMailProgressDto(0, 0, 0, 0)) with { Remaining = remaining };
    }

    // ── Announcements ────────────────────────────────────────────────────────

    public async Task<AnnouncementDetailDto> GetAnnouncementAsync(Guid communityId, Guid id, CancellationToken ct) =>
        Map(await FindAsync(db.Announcements.AsNoTracking(), communityId, id, ct), await CommunityTime.ForAsync(db, communityId, ct))
            with { Emails = await mail.ProgressAsync(id, ct) };

    public Task<AnnouncementDetailDto> SaveAnnouncementAsync(ClaimsPrincipal user, AnnouncementInput input, bool isNew, CancellationToken ct)
    {
        var p = PostRules.Clean(input);
        return SaveAsync(user, p, isNew, db.Announcements, (post, time, now) =>
        {
            Refuse(PostRules.Check(Settled(post, p, now), IsDraft(post, p, now)).Concat(PublishTimes(post, p, null, time, now)));
            var changed = new List<string>();
            Set(changed, "title", p.Title!, post.Title, v => post.Title = v);
            Set(changed, "body", p.Body!, post.Body, v => post.Body = v);
            Set(changed, "category", Enum.Parse<AnnouncementCategory>(p.Category!), post.Category, v => post.Category = v);
            Set(changed, "pinned", p.Pinned, post.Pinned, v => post.Pinned = v);
            return changed;
        }, (post, author) => (post.AuthorName, post.AuthorRole) = author, Map, ct);
    }

    public Task<PostRemovedDto> RemoveAnnouncementAsync(ClaimsPrincipal user, Guid communityId, Guid id, CancellationToken ct) =>
        RemoveAsync(user, db.Announcements, communityId, id, ct);

    // ── Events ───────────────────────────────────────────────────────────────

    public async Task<EventDetailDto> GetEventAsync(Guid communityId, Guid id, CancellationToken ct) =>
        await WithGoingAsync(Map(await FindAsync(db.CalendarEvents.AsNoTracking(), communityId, id, ct), await CommunityTime.ForAsync(db, communityId, ct)), ct)
            with { Emails = await mail.ProgressAsync(id, ct) };

    private async Task<EventDetailDto> WithGoingAsync(EventDetailDto e, CancellationToken ct) =>
        e with { Going = await db.Going().CountAsync(r => r.EventId == e.Id, ct) };

    public async Task<EventDetailDto> SaveEventAsync(ClaimsPrincipal user, EventInput input, bool isNew, CancellationToken ct)
    {
        var p = PostRules.Clean(input);
        var notified = 0;
        var saved = await SaveAsync(user, p, isNew, db.CalendarEvents, (post, time, now) =>
        {
            var typed = time.Parse(p.StartsAt);
            // The form shows whole minutes, so the same minute means the start wasn't touched: keep what is stored.
            var untouched = typed is not null && post.EventDate != default && time.ToText(typed) == time.ToText(post.EventDate);
            var startsAt = untouched ? post.EventDate : typed;
            // An event that is over, or a draft whose day has passed, can still be corrected (US2-AS3).
            var start = untouched && (IsPublished(post, now) || IsDraft(post, p, now)) ? null : PostRules.Start(startsAt, now);
            Refuse(PostRules.Check(Settled(post, p, now), IsDraft(post, p, now)).Concat(start is null ? PublishTimes(post, p, startsAt, time, now) : [start]));
            var changed = new List<string>();
            Set(changed, "title", p.Title!, post.Title, v => post.Title = v);
            Set(changed, "startsAt", startsAt!.Value, post.EventDate, v => post.EventDate = v);
            Set(changed, "category", Enum.Parse<EventCategory>(p.Category!), post.Category, v => post.Category = v);
            Set(changed, "location", p.Location!, post.Location ?? string.Empty, v => post.Location = v);
            Set(changed, "description", p.Description!, post.Description ?? string.Empty, v => post.Description = v);
            Set(changed, "rsvpEnabled", p.RsvpEnabled, post.RsvpEnabled, v => post.RsvpEnabled = v);
            return changed;
        }, (post, author) => post.AuthorName = author.Name, Map, ct,
            async (post, changed, time, now) => notified = await mail.QueueForGoingAsync(post, changed, time, now, ct));
        return await WithGoingAsync(saved, ct) with { Notified = notified };
    }

    /// <summary>One page of the people who are going, by name, each with their home in the community.</summary>
    public async Task<GoingResponse> GoingAsync(Guid communityId, Guid id, int? askedLimit, int? askedOffset, CancellationToken ct)
    {
        await FindAsync(db.CalendarEvents.AsNoTracking(), communityId, id, ct);
        var (limit, offset) = Paging.Normalize(askedLimit, askedOffset);
        var people = db.Users.Where(u => db.Going().Any(r => r.EventId == id && r.UserId == u.Id));
        var items = await people.OrderBy(u => u.FirstName + " " + u.LastName).ThenBy(u => u.Id).Skip(offset).Take(limit)
            .Select(u => new GoingDto((u.FirstName + " " + u.LastName).Trim(), u.UserProperties
                .Where(up => up.Property.CommunityId == communityId && up.Property.Status != PropertyStatuses.Retired)
                .OrderBy(up => up.Property.Address).Select(up => up.Property.Address).First()))
            .ToListAsync(ct);
        return new GoingResponse(items, await people.CountAsync(ct), limit, offset);
    }

    public Task<PostRemovedDto> RemoveEventAsync(ClaimsPrincipal user, Guid communityId, Guid id, CancellationToken ct) =>
        RemoveAsync(user, db.CalendarEvents, communityId, id, ct);

    // ── Shared by both kinds ─────────────────────────────────────────────────

    /// <param name="apply">Checks the input against the post as stored, sets its fields and returns the names of those that changed.</param>
    private async Task<TDto> SaveAsync<T, TDto>(ClaimsPrincipal user, PostInput p, bool isNew, IQueryable<T> posts,
        Func<T, CommunityTime, DateTimeOffset, List<string>> apply, Action<T, (string Name, string Role)> setAuthor,
        Func<T, CommunityTime, TDto> map, CancellationToken ct, Func<T, List<string>, CommunityTime, DateTimeOffset, Task>? tellPeople = null) where T : class, IPost, new()
    {
        if (!isNew && p.Version is null)
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("version", "Send the version you opened."));
        var actor = HomeService.Actor(user);
        // Chosen once: if the database connection drops after the commit, the lock runs the body again, and
        // it must find the post it already added.
        var newId = p.Id is { } given && given != Guid.Empty ? given : Guid.NewGuid();
        return await WriteAsync(user, p.CommunityId, async now =>
        {
            var time = await CommunityTime.ForAsync(db, p.CommunityId, ct);
            if (p.TimeZoneId is { Length: > 0 } shown && shown != time.ZoneId && (p is EventInput || p.Publish == PublishChoice.At))
                throw new DomainException("TIME_ZONE_CHANGED",
                    "The community's time zone changed while you were editing, so the times here may be wrong. Reload the page and check them.",
                    StatusCodes.Status409Conflict);
            var post = isNew
                ? await posts.FirstOrDefaultAsync(x => x.Id == newId, ct)
                : await FindAsync(posts, p.CommunityId, p.PostId, ct);
            var repeated = isNew && post is not null;
            if (repeated && (post!.CommunityId != p.CommunityId || post.RemovedAt is not null))
                throw CompanyErrors.Forbidden();
            if (!isNew && post!.Version != p.Version)
                throw Changed();

            var created = post is null;
            var wasPublished = post is not null && IsPublished(post, now);
            post ??= new T { Id = newId, CommunityId = p.CommunityId, CreatedByUserId = actor };
            var changed = apply(post, time, now);
            if (!IsPublished(post, now))
            {
                Set(changed, "emailResidents", p.EmailResidents ?? false, post.EmailResidents, v => post.EmailResidents = v);
                Set(changed, "publishedAt", p.Publish switch
                {
                    PublishChoice.Now => now,
                    PublishChoice.At => time.Parse(p.PublishAt),
                    _ => (DateTimeOffset?)null,
                }, post.PublishedAt, v => post.PublishedAt = v);
            }
            else if (post.EmailedAt is null && (p.EmailResidents == false || p.Publish == PublishChoice.Draft))
                // It came out while the form was open, and its emails aren't queued yet: they can still be called off.
                Set(changed, "emailResidents", false, post.EmailResidents, v => post.EmailResidents = v);
            // The same new post sent twice is saved once. Another text under its id is somebody's other copy.
            if (repeated)
                return changed.Count == 0 && post.EmailResidents == (p.EmailResidents ?? false) ? map(post, time) : throw Changed();
            if (!created && changed.Count == 0)
                return map(post, time);

            if (created)
            {
                setAuthor(post, await AuthorAsync(actor, p.CommunityId, ct));
                db.Add(post);
            }
            else
                post.Version++;
            (post.UpdatedAt, post.UpdatedByUserId) = (now, actor);
            await mail.RequireWithinLimitAsync(post, ct);
            if (post.EmailedAt is not null)
                await mail.RefreshAsync(post, time, ct);
            await mail.QueueAsync(post, time, now, ct);
            if (wasPublished && tellPeople is not null)
                await tellPeople(post, changed, time, now);
            await db.SaveChangesAsync(ct);
            CompanyLog.PostChange(logger, actor, p.CommunityId, post.Id, typeof(T).Name, created ? "Added" : "Changed",
                created ? null : string.Join(",", changed), PostStatus.Of(post.PublishedAt, now), now);
            return map(post, time);
        }, ct);
    }

    private async Task<PostRemovedDto> RemoveAsync<T>(ClaimsPrincipal user, IQueryable<T> posts, Guid communityId, Guid id, CancellationToken ct) where T : class, IPost =>
        await WriteAsync(user, communityId, async now =>
        {
            var post = await FindAsync(posts, communityId, id, ct);
            (post.RemovedAt, post.RemovedByUserId) = (now, HomeService.Actor(user));
            post.Version++;
            await mail.StopAsync(id, ct);
            var notified = post is CalendarEvent e
                ? await mail.QueueForGoingAsync(e, null, await CommunityTime.ForAsync(db, communityId, ct), now, ct) : 0;
            await db.SaveChangesAsync(ct);
            CompanyLog.PostChange(logger, HomeService.Actor(user), communityId, id, typeof(T).Name, "Removed", null, PostStatus.Of(post.PublishedAt, now), now);
            return new PostRemovedDto(notified);
        }, ct);

    /// <summary>A post of this community that isn't removed. Any other id is refused like a community the caller can't reach.</summary>
    private static async Task<T> FindAsync<T>(IQueryable<T> posts, Guid communityId, Guid id, CancellationToken ct) where T : class, IPost =>
        await posts.FirstOrDefaultAsync(p => p.Id == id && p.CommunityId == communityId && p.RemovedAt == null, ct) ?? throw CompanyErrors.Forbidden();

    private async Task<T> WriteAsync<T>(ClaimsPrincipal user, Guid communityId, Func<DateTimeOffset, Task<T>> body, CancellationToken ct) =>
        await CommunityLocks.RunAsync(db, communityId, async () =>
        {
            // A role that ended or an archive that committed while this request waited for the lock wins.
            if (BoardHttp.RefusalFor(await scope.DecideAsync(user, communityId, CommunityCapability.ManagePosts, ScopeOperation.Write, ct)) is { } refusal)
                throw refusal;
            return await body(Microseconds(clock.GetUtcNow()));
        }, ct);

    /// <summary>The name and role residents see. A manager who is also on the board writes as the manager.</summary>
    private async Task<(string Name, string Role)> AuthorAsync(string userId, Guid communityId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var name = await db.Users.Where(u => u.Id == userId).Select(u => u.FirstName + " " + u.LastName).FirstAsync(ct);
        var manager = await db.CommunityMemberships.AnyAsync(m => m.UserId == userId && m.CommunityId == communityId
            && m.Role == CommunityRole.CommunityManager && m.Status == MembershipStatus.Active && (m.EndDate == null || m.EndDate >= today), ct);
        return (name.Trim(), manager ? "Community Manager" : "Board Member");
    }

    /// <summary>The publishing choice means nothing once a post is published, so it isn't checked either.</summary>
    private static T Settled<T>(IPost post, T p, DateTimeOffset now) where T : PostInput =>
        IsPublished(post, now) ? p with { Publish = PublishChoice.Now } : p;

    private static bool IsPublished(IPost post, DateTimeOffset now) => post.PublishedAt <= now;

    private static bool IsDraft(IPost post, PostInput p, DateTimeOffset now) => p.Publish == PublishChoice.Draft && !IsPublished(post, now);

    private static IEnumerable<CompanyErrors.FieldError> PublishTimes(IPost post, PostInput p, DateTimeOffset? startsAt, CommunityTime time, DateTimeOffset now) =>
        IsPublished(post, now) ? [] : PostRules.Times(p.Publish, time.Parse(p.PublishAt), startsAt, now);

    private static void Set<T>(List<string> changed, string name, T next, T current, Action<T> apply)
    {
        if (EqualityComparer<T>.Default.Equals(next, current)) return;
        apply(next);
        changed.Add(name);
    }

    private static void Refuse(IEnumerable<CompanyErrors.FieldError> errors)
    {
        var problems = errors.ToArray();
        if (problems.Length > 0)
            throw CompanyErrors.Validation(problems);
    }

    private static DomainException Changed() => new("POST_CHANGED",
        "Someone else changed this after you opened it. Reload it to see their changes.", StatusCodes.Status409Conflict);

    /// <summary>The precision the database keeps, so that a stored time equals the one in memory.</summary>
    private static DateTimeOffset Microseconds(DateTimeOffset at) => new(at.UtcTicks / 10 * 10, TimeSpan.Zero);

    private AnnouncementDetailDto Map(Announcement a, CommunityTime time) => new(a.Id, PostStatus.Of(a.PublishedAt, clock.GetUtcNow()), a.Version,
        a.Title, a.Body, a.Category.ToString(), a.Pinned, time.ToText(a.PublishedAt), a.PublishedAt, a.AuthorName, time.ZoneId, a.EmailResidents, a.EmailedCount);

    private EventDetailDto Map(CalendarEvent e, CommunityTime time) => new(e.Id, PostStatus.Of(e.PublishedAt, clock.GetUtcNow()), e.Version,
        e.Title, time.ToText(e.EventDate)!, e.EventDate, e.Category.ToString(), e.Location ?? string.Empty, e.Description ?? string.Empty, e.RsvpEnabled,
        0, time.ToText(e.PublishedAt), e.PublishedAt, e.AuthorName, time.ZoneId, e.EmailResidents, e.EmailedCount);
}
