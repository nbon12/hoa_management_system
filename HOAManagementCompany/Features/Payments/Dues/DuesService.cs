using System.Globalization;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Payments.Dues;

/// <param name="Errors">Homes that couldn't be charged. The next run tries them again.</param>
public sealed record DuesRunResult(int Charged, int LateFees, int Errors);

// <!-- REPOWISE:START domain=payments-jobs -->
// Posts each home's monthly dues, and the late fee where the community has one (039 US1, US2). It reads every Active community on purpose: a job has no user,
// and it returns only counts. Each home is charged in its own transaction, so one failure stops no other.
// <!-- REPOWISE:END -->
public sealed class DuesService(
    ApplicationDbContext db, LedgerService ledger, PaymentConfigService configs, TimeProvider clock, ILogger<DuesService> logger)
{
    public async Task<DuesRunResult> RunAsync(CancellationToken ct)
    {
        int charged = 0, lateFees = 0, errors = 0;
        var communities = await db.Communities.Where(c => c.Status == CommunityStatus.Active).OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
        foreach (var communityId in communities)
        {
            charged += await EachAsync(await HomesDueAsync(communityId, ct), home => ChargeAsync(communityId, home, ct));
            lateFees += await EachAsync(await HomesLateAsync(communityId, ct), home => ChargeLateFeesAsync(communityId, home, ct));
        }
        return new DuesRunResult(charged, lateFees, errors);

        async Task<int> EachAsync(List<Guid> homes, Func<Guid, Task<int>> charge)
        {
            var added = 0;
            foreach (var homeId in homes)
            {
                try
                {
                    added += await charge(homeId);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Charging home {PropertyId} failed; the next run tries again", homeId);
                    errors++;
                }
                db.ChangeTracker.Clear();   // Nothing of one home, charged or failed, may ride on the next one's save.
            }
            return added;
        }
    }

    /// <summary>
    /// Charges the months this home owes now. Everything is read again under the community lock, which retiring,
    /// editing and archiving take too, so the last word wins and two runs can't both charge. The unique index
    /// on the month is the backstop.
    /// </summary>
    private Task<int> ChargeAsync(Guid communityId, Guid homeId, CancellationToken ct) =>
        CommunityLocks.RunAsync(db, communityId, async () =>
        {
            db.ChangeTracker.Clear();
            var due = await DueAsync(communityId, homeId, ct);
            foreach (var (_, dues, month, today) in due)
                await ledger.AppendAsync(new LedgerEntry
                {
                    PropertyId = homeId,
                    EntryType = LedgerEntryType.RegularAssessment,
                    // The day it is posted, even when the job is late: a statement already read never changes,
                    // and nobody is late for a charge they couldn't see.
                    EntryDate = today,
                    CreatedAt = clock.GetUtcNow(),
                    DuesMonth = month,
                    Description = $"{MonthName(month)} dues",
                    ChargeAmount = dues,
                }, ct);
            return due.Count;
        }, ct);

    public static string MonthName(DateOnly month) => month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    private async Task<List<Guid>> HomesDueAsync(Guid communityId, CancellationToken ct) =>
        (await DueAsync(communityId, null, ct)).Select(d => d.HomeId).Distinct().ToList();

    private async Task<List<(Guid HomeId, decimal Dues, DateOnly Month, DateOnly Today)>> DueAsync(Guid communityId, Guid? only, CancellationToken ct)
    {
        var community = await db.Communities.Where(c => c.Id == communityId && c.Status == CommunityStatus.Active)
            .Select(c => new { c.ActivatedAt, c.RestoredAt }).FirstOrDefaultAsync(ct);
        if (community is null) return [];

        var zone = await db.CommunityZoneAsync(communityId, ct);
        var today = zone.DateAt(clock.GetUtcNow());
        var since = DuesSchedule.MonthOf(today).AddMonths(-1);

        var homes = await db.Properties
            .Where(p => p.CommunityId == communityId && p.Status != PropertyStatuses.Retired && p.MonthlyAssessment > 0m && (only == null || p.Id == only))
            .OrderBy(p => p.Id).Select(p => new { p.Id, p.MonthlyAssessment, p.AssessmentDueDay, p.DuesFrom }).ToListAsync(ct);
        var charged = (await db.LedgerEntries
                .Where(e => e.Property.CommunityId == communityId && (only == null || e.PropertyId == only)
                    && e.EntryType == LedgerEntryType.RegularAssessment && e.DuesMonth >= since)
                .Select(e => new { e.PropertyId, Month = e.DuesMonth!.Value }).ToListAsync(ct))
            .ToLookup(e => e.PropertyId, e => e.Month);

        return homes.SelectMany(h => DuesSchedule.MonthsDue(h.AssessmentDueDay,
                    DuesSchedule.Start(h.DuesFrom, zone.DateAt(community.ActivatedAt), zone.DateAt(community.RestoredAt)),
                    today, through: today, charged[h.Id].ToHashSet())
                .Select(month => (h.Id, h.MonthlyAssessment, month, today)))
            .ToList();
    }

    /// <summary>
    /// Homes that owe something and have dues past the deadline with no late fee yet. Whether those dues are
    /// unpaid is decided per home, under its locks.
    /// </summary>
    private async Task<List<Guid>> HomesLateAsync(Guid communityId, CancellationToken ct) =>
        await RuleAsync(communityId, ct) is { } rule
            ? await Overdue(communityId, rule)
                .Where(e => db.LedgerEntries.Where(x => x.PropertyId == e.PropertyId).OrderByDescending(x => x.Sequence).Select(x => x.RunningBalance).First() > 0m)
                .Select(e => e.PropertyId).Distinct().OrderBy(id => id).ToListAsync(ct)
            : [];

    private sealed record Rule(decimal Amount, DateOnly From, DateOnly Deadline, DateOnly Today);

    private async Task<Rule?> RuleAsync(Guid communityId, CancellationToken ct)
    {
        var s = await db.CommunityDuesSettings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.CommunityId == communityId && x.LateFeeEnabled && x.Community.Status == CommunityStatus.Active, ct);
        if (s is null) return null;
        var today = (await db.CommunityZoneAsync(communityId, ct)).DateAt(clock.GetUtcNow());
        return new Rule(s.LateFeeAmount, s.LateFeeFrom, today.AddDays(-s.LateFeeDays), today);
    }

    private IQueryable<LedgerEntry> Overdue(Guid communityId, Rule rule) => db.LedgerEntries.Where(e =>
        e.Property.CommunityId == communityId && e.Property.Status != PropertyStatuses.Retired
        && e.EntryType == LedgerEntryType.RegularAssessment && e.DuesMonth != null
        && e.EntryDate >= rule.From && e.EntryDate <= rule.Deadline
        && !db.LedgerEntries.Any(f => f.PropertyId == e.PropertyId && f.EntryType == LedgerEntryType.LateFee && f.DuesMonth == e.DuesMonth));

    /// <summary>Adds the late fee for each overdue month that is still unpaid, in whole or in part (FR-006).</summary>
    private Task<int> ChargeLateFeesAsync(Guid communityId, Guid homeId, CancellationToken ct) =>
        CommunityLocks.RunAsync(db, communityId, async () =>
        {
            db.ChangeTracker.Clear();
            if (await RuleAsync(communityId, ct) is not { } rule) return 0;
            // A payment that settles now is either counted below, or waits until the fee is decided.
            await ledger.LockAsync(homeId, ct);
            var overdue = await Overdue(communityId, rule).Where(e => e.PropertyId == homeId).OrderBy(e => e.DuesMonth)
                .Select(e => new { e.Id, Month = e.DuesMonth!.Value }).ToListAsync(ct);

            var lines = await db.LedgerEntries.Where(e => e.PropertyId == homeId).OrderBy(e => e.Sequence).Lines().ToListAsync(ct);
            // A bank payment reaches the ledger days later, when it settles. Until then it counts as paid.
            var clearing = await db.PaymentTransactions.Where(t => t.PropertyId == homeId && t.Status == TransactionStatus.Pending).SumAsync(t => t.GrossAmount, ct);
            lines.Add(new LedgerLine(Guid.Empty, LedgerEntryType.Payment, rule.Today, 0m, clearing, null, null));
            var order = AllocationService.ParseOrder(await configs.GetForCommunityAsync(communityId, ct));
            var unpaid = OpenCharges.Of(lines, order).Unpaid.Select(c => c.Id).ToHashSet();

            var late = overdue.Where(e => unpaid.Contains(e.Id)).ToList();
            foreach (var dues in late)
                await ledger.AppendAsync(new LedgerEntry
                {
                    PropertyId = homeId,
                    EntryType = LedgerEntryType.LateFee,
                    EntryDate = rule.Today,
                    CreatedAt = clock.GetUtcNow(),
                    DuesMonth = dues.Month,
                    Description = $"Late fee for {MonthName(dues.Month)} dues",
                    ChargeAmount = rule.Amount,
                }, ct);
            return late.Count;
        }, ct);
}
