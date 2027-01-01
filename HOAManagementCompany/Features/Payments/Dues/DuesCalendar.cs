using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Payments.Dues;

public sealed record NextDues(DateOnly Date, decimal Amount);

/// <summary>What a home will be charged, and since when it has owed (039 US1).</summary>
public sealed class DuesCalendar(ApplicationDbContext db, PaymentConfigService configs, TimeProvider clock)
{
    private sealed record Home(int DueDay, decimal Dues, DateOnly Start, DateOnly Today, HashSet<DateOnly> Charged);

    /// <summary>The next dues, or null when the home isn't charged any: retired, no dues, or a community that isn't Active.</summary>
    public async Task<NextDues?> NextAsync(Guid homeId, CancellationToken ct) =>
        await ChargedHomeAsync(homeId, ct) is { } h
            ? new NextDues(DuesSchedule.NextDueDate(h.DueDay, h.Start, h.Today, h.Charged), h.Dues)
            : null;

    /// <summary>The dues that will be added to the ledger from now through that day (FR-015).</summary>
    public async Task<decimal> UpcomingAsync(Guid homeId, DateOnly through, CancellationToken ct) =>
        await ChargedHomeAsync(homeId, ct) is { } h
            ? h.Dues * DuesSchedule.MonthsDue(h.DueDay, h.Start, h.Today, through, h.Charged).Count()
            : 0m;

    /// <summary>The date of the oldest charge that isn't paid in full, or null when nothing is owed.</summary>
    public async Task<DateOnly?> OldestUnpaidAsync(Guid homeId, CancellationToken ct)
    {
        var order = AllocationService.ParseOrder(await configs.GetForPropertyAsync(homeId, ct));
        var ledger = await db.LedgerEntries.Where(e => e.PropertyId == homeId).OrderBy(e => e.Sequence).Lines().ToListAsync(ct);
        return OpenCharges.Of(ledger, order).Unpaid is [var oldest, ..] ? oldest.Date : null;
    }

    private async Task<Home?> ChargedHomeAsync(Guid homeId, CancellationToken ct)
    {
        var home = await db.Properties.Where(p => p.Id == homeId && p.Status != PropertyStatuses.Retired
                && p.MonthlyAssessment > 0m && p.Community.Status == CommunityStatus.Active)
            .Select(p => new { p.CommunityId, p.AssessmentDueDay, p.MonthlyAssessment, p.DuesFrom, p.Community.ActivatedAt, p.Community.RestoredAt })
            .FirstOrDefaultAsync(ct);
        if (home is null) return null;

        var zone = await db.CommunityZoneAsync(home.CommunityId, ct);
        var today = zone.DateAt(clock.GetUtcNow());
        var since = DuesSchedule.MonthOf(today).AddMonths(-1);
        var charged = await db.LedgerEntries
            .Where(e => e.PropertyId == homeId && e.EntryType == LedgerEntryType.RegularAssessment && e.DuesMonth >= since)
            .Select(e => e.DuesMonth!.Value).ToListAsync(ct);
        return new Home(home.AssessmentDueDay, home.MonthlyAssessment,
            DuesSchedule.Start(home.DuesFrom, zone.DateAt(home.ActivatedAt), zone.DateAt(home.RestoredAt)), today, [.. charged]);
    }
}
