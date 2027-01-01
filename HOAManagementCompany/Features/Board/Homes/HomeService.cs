using System.Linq.Expressions;
using System.Security.Claims;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Invitations;
using HOAManagementCompany.Features.Payments;
using HOAManagementCompany.Features.Payments.Dues;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Homes;

public static class HomeAccess
{
    public const string HasAccess = "HasAccess";
    public const string Invited = "Invited";
    public const string InvitationExpired = "InvitationExpired";
    public const string NoResident = "NoResident";
}

public sealed record HomeDto(
    Guid HomeId, string AccountNumber, string Address, string City, string State, string Zip, string OwnerName, string? SecondOwner,
    string? OwnerEmail, decimal MonthlyDues, int DueDay, bool Retired, string Access);

public sealed record HomeCounts(int Current, int NoResident, int Invited, int Retired);

public sealed record HomesResponse(
    IReadOnlyList<HomeDto> Items, int Total, int Limit, int Offset, HomeCounts Counts, bool CanWrite);

public sealed record HomeDetailDto(HomeDto Home, bool CanWrite, decimal? Balance, bool Autopay, int OpenInvitations, bool SendsNow);

/// <summary>Who "Invite owners" would reach. <see cref="SendsNow"/> is false until the community is Active.</summary>
public sealed record OwnerInvitationsPreview(int Ready, int NoEmail, bool SendsNow);

public sealed record OwnerLeftOut(Guid HomeId, string Address, string Reason);

public sealed record OwnerInvitationsResult(int Invited, IReadOnlyList<OwnerLeftOut> LeftOut, Guid? Next);

