using System.Globalization;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Balances;
using HOAManagementCompany.Features.Board.Posts;
using HOAManagementCompany.Features.Board.Violations;
using HOAManagementCompany.Features.Payments.Dues;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Home;

// <!-- REPOWISE:START domain=board -->
// Works out the numbers on Community Home from the community's records (044 FR-002). The caller has authorized the
// request. Every query is scoped by CommunityId. A number that another page shows too is counted by that page's own
// rule (FR-004), and what is unpaid by OpenCharges (FR-005). Lives for one request: the two "late" and the two
// "dues" numbers read the unpaid charges once.
// <!-- REPOWISE:END -->
public sealed class CommunityFigures(ApplicationDbContext db, BalancesService balances, TimeProvider clock)
{
    private const int WindowDays = 30;
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private readonly Dictionary<Guid, Dictionary<Guid, IReadOnlyList<OpenCharge>>> _unpaid = [];

    // ── Needs attention ──────────────────────────────────────────────────────

    public async Task<MetricValue> OverdueViolationsAsync(Guid communityId, CancellationToken ct) =>
        Count(await ViolationsOf(communityId).CountAsync(ViolationRules.IsOverdue(await TodayAsync(communityId, ct)), ct));

    public async Task<MetricValue> ReportedFixedAsync(Guid communityId, CancellationToken ct) =>
        Count(await ViolationsOf(communityId).CountAsync(ViolationRules.OwnerSaysFixed, ct));

    public async Task<MetricValue> OpenApplicationsAsync(Guid communityId, CancellationToken ct)
    {
        var due = await db.ArchitecturalApplications.Where(a => a.CommunityId == communityId && a.Status != ArcApplicationStatus.Closed)
            .Select(a => a.DueDate).ToListAsync(ct);
        return Count(due.Count, due.Count == 0 ? null : $"The earliest is due {due.Min().ToString("MMM d, yyyy", Us)}");
    }

    public async Task<MetricValue> HomesOwingAsync(Guid communityId, CancellationToken ct)
    {
        var (counts, owed) = await balances.SummaryAsync(communityId, ct);
        return Count(counts.Owes, counts.Owes == 0 ? null : $"{Money(owed)} in total");
    }

    // ── Community numbers ────────────────────────────────────────────────────

    public async Task<MetricValue> DuesCollectedAsync(Guid communityId, int monthsAgo, CancellationToken ct)
    {
        var month = DuesSchedule.MonthOf(await TodayAsync(communityId, ct)).AddMonths(-monthsAgo);
        var name = month.ToString("MMMM", Us);
        var charges = await db.LedgerEntries
            .Where(e => e.Property.CommunityId == communityId && e.EntryType == LedgerEntryType.RegularAssessment && e.DuesMonth == month
                && e.UndoesEntryId == null && !db.LedgerEntries.Any(u => u.UndoesEntryId == e.Id))
            .Select(e => new { e.Id, e.ChargeAmount }).ToListAsync(ct);
        var charged = charges.Sum(c => c.ChargeAmount);
        if (charged == 0m) return MetricValue.Unavailable($"No dues were charged for {name}.");

        var left = (await UnpaidAsync(communityId, ct)).Values.SelectMany(u => u).ToDictionary(c => c.Id, c => c.Amount);
        var paid = charged - charges.Sum(c => left.GetValueOrDefault(c.Id));
        return MetricValue.Ok(Share(paid, charged), $"{name}: {Money(paid)} of {Money(charged)}");
    }

    public async Task<MetricValue> LateAsync(Guid communityId, int days, CancellationToken ct)
    {
        var oldestInTime = (await TodayAsync(communityId, ct)).AddDays(-days);
        var homes = await CurrentHomes(communityId).Select(p => p.Id).ToListAsync(ct);
        var unpaid = await UnpaidAsync(communityId, ct);
        var late = homes.Select(h => unpaid.GetValueOrDefault(h)?.Where(c => c.Date < oldestInTime).Sum(c => c.Amount) ?? 0m).Where(owed => owed > 0m).ToList();
        return OfHomes(late.Count, homes.Count, late.Count == 0 ? null : Money(late.Sum()));
    }

    public async Task<MetricValue> AutopayAsync(Guid communityId, CancellationToken ct) => OfHomes(
        await CurrentHomes(communityId).CountAsync(p => p.RecurringPayments.Any(r => r.Status == "active"), ct),
        await CurrentHomes(communityId).CountAsync(ct));

    public async Task<MetricValue> ResidentAccountsAsync(Guid communityId, CancellationToken ct) => OfHomes(
        await CurrentHomes(communityId).CountAsync(p => p.UserProperties.Any(), ct),
        await CurrentHomes(communityId).CountAsync(ct));

