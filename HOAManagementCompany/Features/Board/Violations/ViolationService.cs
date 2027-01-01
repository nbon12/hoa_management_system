using System.Security.Claims;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Board.Posts;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Features.Residents;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Violations;

// <!-- REPOWISE:START domain=violations -->
// The life of a violation (041). Every change goes through Add, which takes the next version and writes the history
// entry with its author in the same transaction, so no status can change without one (FR-003, FR-004). Changes run
// under the community lock, where the caller's role is decided again.
// <!-- REPOWISE:END -->
public sealed class ViolationService(ApplicationDbContext db, ICommunityScopeResolver scope, ViolationPhotoStore photoStore, ViolationMail mail,
    OutboxDispatcher dispatcher, TimeProvider clock, ILogger<ViolationService> logger)
{
    public const int MaxPhotos = 10;
    public const int MaxReplyPhotos = 5;
    public const int MaxPhotosInAll = 100;

    /// <summary>Records a violation and emails the owner (US1). Sent twice with the same id, it is recorded once.</summary>
    public async Task<Guid> RecordAsync(ClaimsPrincipal user, Guid communityId, ViolationInput input, IFormCollection form, CancellationToken ct)
    {
        var i = ViolationRules.Clean(input);
        if (i.Id == Guid.Empty)
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("id", "Send an id for the new violation."));
        // Before any check or upload: a retry after a lost answer must not be told that nothing was saved.
        if (await RecordedBeforeAsync(i.Id, communityId, ct)) return i.Id;
        var status = await db.Communities.Where(c => c.Id == communityId).Select(c => c.Status).SingleAsync(ct);
        if (status == CommunityStatus.Onboarding)
            throw CompanyErrors.CommunityNotActive("This community isn't live yet, so its owners can't see or answer a violation. Mark it Active first.");

        var errors = new List<CompanyErrors.FieldError>();
        var home = await db.Properties.Where(p => p.Id == i.HomeId && p.CommunityId == communityId).Select(p => new { p.Status }).FirstOrDefaultAsync(ct);
        if (home is null) errors.Add(new("homeId", "Choose a home."));
        errors.AddRange(ViolationRules.Check(i, (await CommunityTime.ForAsync(db, communityId, ct)).Day(clock.GetUtcNow())));
        var photos = await ViolationPhotoStore.CheckAsync(form, MaxPhotos, errors, ct);
        ViolationRules.Refuse(errors);

        var actor = HomeService.Actor(user);
        var entryId = Guid.NewGuid();
        await photoStore.SaveWithAsync(communityId, i.Id, entryId, photos, rows => WriteAsync(user, communityId, async now =>
        {
            if (await RecordedBeforeAsync(i.Id, communityId, ct)) return true;
            // Read again under the lock, which retiring a home takes too.
            if (await db.Properties.AnyAsync(p => p.Id == i.HomeId && p.Status == PropertyStatuses.Retired, ct))
                throw CompanyErrors.HomeRetired("This home is retired, so a violation can't be recorded there. Bring it back first.");

            var violation = new Violation
            {
                Id = i.Id, CommunityId = communityId, PropertyId = i.HomeId!.Value, Category = ViolationRules.ParseCategory(i.Category)!.Value,
                Title = i.Title!, RuleCited = i.RuleCited, Description = i.Description, DueDate = ViolationRules.ParseDay(i.FixBy), Status = ViolationStatus.Open,
                IssuedDate = (await CommunityTime.ForAsync(db, communityId, ct)).Day(now), CreatedAt = now,
            };
            db.Violations.Add(violation);
            var entry = await AddAsync(violation, entryId, ViolationEventKind.Recorded, actor, now, rows(), ct);
            entry.DueDate = violation.DueDate;
            await mail.QueueForOwnerAsync(violation, entry, ct);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct), ct);
        await dispatcher.DispatchPendingAsync(ct);
        return i.Id;
    }

    /// <summary>True if this community has the violation already. An id of another community is refused.</summary>
    private async Task<bool> RecordedBeforeAsync(Guid id, Guid communityId, CancellationToken ct) =>
        await db.Violations.Where(v => v.Id == id).Select(v => (Guid?)v.CommunityId).FirstOrDefaultAsync(ct) is { } owner
        && (owner == communityId ? true : throw CompanyErrors.Forbidden());

    // ── What a manager does next (US3) ───────────────────────────────────────

    public Task MessageAsync(ClaimsPrincipal user, ViolationMessageInput input, CancellationToken ct)
    {
        var message = ViolationRules.Text(input.Message);
        Refuse(ViolationRules.Words("message", message, ViolationRules.TextMax, "Write a message.", "Message"),
            input.Id == Guid.Empty ? new("id", "Send an id for the new message.") : null);
        return ChangeAsync(user, input, ViolationEventKind.Message, input.Id, (violation, _) => RequireOpen(violation), (_, entry, _) => entry.Text = message, ct);
    }

    public async Task ChangeFixByAsync(ClaimsPrincipal user, FixByInput input, CancellationToken ct)
    {
        var today = await TodayAsync(input.CommunityId, ct);
        Refuse(ViolationRules.CheckFixBy(ViolationRules.Text(input.FixBy), today), Note("note", input.Note), Opened(input.Version));
        await ChangeAsync(user, input, ViolationEventKind.FixByChanged, Guid.NewGuid(), (violation, day) =>
        {
            RequireOpen(violation);
            RequireVersion(violation, input.Version);
            if (violation.DueDate == day) Refuse(new CompanyErrors.FieldError("fixBy", "This is already the date. Choose another one."));
        }, (violation, entry, day) =>
        {
            (entry.PreviousDueDate, entry.DueDate, entry.Text) = (violation.DueDate, day, ViolationRules.Text(input.Note));
            violation.DueDate = day;
        }, ct, ViolationRules.ParseDay(ViolationRules.Text(input.FixBy)));
    }

    public async Task CloseAsync(ClaimsPrincipal user, CloseInput input, CancellationToken ct)
    {
        Refuse(Note("note", input.Note), Opened(input.Version));
        var today = await TodayAsync(input.CommunityId, ct);
        await ChangeAsync(user, input, ViolationEventKind.Closed, Guid.NewGuid(), (violation, _) =>
        {
            RequireOpen(violation);
            RequireVersion(violation, input.Version);
        }, (violation, entry, _) =>
        {
            entry.Text = ViolationRules.Text(input.Note);
            (violation.Status, violation.ResolvedDate) = (ViolationStatus.Closed, today);
        }, ct);
    }

    public async Task ReopenAsync(ClaimsPrincipal user, ReopenInput input, CancellationToken ct)
    {
        var today = await TodayAsync(input.CommunityId, ct);
        var reason = ViolationRules.Text(input.Reason);
        Refuse(ViolationRules.Words("reason", reason, ViolationRules.TextMax, "Say why you are reopening it.", "Reason"),
            ViolationRules.CheckFixBy(ViolationRules.Text(input.FixBy), today), Opened(input.Version));
        await ChangeAsync(user, input, ViolationEventKind.Reopened, Guid.NewGuid(), (violation, _) =>
        {
            if (violation.Status == ViolationStatus.Open) throw Changed();
            RequireVersion(violation, input.Version);
        }, (violation, entry, day) =>
        {
            (entry.PreviousDueDate, entry.DueDate, entry.Text) = (violation.DueDate, day, reason);
            (violation.Status, violation.ResolvedDate, violation.DueDate) = (ViolationStatus.Open, null, day);
        }, ct, ViolationRules.ParseDay(ViolationRules.Text(input.FixBy)));
    }

    /// <summary>One change by a manager: refuses it, or applies it with its history entry and the owner's email, all or nothing.</summary>
    private async Task ChangeAsync(ClaimsPrincipal user, ViolationAction route, ViolationEventKind kind, Guid entryId, Action<Violation, DateOnly?> check,
        Action<Violation, ViolationEvent, DateOnly?> apply, CancellationToken ct, DateOnly? day = null)
    {
        await WriteAsync(user, route.CommunityId, async now =>
        {
            var violation = await db.Violations.FirstOrDefaultAsync(v => v.Id == route.ViolationId && v.CommunityId == route.CommunityId, ct)
                ?? throw CompanyErrors.Forbidden();
            if (await AlreadyAddedAsync(violation.Id, entryId, HomeService.Actor(user), ct)) return true;
            check(violation, day);
            var entry = await AddAsync(violation, entryId, kind, HomeService.Actor(user), now, [], ct);
            apply(violation, entry, day);
            await mail.QueueForOwnerAsync(violation, entry, ct);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
        await dispatcher.DispatchPendingAsync(ct);
    }

    // ── What a resident of the home answers (US2) ────────────────────────────

    /// <summary>Adds a reply and emails the managers. Sent twice with the same id, it is added once.</summary>
    /// <param name="home">The caller's home, checked already. It is checked again under the lock.</param>
    public async Task ReplyAsync(ResidentContext home, Guid violationId, Guid entryId, string? text, bool saysFixed, IFormCollection form, CancellationToken ct)
    {
        // Before any check or upload: a retry after a lost answer must not be told that nothing was saved.
        if (await AlreadyAddedAsync(violationId, entryId, home.UserId, ct)) return;
        var message = ViolationRules.Text(text);
        var errors = new List<CompanyErrors.FieldError>();
        if (entryId == Guid.Empty) errors.Add(new("id", "Send an id for the new reply."));
        if (message is { Length: > ViolationRules.TextMax }) errors.Add(new("message", $"Message can be at most {ViolationRules.TextMax:N0} characters."));
        var photos = await ViolationPhotoStore.CheckAsync(form, MaxReplyPhotos, errors, ct);
        if (errors.Count == 0 && message is null && photos.Count == 0) errors.Add(new("message", "Write a message or add a photo."));
        ViolationRules.Refuse(errors);

        await photoStore.SaveWithAsync(home.CommunityId, violationId, entryId, photos, rows => CommunityLocks.RunAsync(db, home.CommunityId, async () =>
        {
            await ResidentAccess.RecheckAsync(db, home.UserId, home.PropertyId, ResidentOperation.Write, ct);
            var violation = await db.Violations.SingleAsync(v => v.Id == violationId, ct);
            if (await AlreadyAddedAsync(violationId, entryId, home.UserId, ct)) return true;
            RequireOpen(violation);
            if (photos.Count > 0 && await db.ViolationPhotos.CountAsync(p => p.ViolationId == violationId, ct) + photos.Count > MaxPhotosInAll)
                Refuse(new CompanyErrors.FieldError("photos", $"A violation can have at most {MaxPhotosInAll} photos."));
            var entry = await AddAsync(violation, entryId, ViolationEventKind.Replied, home.UserId, clock.GetUtcNow(), rows(), ct);
            (entry.Text, entry.SaysFixed) = (message, saysFixed);
            await mail.QueueForManagersAsync(violation, entry, photos.Count, ct);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct), ct);
        await dispatcher.DispatchPendingAsync(ct);
    }

    // ── Shared ───────────────────────────────────────────────────────────────

    /// <summary>True if this entry was saved before. An id that somebody used elsewhere is refused.</summary>
    private async Task<bool> AlreadyAddedAsync(Guid violationId, Guid entryId, string actor, CancellationToken ct) =>
        await db.ViolationEvents.Where(e => e.Id == entryId).Select(e => new { e.ViolationId, e.AuthorUserId }).FirstOrDefaultAsync(ct) is { } same
        && (same.ViolationId == violationId && same.AuthorUserId == actor ? true : throw Changed());

    private async Task<DateOnly> TodayAsync(Guid communityId, CancellationToken ct) => (await CommunityTime.ForAsync(db, communityId, ct)).Day(clock.GetUtcNow());

    private static CompanyErrors.FieldError? Note(string field, string? note) =>
        ViolationRules.Text(note) is { Length: > ViolationRules.TextMax } ? new(field, $"Note can be at most {ViolationRules.TextMax:N0} characters.") : null;

    private static CompanyErrors.FieldError? Opened(int? version) => version is null ? new("version", "Send the version you opened.") : null;

    private static void Refuse(params CompanyErrors.FieldError?[] errors) => ViolationRules.Refuse(errors.OfType<CompanyErrors.FieldError>());

    private static void RequireOpen(Violation violation)
    {
        if (violation.Status == ViolationStatus.Closed)
            throw new DomainException("VIOLATION_CLOSED", "This violation is closed.", StatusCodes.Status409Conflict);
    }

    private static void RequireVersion(Violation violation, int? opened)
    {
        if (violation.Version != opened) throw Changed();
    }

    private static DomainException Changed() => new("VIOLATION_CHANGED",
        "The owner replied, or someone changed this, after you opened it. Reload it to see what is new.", StatusCodes.Status409Conflict);

    /// <summary>Takes the violation's next step: its version goes up by one, and the history gets the entry for it. The caller saves.</summary>
    private async Task<ViolationEvent> AddAsync(Violation violation, Guid entryId, ViolationEventKind kind, string actor, DateTimeOffset now,
        IEnumerable<ViolationPhoto> photos, CancellationToken ct)
    {
        var name = await db.Users.Where(u => u.Id == actor).Select(u => u.FirstName + " " + u.LastName).SingleAsync(ct);
        var entry = new ViolationEvent
        {
            Id = entryId, ViolationId = violation.Id, Number = ++violation.Version, Kind = kind, AuthorUserId = actor,
            AuthorName = string.IsNullOrWhiteSpace(name) ? "Unnamed person" : name.Trim() is { Length: > 200 } full ? full[..200] : name.Trim(), CreatedAt = now,
        };
        db.ViolationEvents.Add(entry);
        var added = photos.ToList();
        db.ViolationPhotos.AddRange(added);
        CompanyLog.ViolationChange(logger, actor, violation.CommunityId, violation.Id, kind.ToString(), added.Count, now);
        return entry;
    }

    private Task<T> WriteAsync<T>(ClaimsPrincipal user, Guid communityId, Func<DateTimeOffset, Task<T>> body, CancellationToken ct) =>
        CommunityLocks.RunAsync(db, communityId, async () =>
        {
            // A role that ended or an archive that committed while this request waited for the lock wins.
            if (BoardHttp.RefusalFor(await scope.DecideAsync(user, communityId, CommunityCapability.ManageViolations, ScopeOperation.Write, ct)) is { } refusal)
                throw refusal;
            return await body(clock.GetUtcNow());
        }, ct);
}