// <!-- REPOWISE:START domain=homes -->
// Homes of one community (038): list, read, add and edit. The caller has authorized the request; a
// write decides again under the community lock, which also serializes the "already a home" check
// (FR-004), so two requests can't both add an address. Every query is scoped by CommunityId.
// <!-- REPOWISE:END -->
public sealed class HomeService(
    ApplicationDbContext db, ICommunityScopeResolver scope, LedgerService ledger, InvitationService invitations,
    PaymentService payments, CompanyEmailRenderer emails, TimeProvider clock, ILogger<HomeService> logger)
{
    public const int InviteBatch = 50;

    /// <summary>A home in the batch changed before its turn. It is neither invited nor left out.</summary>
    private sealed class NoLongerNeededException : Exception;

    /// <summary>A home with what decides its resident access. EF translates each member to a subquery.</summary>
    private sealed class Row
    {
        public required Domain.Entities.Property Home { get; init; }
        public Owner? Owner { get; init; }
        public bool HasResident { get; init; }
        public bool Invited { get; init; }
        public bool Expired { get; init; }
    }

    private static readonly Expression<Func<Row, bool>> Current = r => r.Home.Status != PropertyStatuses.Retired;
    private static readonly Expression<Func<Row, bool>> Retired = r => r.Home.Status == PropertyStatuses.Retired;
    private static readonly Expression<Func<Row, bool>> NoResident =
        r => r.Home.Status != PropertyStatuses.Retired && !r.HasResident && !r.Invited;
    private static readonly Expression<Func<Row, bool>> Invited =
        r => r.Home.Status != PropertyStatuses.Retired && !r.HasResident && r.Invited;

    public async Task<HomesResponse> ListAsync(HomesQuery q, bool canWrite, CancellationToken ct)
    {
        var search = string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim().ToLowerInvariant();
        if (search is { Length: > 100 })
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("search", "Search can be at most 100 characters."));
        var filter = q.Filter switch
        {
            null or "" or "current" => Current,
            "noResident" => NoResident,
            "invited" => Invited,
            "retired" => Retired,
            _ => throw CompanyErrors.Validation(new CompanyErrors.FieldError("filter", "filter must be current, noResident, invited or retired.")),
        };
        if (q.Sort is not (null or "" or "address" or "owner"))
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("sort", "sort must be address or owner."));
        if (q.Dir is not (null or "" or "asc" or "desc"))
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("dir", "dir must be asc or desc."));
        var (limit, offset) = Paging.Normalize(q.Limit, q.Offset);

        var rows = Rows(q.CommunityId);
        // The counts ignore the search and the filter, so the filters always show the whole community.
        var counts = new HomeCounts(await rows.CountAsync(Current, ct), await rows.CountAsync(NoResident, ct),
            await rows.CountAsync(Invited, ct), await rows.CountAsync(Retired, ct));

        var matches = rows.Where(filter);
        if (search is not null)
            matches = matches.Where(r => r.Home.Address.ToLower().Contains(search)
                || (r.Owner!.FirstName + " " + r.Owner.LastName).ToLower().Contains(search)
                || r.Owner.OwnerName2!.ToLower().Contains(search)
                || r.Owner.Email.ToLower().Contains(search));
        Expression<Func<Row, string>> key = q.Sort == "owner"
            ? r => EF.Functions.Collate(r.Owner!.FirstName + " " + r.Owner.LastName, "natural_sort")
            : r => EF.Functions.Collate(r.Home.Address, "natural_sort");
        var ordered = q.Dir == "desc" ? matches.OrderByDescending(key) : matches.OrderBy(key);
        var total = await matches.CountAsync(ct);
        var page = await ordered.ThenBy(r => r.Home.Id).Skip(offset).Take(limit).ToListAsync(ct);
        return new HomesResponse(page.Select(Map).ToList(), total, limit, offset, counts, canWrite);
    }

    /// <summary>Null when it isn't a home of this community.</summary>
    public async Task<HomeDetailDto?> DetailAsync(ClaimsPrincipal user, Guid communityId, Guid homeId, CancellationToken ct)
    {
        if (await Rows(communityId).FirstOrDefaultAsync(r => r.Home.Id == homeId, ct) is not { } row)
            return null;
        // 030 FR-003: a Company Administrator holds no association financial data, so no balance.
        var balance = await scope.CanAccessAsync(user, communityId, CommunityCapability.ViewAssociationData, ct)
            ? await ledger.GetCurrentBalanceAsync(homeId, ct)
            : (decimal?)null;
        var canWrite = await scope.DecideAsync(user, communityId, CommunityCapability.ManageHomes, ScopeOperation.Write, ct) == ScopeDecision.Allowed;
        var now = clock.GetUtcNow();
        return new HomeDetailDto(Map(row), canWrite, balance,
            await db.RecurringPayments.AnyAsync(r => r.PropertyId == homeId && r.Status == "active", ct),
            await OpenInvitations(now).CountAsync(i => i.PropertyId == homeId, ct), await IsActiveAsync(communityId, ct));
    }

    public async Task<HomeDto> AddAsync(ClaimsPrincipal user, Guid communityId, HomeFields input, CancellationToken ct)
    {
        var fields = HomeRules.Clean(input);
        Refuse(HomeRules.Check(fields));
        var home = await WriteAsync(user, communityId, async now =>
        {
            await RequireFreeAddressAsync(communityId, fields.Address!, fields.Zip!, except: null, ct);
            var home = HomeRules.NewHome(communityId, fields, now, (await db.CommunityZoneAsync(communityId, ct)).DateAt(now));
            db.Properties.Add(home);
            await db.SaveChangesAsync(ct);
            CompanyLog.HomeChange(logger, Actor(user), communityId, home.Id, "Added", null, now);
            return home;
        }, ct);
        return Map(new Row { Home = home, Owner = home.Owner });
    }

    public async Task<HomeDto> EditAsync(ClaimsPrincipal user, Guid communityId, Guid homeId, HomeFields input, CancellationToken ct)
    {
        var fields = HomeRules.Clean(input);
        Refuse(HomeRules.Check(fields, edit: true));
        await WriteAsync(user, communityId, async now =>
        {
            var home = await db.Properties.Include(p => p.Owner)
                           .FirstOrDefaultAsync(p => p.Id == homeId && p.CommunityId == communityId, ct)
                       ?? throw CompanyErrors.Forbidden();
            if (fields.Address is not null || fields.Zip is not null)
                await RequireFreeAddressAsync(communityId, fields.Address ?? home.Address, fields.Zip ?? home.Zip, homeId, ct);

            var oldEmail = home.Owner?.Email;
            // A home that had no dues starts with the next due day, not with one that has passed (039 FR-002).
            if (home.MonthlyAssessment == 0m && fields.MonthlyDues > 0m)
                home.DuesFrom = (await db.CommunityZoneAsync(communityId, ct)).DateAt(now);
            else if (home.MonthlyAssessment > 0m && fields.DueDay is { } day && day != home.AssessmentDueDay)
            {
                var zone = await db.CommunityZoneAsync(communityId, ct);
                var community = await db.Communities.Where(c => c.Id == communityId).Select(c => new { c.ActivatedAt, c.RestoredAt }).FirstAsync(ct);
                home.DuesFrom = DuesSchedule.StartAfterNewDueDay(home.AssessmentDueDay,
                    DuesSchedule.Start(home.DuesFrom, zone.DateAt(community.ActivatedAt), zone.DateAt(community.RestoredAt)));
            }
            var changed = Apply(home, fields, now);
            // The link went to an address that isn't the owner's any more, so it must stop working (FR-009a).
            if (!string.IsNullOrEmpty(oldEmail) && Invitation.Normalize(oldEmail) != Invitation.Normalize(home.Owner!.Email))
                await invitations.RevokeForHomeAsync(homeId, oldEmail, InvitationRevokeReason.OwnerEmailChanged, Actor(user), ct);
            if (changed.Count > 0)
            {
                await db.SaveChangesAsync(ct);
                CompanyLog.HomeChange(logger, Actor(user), communityId, homeId, "Edited", string.Join(",", changed), now);
            }
            return changed.Count;
        }, ct);
        return Map(await Rows(communityId).FirstAsync(r => r.Home.Id == homeId, ct));
    }

    public async Task<OwnerInvitationsPreview> OwnerInvitationsAsync(Guid communityId, CancellationToken ct) =>
        new(await Rows(communityId).Where(NoResident).CountAsync(r => r.Owner != null && r.Owner.Email != "", ct),
            await Rows(communityId).Where(NoResident).CountAsync(r => r.Owner == null || r.Owner.Email == "", ct), await IsActiveAsync(communityId, ct));

    /// <summary>
    /// Invites the owners of the next <see cref="InviteBatch"/> homes that have an owner email, no
    /// resident and no open invitation (FR-009), through 030's invitations with all their rules. Going
    /// by home id ends even when some owners can't be invited. One refusal doesn't stop the others.
    /// </summary>
    public async Task<OwnerInvitationsResult> InviteOwnersAsync(ClaimsPrincipal user, Guid communityId, Guid? after, CancellationToken ct)
    {
        var from = after ?? Guid.Empty;
        var batch = await Rows(communityId).Where(NoResident).Where(r => r.Owner != null && r.Owner.Email != "" && r.Home.Id > from)
            .OrderBy(r => r.Home.Id).Take(InviteBatch)
            .Select(r => new { r.Home.Id, r.Home.Address, r.Owner!.Email }).ToListAsync(ct);
        var companyId = await db.Communities.Where(c => c.Id == communityId).Select(c => c.ManagementCompanyId).FirstAsync(ct);

        var invited = 0;
        var leftOut = new List<OwnerLeftOut>();
        foreach (var home in batch)
        {
            try
            {
                var invitation = await invitations.CreateAsync(new NewInvitation(InvitationKind.Residency, companyId, communityId, home.Id, null, null, home.Email), Actor(user), ct,
                    confirm: async () =>
                    {
                        // Since the batch was read, somebody may have invited or linked a person, corrected the email or retired the home.
                        if (!await Rows(communityId).Where(NoResident).AnyAsync(r => r.Home.Id == home.Id && r.Owner!.Email == home.Email, ct))
                            throw new NoLongerNeededException();
                    });
                if (invitation.LastSendError is null) invited++;
                else leftOut.Add(new(home.Id, home.Address, "The email couldn't be sent. Send it again from Managers and memberships."));
            }
            catch (NoLongerNeededException)
            {
                db.ChangeTracker.Clear();
            }
            // FORBIDDEN and COMMUNITY_ARCHIVED are about the caller or the community, so they end the request.
            catch (DomainException ex) when (ex.Code is not ("FORBIDDEN" or "COMMUNITY_ARCHIVED"))
            {
                db.ChangeTracker.Clear();
                leftOut.Add(new(home.Id, home.Address, ex.Code == "RATE_LIMITED"
                    ? "This person already got the most invitation emails allowed in a day. Try again tomorrow."
                    : ex.Message));
            }
        }
        return new OwnerInvitationsResult(invited, leftOut, batch.Count == InviteBatch ? batch[^1].Id : null);
    }

    private Task<bool> IsActiveAsync(Guid communityId, CancellationToken ct) =>
        db.Communities.AnyAsync(c => c.Id == communityId && c.Status == CommunityStatus.Active, ct);

    /// <summary>Checks a file against the community as it is now. Saves nothing.</summary>
    public async Task<ImportCheck> CheckImportAsync(Guid communityId, string fileName, string text, CancellationToken ct) =>
        HomeImport.Read(fileName, text, await ExistingAsync(communityId, except: null, ct), await NameAsync(communityId, ct)).Check;

    /// <summary>Checks the file again under the lock, then saves every home or none (FR-006). Returns how many were added.</summary>
    public Task<int> ImportAsync(ClaimsPrincipal user, Guid communityId, string fileName, string text, CancellationToken ct) =>
        WriteAsync(user, communityId, async now =>
        {
            var (check, homes) = HomeImport.Read(fileName, text, await ExistingAsync(communityId, except: null, ct), await NameAsync(communityId, ct));
            if (check.Errors.Count > 0)
                throw new DomainException("IMPORT_HAS_ERRORS", "Nothing was saved. Fix the problems in your file, then choose it again.",
                    StatusCodes.Status422UnprocessableEntity, new Dictionary<string, object?> { ["check"] = check });
            var today = (await db.CommunityZoneAsync(communityId, ct)).DateAt(now);
            db.Properties.AddRange(homes.Select(h => HomeRules.NewHome(communityId, h, now, today)));
            await db.SaveChangesAsync(ct);
            CompanyLog.HomesImported(logger, Actor(user), communityId, homes.Count, now);
            return homes.Count;
        }, ct);

    /// <summary>
    /// Retires a home (FR-010): its autopay and open invitations end with it, in one transaction. Its
    /// ledger, owner and residents stay. The caller dispatches the emails.
    /// </summary>
    public async Task<HomeDto> RetireAsync(ClaimsPrincipal user, Guid communityId, Guid homeId, CancellationToken ct)
    {
        await SetStatusAsync(user, communityId, homeId, PropertyStatuses.Retired, "Retired", async (home, now) =>
        {
            await invitations.RevokeForHomeAsync(homeId, email: null, InvitationRevokeReason.HomeRetired, Actor(user), ct);
            if (await payments.CancelRecurringForAsync(homeId, RecurringCancellationReasons.HomeRetired, ct) is not { } autopay)
                return;
            var residents = await db.UserProperties.Where(up => up.PropertyId == homeId && up.User.Email != null && up.User.Email != "")
                .Select(up => new { up.UserId, up.User.Email }).ToListAsync(ct);
            db.OutboxMessages.AddRange(residents.Select(r => emails.AutopayEnded(r.UserId, r.Email!, autopay.Id, home.Address, now, homeRetired: true)));
            CompanyLog.AutopayCancelled(logger, Actor(user), homeId, autopay.Id, RecurringCancellationReasons.HomeRetired, "HomeRetired", now);
        }, ct);
        return Map(await Rows(communityId).FirstAsync(r => r.Home.Id == homeId, ct));
    }

    /// <summary>Makes a retired home current again. Autopay and invitations stay ended.</summary>
    public async Task<HomeDto> RestoreAsync(ClaimsPrincipal user, Guid communityId, Guid homeId, CancellationToken ct)
    {
        await SetStatusAsync(user, communityId, homeId, PropertyStatuses.Active, "BroughtBack",
            // 039 FR-002: no dues for the time it was retired.
            async (home, now) => home.DuesFrom = (await db.CommunityZoneAsync(communityId, ct)).DateAt(now), ct);
        return Map(await Rows(communityId).FirstAsync(r => r.Home.Id == homeId, ct));
    }

    private Task<bool> SetStatusAsync(ClaimsPrincipal user, Guid communityId, Guid homeId, string status, string change,
        Func<Domain.Entities.Property, DateTimeOffset, Task> also, CancellationToken ct) =>
        WriteAsync(user, communityId, async now =>
        {
            var home = await db.Properties.FirstOrDefaultAsync(p => p.Id == homeId && p.CommunityId == communityId, ct)
                       ?? throw CompanyErrors.Forbidden();
            if (home.Status == status)
                return false;
            home.Status = status;
            await also(home, now);
            await db.SaveChangesAsync(ct);
            CompanyLog.HomeChange(logger, Actor(user), communityId, homeId, change, null, now);
            return true;
        }, ct);

    /// <summary>Applies the fields that were sent and differ. Returns their names.</summary>
    private List<string> Apply(Domain.Entities.Property home, HomeFields f, DateTimeOffset now)
    {
        var changed = new List<string>();
        void Set<T>(string name, T? next, T current, Action<T> apply)
        {
            if (next is null || EqualityComparer<T>.Default.Equals(next, current)) return;
            apply(next);
            changed.Add(name);
        }

        Set("address", f.Address, home.Address, v => home.Address = v);
        Set("city", f.City, home.City, v => home.City = v);
        Set("state", f.State, home.State, v => home.State = v);
        Set("zip", f.Zip, home.Zip, v => home.Zip = v);
        if (f.MonthlyDues is { } dues && dues != home.MonthlyAssessment)
        {
            home.MonthlyAssessment = dues;
            home.AnnualAssessment = dues * 12;
            changed.Add("monthlyDues");
        }
        if (f.DueDay is { } day && day != home.AssessmentDueDay)
        {
            home.AssessmentDueDay = day;
            changed.Add("dueDay");
        }

        // Homes from before 038 may have no owner. The first owner field that is sent makes one, which needs a name.
        if (home.Owner is null && f.OwnerName is null)
            return string.IsNullOrEmpty(f.OwnerEmail) && string.IsNullOrEmpty(f.SecondOwner) ? changed
                : throw CompanyErrors.Validation(new CompanyErrors.FieldError("ownerName", "Enter the owner's name."));
        if (home.Owner is null)
            db.Owners.Add(home.Owner = new Owner { Id = Guid.NewGuid(), PropertyId = home.Id });
        var owner = home.Owner;
        var before = changed.Count;
        Set("ownerName", f.OwnerName, HomeRules.OwnerName(owner.FirstName, owner.LastName),
            v => (owner.FirstName, owner.LastName) = HomeRules.SplitOwner(v));
        Set("secondOwner", f.SecondOwner, owner.OwnerName2 ?? string.Empty, v => owner.OwnerName2 = HomeRules.NullIfEmpty(v));
        Set("ownerEmail", f.OwnerEmail, owner.Email, v => owner.Email = v);
        if (changed.Count > before)
            owner.UpdatedAt = now;
        return changed;
    }

    private async Task<T> WriteAsync<T>(ClaimsPrincipal user, Guid communityId, Func<DateTimeOffset, Task<T>> body, CancellationToken ct) =>
        await CommunityLocks.RunAsync(db, communityId, async () =>
        {
            // A revoke or an archive that committed while this request waited for the lock wins.
            if (BoardHttp.RefusalFor(await scope.DecideAsync(user, communityId, CommunityCapability.ManageHomes, ScopeOperation.Write, ct)) is { } refusal)
                throw refusal;
            return await body(clock.GetUtcNow());
        }, ct);

    private async Task RequireFreeAddressAsync(Guid communityId, string address, string zip, Guid? except, CancellationToken ct)
    {
        var key = HomeRules.AddressKey(address, zip);
        if ((await ExistingAsync(communityId, except, ct)).FirstOrDefault(h => HomeRules.AddressKey(h.Address, h.Zip) == key) is not { } taken)
            return;
        var community = await NameAsync(communityId, ct);
        throw new DomainException("HOME_EXISTS", taken.Status == PropertyStatuses.Retired
            ? $"{taken.Address} is a retired home in {community}. Bring it back instead."
            : $"{taken.Address} is already a home in {community}.", StatusCodes.Status409Conflict);
    }

    private Task<List<ExistingHome>> ExistingAsync(Guid communityId, Guid? except, CancellationToken ct) =>
        db.Properties.AsNoTracking().Where(p => p.CommunityId == communityId && p.Id != except)
            .Select(p => new ExistingHome(p.Address, p.Zip, p.Status)).ToListAsync(ct);

    private Task<string> NameAsync(Guid communityId, CancellationToken ct) =>
        db.Communities.Where(c => c.Id == communityId).Select(c => c.CommunityName).FirstAsync(ct);

    private IQueryable<Row> Rows(Guid communityId)
    {
        var now = clock.GetUtcNow();
        return db.Properties.AsNoTracking().Where(p => p.CommunityId == communityId).Select(p => new Row
        {
            Home = p,
            Owner = p.Owner,
            HasResident = p.UserProperties.Any(),
            Invited = db.Invitations.Any(i => i.PropertyId == p.Id && i.Kind == InvitationKind.Residency
                && (i.State == InvitationState.Scheduled || (i.State == InvitationState.Pending && i.ExpiresAt > now))),
            Expired = db.Invitations.Any(i => i.PropertyId == p.Id && i.Kind == InvitationKind.Residency
                && i.State == InvitationState.Pending && i.ExpiresAt <= now),
        });
    }

    private IQueryable<Invitation> OpenInvitations(DateTimeOffset now) => db.Invitations.Where(i => i.Kind == InvitationKind.Residency
        && (i.State == InvitationState.Scheduled || (i.State == InvitationState.Pending && i.ExpiresAt > now)));

    private static HomeDto Map(Row r) => new(r.Home.Id, r.Home.AccountNumber, r.Home.Address, r.Home.City, r.Home.State, r.Home.Zip,
        r.Owner is null ? string.Empty : HomeRules.OwnerName(r.Owner.FirstName, r.Owner.LastName),
        HomeRules.NullIfEmpty(r.Owner?.OwnerName2), HomeRules.NullIfEmpty(r.Owner?.Email),
        r.Home.MonthlyAssessment, r.Home.AssessmentDueDay, r.Home.Status == PropertyStatuses.Retired,
        r.HasResident ? HomeAccess.HasAccess : r.Invited ? HomeAccess.Invited : r.Expired ? HomeAccess.InvitationExpired : HomeAccess.NoResident);

    private static void Refuse(IEnumerable<CompanyErrors.FieldError> errors)
    {
        var problems = errors.ToArray();
        if (problems.Length > 0)
            throw CompanyErrors.Validation(problems);
    }

    internal static string Actor(ClaimsPrincipal user) =>
        user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? user.FindFirst("sub")!.Value;
}
