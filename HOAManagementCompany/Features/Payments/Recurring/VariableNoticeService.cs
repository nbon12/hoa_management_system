using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HOAManagementCompany.Features.Payments.Recurring;

/// <summary>
/// Sends NACHA variable-amount advance notices (FR-011c). For open-balance ("Whatever I owe")
/// auto-pay, where the drafted amount can change between cycles, the resident must be told the
/// upcoming amount a configurable lead time before the draft. Runs daily from the run-drafts
/// sweep: any Balance mandate whose next draft is at most <c>VariableNoticeLeadDays</c> away gets
/// a notice enqueued to the transactional outbox. Idempotent per mandate and draft date via
/// <see cref="OutboxMessage.DedupKey"/>, so a same-day re-run never double-notifies. Fixed and
/// standard-assessment schedules are excluded — their amount does not vary.
/// </summary>
public sealed class VariableNoticeService(
    ApplicationDbContext db,
    RecurringDraftService draftService,
    PaymentConfigService configService,
    TimeProvider clock,
    ILogger<VariableNoticeService> logger)
{
    /// <summary>
    /// Enqueues advance notices for every variable-amount mandate drafting <c>leadDays</c> from
    /// <paramref name="asOf"/>. Returns the number of notice rows enqueued (one per opted-in channel).
    /// </summary>
    public async Task<int> SendDueNoticesAsync(DateOnly asOf, CancellationToken ct = default)
    {
        var mandates = await db.RecurringPayments
            .Where(r => r.Status == "active"
                && r.AmountType == RecurringAmountType.Balance
                && r.VaultedPaymentMethodId != null
                && r.Property.Community.Status == CommunityStatus.Active)   // As the draft itself (030 R9).
            .ToListAsync(ct);

        var enqueued = 0;

        foreach (var r in mandates)
        {
            var config = await configService.GetForPropertyAsync(r.PropertyId, ct);
            var leadDays = RecurringDraftService.LeadDays(config);

            // The next draft strictly after today. The notice goes out leadDays ahead of it, or on the
            // first run after that if the schedule is newer or a run was missed; DedupKey keeps it to one.
            var draftDate = RecurringDraftService.NextDraftDate(r.DraftDay, asOf.AddDays(1));
            if (draftDate.DayNumber - asOf.DayNumber > leadDays)
                continue;

            // A run for a missed day can be made much later; a draft that is already past isn't news.
            if (draftDate < DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime))
                continue;

            // That month may have drafted already, if the draft day was moved; then there is no draft to announce.
            var periodKey = RecurringDraftService.PeriodKey(r.Id, draftDate.ToString("yyyy-MM"));
            if (await db.PaymentTransactions.AnyAsync(t => t.IdempotencyKey == periodKey, ct))
                continue;

            // Until the notice goes out, the limit follows the balance: 0 when nothing is owed. So whatever is added
            // after the last run before the draft waits for the next one. After the notice it stays.
            var period = draftDate.ToString("yyyy-MM");
            var announced = await IsAnnouncedAsync(db, r, draftDate, ct);
            var decide = !announced || r.NoticePeriod != period;
            if (decide)
                (r.NoticePeriod, r.NoticeGross) = (null, null);
            var preview = await draftService.PreviewAsync(r, asOf.AddDays(1), ct);
            if (decide)
            {
                (r.NoticePeriod, r.NoticeGross) = (period, preview.Gross);
                await db.SaveChangesAsync(ct);
            }
            if (preview.Gross <= 0m)   // Not Total: a flat fee alone is never drafted.
                continue; // Nothing will be drafted (paid-up / in credit) — no notice required.

            var owner = await db.Owners.FirstOrDefaultAsync(o => o.PropertyId == r.PropertyId, ct);
            if (owner is null) continue;

            var copy = AlertContent.VariableAmountNotice(preview.Total, draftDate);

            // Email is a transactional compliance notice — sent whenever an address is on file.
            if (!string.IsNullOrWhiteSpace(owner.Email))
                enqueued += await EnqueueAsync(owner, r, EmailKind, draftDate,
                    new AlertMessage(owner.Email, copy.EmailSubject, copy.EmailBody), ct);

            // SMS still requires TCPA opt-in plus a number on file.
            if (owner.AlertSmsOptIn && !string.IsNullOrWhiteSpace(owner.AlertPhone))
                enqueued += await EnqueueAsync(owner, r, SmsKind, draftDate,
                    new AlertMessage(owner.AlertPhone!, null, copy.Sms), ct);
        }

        if (enqueued > 0)
            logger.LogInformation("Enqueued {Count} variable-amount notice(s) for {AsOf:yyyy-MM-dd}", enqueued, asOf);

        return enqueued;
    }

    private const string EmailKind = "variable_notice_email", SmsKind = "variable_notice_sms";

    // By date, not by month: a draft moved to another day gets its own notice.
    private static string DedupKey(RecurringPayment r, DateOnly draftDate, string kind) => $"varnotice:{r.Id:N}:{draftDate:yyyy-MM-dd}:{kind}";

    internal static Task<bool> IsAnnouncedAsync(ApplicationDbContext db, RecurringPayment r, DateOnly draftDate, CancellationToken ct)
    {
        string[] notices = [DedupKey(r, draftDate, EmailKind), DedupKey(r, draftDate, SmsKind)];
        return db.OutboxMessages.AnyAsync(m => notices.Contains(m.DedupKey), ct);
    }

    private async Task<int> EnqueueAsync(
        Owner owner, RecurringPayment r, string kind, DateOnly draftDate, AlertMessage payload, CancellationToken ct)
    {
        var dedupKey = DedupKey(r, draftDate, kind);
        if (await db.OutboxMessages.AnyAsync(m => m.DedupKey == dedupKey, ct))
            return 0;

        db.OutboxMessages.Add(new OutboxMessage
        {
            Kind = kind,
            OwnerId = owner.Id,
            PayloadJson = JsonSerializer.Serialize(payload),
            Status = OutboxStatus.Pending,
            DedupKey = dedupKey,
        });
        await db.SaveChangesAsync(ct);
        return 1;
    }
}