    public async Task<MetricValue> OpenViolationsAsync(Guid communityId, CancellationToken ct) =>
        Count(await ViolationsOf(communityId).CountAsync(v => v.Status == ViolationStatus.Open, ct));

    // ── Done in the last 30 days ─────────────────────────────────────────────

    public async Task<MetricValue> PaymentsReceivedAsync(Guid communityId, CancellationToken ct)
    {
        var (from, today) = await WindowAsync(communityId, ct);
        return Count(await balances.KeptPayments().CountAsync(e => e.Property.CommunityId == communityId && e.EntryDate >= from && e.EntryDate <= today, ct));
    }

    public async Task<MetricValue> LateFeesChargedAsync(Guid communityId, CancellationToken ct)
    {
        var (from, today) = await WindowAsync(communityId, ct);
        return Count(await db.LedgerEntries.CountAsync(e => e.Property.CommunityId == communityId && e.EntryType == LedgerEntryType.LateFee
            && e.EntryDate >= from && e.EntryDate <= today && e.UndoesEntryId == null && !db.LedgerEntries.Any(u => u.UndoesEntryId == e.Id), ct));
    }

    public async Task<MetricValue> ViolationsRecordedAsync(Guid communityId, CancellationToken ct)
    {
        var (from, today) = await WindowAsync(communityId, ct);
        return Count(await ViolationsOf(communityId).CountAsync(v => v.IssuedDate >= from && v.IssuedDate <= today, ct));
    }

    public async Task<MetricValue> ViolationsClosedAsync(Guid communityId, CancellationToken ct)
    {
        var (from, today) = await WindowAsync(communityId, ct);
        return Count(await ViolationsOf(communityId).CountAsync(v => v.Status == ViolationStatus.Closed && v.ResolvedDate >= from && v.ResolvedDate <= today, ct));
    }

    public async Task<MetricValue> ApplicationsDecidedAsync(Guid communityId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var from = (await CommunityTime.ForAsync(db, communityId, ct)).StartOfDay(now, 1 - WindowDays);
        return Count(await db.ArchitecturalApplications.CountAsync(a => a.CommunityId == communityId
            && (a.DecisionOutcome == ArcOutcome.Approved || a.DecisionOutcome == ArcOutcome.Denied)
            && a.DecisionReachedAt >= from && a.DecisionReachedAt <= now, ct));
    }

    public async Task<MetricValue> AnnouncementsPublishedAsync(Guid communityId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var from = (await CommunityTime.ForAsync(db, communityId, ct)).StartOfDay(now, 1 - WindowDays);
        return Count(await db.Announcements.CountAsync(a => a.CommunityId == communityId && a.RemovedAt == null && a.PublishedAt >= from && a.PublishedAt <= now, ct));
    }

    // ── Shared ───────────────────────────────────────────────────────────────

    public IQueryable<Domain.Entities.Property> CurrentHomes(Guid communityId) =>
        db.Properties.Where(p => p.CommunityId == communityId && p.Status != PropertyStatuses.Retired);

    /// <summary>A whole percentage that never says none or all when it isn't.</summary>
    public static string Share(decimal part, decimal whole)
    {
        var percent = Math.Round(part * 100m / whole, MidpointRounding.AwayFromZero);
        return percent == 0m && part > 0m ? "Under 1%"
            : percent == 100m && part < whole ? "Over 99%"
            : percent.ToString("0", Us) + "%";
    }

    private static MetricValue OfHomes(int part, int homes, string? extra = null) => homes == 0
        ? MetricValue.Unavailable("There are no homes yet.")
        : MetricValue.Ok(Share(part, homes), $"{part.ToString("N0", Us)} of {homes.ToString("N0", Us)} {(homes == 1 ? "home" : "homes")}{(extra is null ? "" : $" · {extra}")}");

    private static MetricValue Count(int count, string? detail = null) => MetricValue.Ok(count.ToString("N0", Us), detail);

    private static string Money(decimal amount) => amount.ToString("C", Us);

    private IQueryable<Violation> ViolationsOf(Guid communityId) => db.Violations.Where(v => v.CommunityId == communityId);

    private async Task<DateOnly> TodayAsync(Guid communityId, CancellationToken ct) =>
        (await CommunityTime.ForAsync(db, communityId, ct)).Day(clock.GetUtcNow());

    private async Task<(DateOnly From, DateOnly Today)> WindowAsync(Guid communityId, CancellationToken ct)
    {
        var today = await TodayAsync(communityId, ct);
        return (today.AddDays(1 - WindowDays), today);
    }

    private async Task<Dictionary<Guid, IReadOnlyList<OpenCharge>>> UnpaidAsync(Guid communityId, CancellationToken ct) =>
        _unpaid.TryGetValue(communityId, out var known) ? known : _unpaid[communityId] = await balances.UnpaidAsync(communityId, ct);
}
