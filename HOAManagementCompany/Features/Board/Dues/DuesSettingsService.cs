using System.Security.Claims;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Payments.Dues;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Dues;

/// <param name="AppliesFrom">The first charge date the rule covers; null when it is off.</param>
/// <param name="FirstPossible">The first day from now on a fee can be charged; null when it is off or nobody is charged dues.</param>
public sealed record LateFeeDto(bool Enabled, decimal? Amount, int? Days, DateOnly? AppliesFrom, DateOnly? FirstPossible);

public sealed record DuesSettingsDto(LateFeeDto LateFee, int Homes, decimal MonthlyTotal, bool CanWrite);

public sealed record LateFeeRequest
{
    public Guid CommunityId { get; init; }
    public bool Enabled { get; init; }
    public decimal? Amount { get; init; }
    public int? Days { get; init; }
}

/// <summary>A community's late fee rule and what its homes are charged a month (039 US2).</summary>
public sealed class DuesSettingsService(ApplicationDbContext db, ICommunityScopeResolver scope, TimeProvider clock, ILogger<DuesSettingsService> logger)
{
    public const decimal FeeMax = 1_000m;
    public const int DaysMax = 60;

    public async Task<DuesSettingsDto> GetAsync(ClaimsPrincipal user, Guid communityId, CancellationToken ct)
    {
        var rule = await db.CommunityDuesSettings.AsNoTracking().FirstOrDefaultAsync(s => s.CommunityId == communityId, ct);
        var charged = ChargedHomes(communityId);
        return new DuesSettingsDto(
            new LateFeeDto(rule is { LateFeeEnabled: true }, rule?.LateFeeAmount, rule?.LateFeeDays,
                rule is { LateFeeEnabled: true } ? rule.LateFeeFrom : null,
                rule is { LateFeeEnabled: true } ? await FirstPossibleAsync(rule, ct) : null),
            await charged.CountAsync(ct), await charged.SumAsync(p => p.MonthlyAssessment, ct),
            await scope.DecideAsync(user, communityId, CommunityCapability.ManageDues, ScopeOperation.Write, ct) == ScopeDecision.Allowed);
    }

    /// <summary>
    /// Saves the rule. Turning it on, raising the fee or cutting the days makes it start today, so it never
    /// reaches dues that were charged before (FR-007). Loosening it leaves the start alone.
    /// </summary>
    public Task SaveAsync(ClaimsPrincipal user, LateFeeRequest req, CancellationToken ct)
    {
        if (req.Enabled && Problems(req).ToArray() is { Length: > 0 } problems)
            throw CompanyErrors.Validation(problems);

        return CommunityLocks.RunAsync(db, req.CommunityId, async () =>
        {
            // A revoke or an archive that committed while this request waited for the lock wins.
            if (BoardHttp.RefusalFor(await scope.DecideAsync(user, req.CommunityId, CommunityCapability.ManageDues, ScopeOperation.Write, ct)) is { } refusal)
                throw refusal;

            var now = clock.GetUtcNow();
            var rule = await db.CommunityDuesSettings.FirstOrDefaultAsync(s => s.CommunityId == req.CommunityId, ct);
            if (!req.Enabled && rule is not { LateFeeEnabled: true })
                return false;   // It is off already.
            if (rule is null)
                db.CommunityDuesSettings.Add(rule = new CommunityDuesSettings { CommunityId = req.CommunityId });

            var change = !req.Enabled ? "TurnedOff" : rule.LateFeeEnabled ? "Changed" : "TurnedOn";
            if (req.Enabled)
            {
                if (change == "Changed" && req.Amount == rule.LateFeeAmount && req.Days == rule.LateFeeDays)
                    return false;
                if (change == "TurnedOn" || req.Amount > rule.LateFeeAmount || req.Days < rule.LateFeeDays)
                    rule.LateFeeFrom = (await db.CommunityZoneAsync(req.CommunityId, ct)).DateAt(now);
                (rule.LateFeeAmount, rule.LateFeeDays) = (req.Amount!.Value, req.Days!.Value);
            }
            rule.LateFeeEnabled = req.Enabled;
            (rule.UpdatedAt, rule.UpdatedByUserId) = (now, HomeService.Actor(user));
            await db.SaveChangesAsync(ct);
            CompanyLog.LateFeeRuleChange(logger, HomeService.Actor(user), req.CommunityId, change, now);
            return true;
        }, ct);
    }

