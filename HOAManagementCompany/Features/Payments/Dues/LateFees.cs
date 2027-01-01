using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Payments.Dues;

/// <param name="From">The first charge date the rule covers.</param>
/// <param name="Restored">When the community was last restored. Residents couldn't pay before that day, so it doesn't count.</param>
public sealed record LateFeeRule(decimal Amount, int Days, DateOnly From, DateOnly? Restored)
{
    /// <summary>The day dues charged on that date become late.</summary>
    public DateOnly LateOn(DateOnly charged) => (Restored > charged ? Restored.Value : charged).AddDays(Days);
}

/// <summary>
/// Which months of dues get a late fee (039 US2). The job, the autopay notice and the settings page all ask
/// here, so a notice never names less than what is drafted.
/// </summary>
public static class LateFees
{
    /// <summary>
    /// The months whose dues are late by <paramref name="through"/>, are unpaid in whole or in part, and have no fee
    /// yet. Payments go to dues first here, whatever order the community applies them in: otherwise one month's
    /// fee could take the money that paid another month in time, and make that one late too.
    /// </summary>
    public static IReadOnlyList<DateOnly> MonthsLate(LateFeeRule rule, IReadOnlyCollection<LedgerLine> ledger, DateOnly through)
    {
        var unpaid = OpenCharges.Of(ledger, AllocationService.DefaultOrder).Unpaid.Select(c => c.Id).ToHashSet();
        var charged = ledger.Where(e => e.Type == LedgerEntryType.LateFee).Select(e => e.DuesMonth).ToHashSet();
        return ledger.Where(e => e.Type == LedgerEntryType.RegularAssessment && e.DuesMonth is not null && !charged.Contains(e.DuesMonth)
                && e.Date >= rule.From && rule.LateOn(e.Date) <= through && unpaid.Contains(e.Id))
            .Select(e => e.DuesMonth!.Value).Order().ToList();
    }

    /// <summary>The community's rule, or null when it has none or isn't Active.</summary>
    public static async Task<LateFeeRule?> LateFeeRuleAsync(this ApplicationDbContext db, Guid communityId, TimeZoneInfo zone, CancellationToken ct)
    {
        var rule = await db.CommunityDuesSettings
            .Where(s => s.CommunityId == communityId && s.LateFeeEnabled && s.Community.Status == CommunityStatus.Active)
            .Select(s => new { s.LateFeeAmount, s.LateFeeDays, s.LateFeeFrom, s.Community.RestoredAt }).FirstOrDefaultAsync(ct);
        return rule is null ? null
            : new LateFeeRule(rule.LateFeeAmount, rule.LateFeeDays, rule.LateFeeFrom, rule.RestoredAt is { } at ? Services.CommunityDates.DateAt(zone, at) : null);
    }

    /// <summary>
    /// A home's ledger with its payments that are still clearing. A bank payment reaches the ledger days later,
    /// when it settles; until then it counts as paid.
    /// </summary>
    public static async Task<List<LedgerLine>> LedgerWithClearingAsync(this ApplicationDbContext db, Guid homeId, DateOnly today, CancellationToken ct)
    {
        var lines = await db.LedgerEntries.Where(e => e.PropertyId == homeId).OrderBy(e => e.Sequence).Lines().ToListAsync(ct);
        var clearing = await db.PaymentTransactions.Where(t => t.PropertyId == homeId && t.Status == TransactionStatus.Pending).SumAsync(t => t.GrossAmount, ct);
        lines.Add(new LedgerLine(Guid.Empty, LedgerEntryType.Payment, today, 0m, clearing, null, null));
        return lines;
    }
}
