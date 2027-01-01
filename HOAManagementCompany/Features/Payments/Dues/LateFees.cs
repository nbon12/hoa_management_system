using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Recurring;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Payments.Dues;

/// <param name="From">The first charge date the rule covers.</param>
/// <param name="Open">Since when the community is open: last marked Active or restored. Residents couldn't pay before, so those days don't count.</param>
public sealed record LateFeeRule(decimal Amount, int Days, DateOnly From, DateOnly Open)
{
    /// <summary>The day dues charged on that date become late.</summary>
    public DateOnly LateOn(DateOnly charged) => (Open > charged ? Open : charged).AddDays(Days);
}

/// <summary>
/// Which months of dues get a late fee (039 US2). The job, the autopay notice and the settings page all ask
/// here, so a notice never names less than what is drafted.
/// </summary>
public static class LateFees
{
    /// <summary>The months whose dues are late by <paramref name="through"/>, are unpaid in whole or in part, and have no fee yet.</summary>
    public static IReadOnlyList<DateOnly> MonthsLate(LateFeeRule rule, IReadOnlyCollection<LedgerLine> ledger, DateOnly through, DateOnly? autopayLimited)
    {
        // Autopay took what it had announced, and takes the rest next month. Until then the resident can't be late.
        var excused = autopayLimited is { } day && through <= day.AddMonths(1) ? day : DateOnly.MinValue;
        var charged = ledger.Where(e => e.Type == LedgerEntryType.LateFee).Select(e => e.DuesMonth).ToHashSet();
        var unpaid = UnpaidDues(rule, ledger, charged);
        return ledger.Where(e => e.Type == LedgerEntryType.RegularAssessment && e.DuesMonth is not null && !charged.Contains(e.DuesMonth)
                && e.Date >= rule.From && e.Date > excused && rule.LateOn(e.Date) <= through && unpaid.Contains(e.Id))
            .Select(e => e.DuesMonth!.Value).Order().ToList();
    }

    /// <summary>
    /// The dues that aren't paid in full, when each payment goes first to dues it is in time for, and then to older
    /// ones. Statements apply payments to the oldest charge first instead. With that, a home that missed one month would
    /// be late in every month after it, although it pays each of them in time. Other charges, late fees included, take
    /// nothing here, whatever order the community applies payments in.
    /// </summary>
    private static HashSet<Guid> UnpaidDues(LateFeeRule rule, IReadOnlyCollection<LedgerLine> ledger, HashSet<DateOnly?> charged)
    {
        var lines = OpenCharges.Standing(ledger);
        var dues = lines.Where(e => e.Type == LedgerEntryType.RegularAssessment && e.Charge > 0m).OrderBy(e => e.Date).ToList();
        var owed = dues.ToDictionary(e => e.Id, e => e.Charge);
        var payments = PaymentsKept(lines);

        foreach (var (paidOn, money) in payments.Select(p => (p.Date, p.Payment)))
        {
            var left = money;
            // Dues charged later come last: that is what was paid ahead. Dues that have their fee were missed, also
            // when a restore or more days has moved their deadline since.
            foreach (var due in dues.OrderBy(d => d.Date > paidOn ? 2
                         : d.Date >= rule.From && rule.LateOn(d.Date) >= paidOn && !(d.DuesMonth is not null && charged.Contains(d.DuesMonth)) ? 0 : 1))
            {
                var part = Math.Min(left, owed[due.Id]);
                owed[due.Id] -= part;
                left -= part;
            }
        }
        return owed.Where(o => o.Value > 0m).Select(o => o.Key).ToHashSet();
    }