    private static IEnumerable<CompanyErrors.FieldError> Problems(LateFeeRequest req)
    {
        if (req.Days is not (>= 1 and <= DaysMax)) yield return new("days", $"Days must be 1 to {DaysMax}.");
        if (req.Amount is not { } fee || fee is <= 0m or > FeeMax || decimal.Round(fee, 2) != fee)
            yield return new("amount", "The late fee must be $0.01 to $1,000.00, such as 25.00.");
    }

    private IQueryable<Domain.Entities.Property> ChargedHomes(Guid communityId) =>
        db.Properties.AsNoTracking().Where(p => p.CommunityId == communityId && p.Status != PropertyStatuses.Retired && p.MonthlyAssessment > 0m);

    /// <summary>The earliest day from today on that a fee can be charged: for dues already charged under the rule, or for any home's next dues.</summary>
    private async Task<DateOnly?> FirstPossibleAsync(CommunityDuesSettings settings, CancellationToken ct)
    {
        var communityId = settings.CommunityId;
        var zone = await db.CommunityZoneAsync(communityId, ct);
        if (await db.LateFeeRuleAsync(communityId, zone, ct) is not { } rule) return null;

        var today = zone.DateAt(clock.GetUtcNow());
        var lastMonth = DuesSchedule.MonthOf(today).AddMonths(-1);
        // A fee can come up to 60 days after the dues, so this looks back further than the months to be charged.
        var since = today.AddDays(-rule.Days) < lastMonth ? today.AddDays(-rule.Days) : lastMonth;
        // After a restore the days count from the day it opened again, however old the dues are.
        if (rule.Open > DateOnly.MinValue && rule.Open.AddDays(rule.Days) >= today) since = DateOnly.MinValue;
        var dues = await db.LedgerEntries.Where(e => e.Property.CommunityId == communityId && e.EntryType == LedgerEntryType.RegularAssessment && e.DuesMonth != null
                && (e.DuesMonth >= lastMonth || e.EntryDate >= since))
            .Select(e => new
            {
                e.PropertyId, e.EntryDate, Month = e.DuesMonth!.Value,
                Open = e.Property.Status != PropertyStatuses.Retired && !db.LedgerEntries.Any(x => x.UndoesEntryId == e.Id)
                    && !db.LedgerEntries.Any(f => f.PropertyId == e.PropertyId && f.EntryType == LedgerEntryType.LateFee && f.DuesMonth == e.DuesMonth),
            }).ToListAsync(ct);
        var charged = dues.ToLookup(e => e.PropertyId, e => e.Month);
        var community = await db.Communities.Where(c => c.Id == communityId).Select(c => new { c.ActivatedAt, c.RestoredAt }).FirstAsync(ct);
        var homes = await ChargedHomes(communityId).Select(p => new { p.Id, p.AssessmentDueDay, p.DuesFrom }).ToListAsync(ct);

        var days = dues.Where(e => e.Open && e.EntryDate >= rule.From).Select(e => rule.LateOn(e.EntryDate)).Where(d => d >= today)
            .Concat(homes.Select(h => rule.LateOn(DuesSchedule.NextDueDate(h.AssessmentDueDay,
                DuesSchedule.Start(h.DuesFrom, zone.DateAt(community.ActivatedAt), zone.DateAt(community.RestoredAt)), today, charged[h.Id].ToHashSet()))))
            .ToList();
        // Dues that are past their deadline and became unpaid again, or that autopay held back: the next run charges the
        // fee, or the first one after the next draft.
        foreach (var homeId in await db.HomesPastDeadlineAsync(communityId, rule, today, ct))
        {
            var ledger = await db.LedgerWithClearingAsync(homeId, zone, ct);
            var heldBack = await db.HeldBackAsync(homeId, ct);
            if (LateFees.MonthsLate(rule, ledger, today, heldBack).Count > 0) return today;
            if (heldBack is not null && LateFees.MonthsLate(rule, ledger, today, null).Count > 0) days.Add(heldBack.NextDraft.AddDays(1));
        }
        return days.Count > 0 ? days.Min() : null;
    }
}
