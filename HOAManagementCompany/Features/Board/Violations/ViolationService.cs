using System.Security.Claims;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Board.Posts;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Payments.Alerts;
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