    /// <summary>The payments, oldest first, without the money that was refunded or that the bank took back.</summary>
    private static List<LedgerLine> PaymentsKept(List<LedgerLine> lines)
    {
        var payments = lines.Where(e => e.Payment > 0m).OrderBy(e => e.Date).ToList();
        foreach (var returned in lines.Where(e => e.Charge > 0m && OpenCharges.MoneyReturned.Contains(e.Type)))
        {
            var left = returned.Charge;
            // The payment it belongs to, and the latest ones when that isn't known.
            foreach (var i in Enumerable.Range(0, payments.Count).Reverse()
                         .OrderBy(i => returned.Transaction is not null && payments[i].Transaction == returned.Transaction ? 0 : 1).ToList())
            {
                var part = Math.Min(left, payments[i].Payment);
                payments[i] = payments[i] with { Payment = payments[i].Payment - part };
                left -= part;
            }
        }
        return payments;
    }

    /// <summary>The day autopay last took less than was owed, because more was added after its notice (FR-015a). Null when that draft failed or was returned.</summary>
    public static async Task<DateOnly?> AutopayLimitedOnAsync(this ApplicationDbContext db, Guid homeId, CancellationToken ct)
    {
        var schedule = await db.RecurringPayments.Where(r => r.PropertyId == homeId && r.LimitedOn != null)
            .Select(r => new { r.Id, On = r.LimitedOn!.Value }).FirstOrDefaultAsync(ct);
        if (schedule is null) return null;
        var key = RecurringDraftService.PeriodKey(schedule.Id, schedule.On.ToString("yyyy-MM"));
        return await db.PaymentTransactions.AnyAsync(t => t.IdempotencyKey == key
            && t.Status != TransactionStatus.Pending && t.Status != TransactionStatus.Succeeded && t.Status != TransactionStatus.PartiallyRefunded, ct) ? null : schedule.On;
    }

    /// <summary>The community's rule, or null when it has none or isn't Active.</summary>
    public static async Task<LateFeeRule?> LateFeeRuleAsync(this ApplicationDbContext db, Guid communityId, TimeZoneInfo zone, CancellationToken ct)
    {
        var rule = await db.CommunityDuesSettings
            .Where(s => s.CommunityId == communityId && s.LateFeeEnabled && s.Community.Status == CommunityStatus.Active)
            .Select(s => new { s.LateFeeAmount, s.LateFeeDays, s.LateFeeFrom, s.Community.ActivatedAt, s.Community.RestoredAt }).FirstOrDefaultAsync(ct);
        return rule is null ? null
            : new LateFeeRule(rule.LateFeeAmount, rule.LateFeeDays, rule.LateFeeFrom, DuesSchedule.Start(DateOnly.MinValue, zone.DateAt(rule.ActivatedAt), zone.DateAt(rule.RestoredAt)));
    }

    /// <summary>
    /// A home's ledger with its online payments on the day they were made, those still clearing included. A bank
    /// payment reaches the ledger days later, when it settles, and must not become a late one by that.
    /// </summary>
    public static async Task<List<LedgerLine>> LedgerWithClearingAsync(this ApplicationDbContext db, Guid homeId, TimeZoneInfo zone, CancellationToken ct)
    {
        var entries = await db.LedgerEntries.Where(e => e.PropertyId == homeId).OrderBy(e => e.Sequence)
            .Select(e => new { e.Id, e.EntryType, e.EntryDate, e.ChargeAmount, e.PaymentAmount, e.DuesMonth, e.UndoesEntryId, e.TransactionId, MadeAt = (DateTimeOffset?)e.Transaction!.CreatedAt })
            .ToListAsync(ct);
        var clearing = await db.PaymentTransactions.Where(t => t.PropertyId == homeId && t.Status == TransactionStatus.Pending)
            .Select(t => new { t.Id, t.GrossAmount, t.CreatedAt }).ToListAsync(ct);
        return
        [
            .. entries.Select(e => new LedgerLine(e.Id, e.EntryType, e.PaymentAmount > 0m && zone.DateAt(e.MadeAt) is { } made ? made : e.EntryDate,
                e.ChargeAmount, e.PaymentAmount, e.DuesMonth, e.UndoesEntryId) { Transaction = e.TransactionId }),
            .. clearing.Select(t => new LedgerLine(Guid.NewGuid(), LedgerEntryType.Payment, zone.DateAt(t.CreatedAt), 0m, t.GrossAmount, null, null) { Transaction = t.Id }),
        ];
    }
}
