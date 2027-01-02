using System.Globalization;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Features.Payments.Dues;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Models;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Infrastructure.Observability;
using HOAManagementCompany.Infrastructure.Payments;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace HOAManagementCompany.Features.Payments.Recurring;

// <!-- REPOWISE:START domain=payments-jobs -->
// Recurring auto-pay draft engine: resolves due mandates, applies fees, charges vaulted methods
// off-session, and writes recurring transactions idempotently per {recurringId}:{period}.
// <!-- REPOWISE:END -->

/// <summary>
/// The amount owed for a draft plus the resident-facing fee, resolved at preview/charge time.
/// </summary>
public readonly record struct DraftPreview(decimal Gross, decimal Fee, decimal Total, DateOnly NextDraftDate);

/// <summary>
/// Drives the recurring auto-pay sweep (FR-010): resolves each active mandate's amount, charges the
/// vaulted method off-session, and posts the result to the append-only ledger. Per-period
/// idempotency (one charge per recurring per month) is enforced via the
/// <see cref="PaymentTransaction.IdempotencyKey"/> filtered-unique index, so a re-run of the sweep
/// is a no-op for periods already drafted.
/// </summary>
public sealed class RecurringDraftService(
    ApplicationDbContext db,
    IStripeGateway gateway,
    FeeCalculator feeCalculator,
    PaymentConfigService configService,
    LedgerService ledger,
    AlertService alerts,
    DuesCalendar dues,
    ILogger<RecurringDraftService> logger)
{
    /// <summary>
    /// Resolves the gross amount due for one recurring mandate: a fixed amount, the property's
    /// monthly assessment, or the current statement balance less payments still clearing (never negative — a credit drafts $0).
    /// </summary>
    /// <param name="comingThrough">For a preview: also count dues that will be charged through that day (039 FR-015).</param>
    public async Task<decimal> ResolveGrossAsync(RecurringPayment r, CancellationToken ct = default, DateOnly? comingThrough = null)
    {
        switch (r.AmountType)
        {
            case RecurringAmountType.Fixed:
                return r.FixedAmount.GetValueOrDefault();
            case RecurringAmountType.Assessment:
                return await db.Properties
                    .Where(p => p.Id == r.PropertyId)
                    .Select(p => p.MonthlyAssessment)
                    .FirstOrDefaultAsync(ct);
            case RecurringAmountType.Balance:
                // A bank payment reaches the ledger only when it settles, days later. Until then it is money
                // already on its way, which must not be drafted a second time.
                var clearing = await db.PaymentTransactions
                    .Where(t => t.PropertyId == r.PropertyId && t.Status == TransactionStatus.Pending)
                    .SumAsync(t => t.GrossAmount, ct);
                var balance = await ledger.GetCurrentBalanceAsync(r.PropertyId, ct) - clearing
                    + (comingThrough is { } day ? await dues.UpcomingAsync(r.PropertyId, day, ct) : 0m);
                return balance > 0m ? balance : 0m;
            default:
                return 0m;
        }
    }

    /// <summary>
    /// A balance can grow after the notice, for example by a charge a manager adds. Then the draft takes what was
    /// announced, and the rest waits for the next one, which is announced too (039 FR-015a).
    /// </summary>
    private static decimal AtMostAnnounced(RecurringPayment r, decimal gross, string period) =>
        r.AmountType == RecurringAmountType.Balance && r.NoticePeriod == period && r.NoticeGross < gross ? r.NoticeGross.Value : gross;

    /// <summary>Previews the next draft: amount due, fee, total, and the next draft date.</summary>
    public async Task<DraftPreview> PreviewAsync(RecurringPayment r, DateOnly today, CancellationToken ct = default)
    {
        var draftDate = NextDraftDate(r.DraftDay, today);
        var gross = AtMostAnnounced(r, await ResolveGrossAsync(r, ct, comingThrough: draftDate), draftDate.ToString("yyyy-MM"));
        var config = await configService.GetForPropertyAsync(r.PropertyId, ct);
        var fee = feeCalculator.Calculate(gross, r.Method, r.MethodFunding, config);
        return new DraftPreview(fee.Gross, fee.Fee, fee.Total, draftDate);
    }

    /// <summary>
    /// How many days ahead a draft is announced. Less than a month, whatever is configured: a schedule keeps one
    /// limit, so the next draft must not be announced before this one is taken. At least a day: a draft is never a surprise.
    /// </summary>
    internal static int LeadDays(HoaPaymentConfig config) => Math.Clamp(config.VariableNoticeLeadDays, 1, 27);

    /// <summary>
    /// The preview for a schedule that is being saved. The resident accepts the amount it shows, so a draft so soon
    /// that no notice may come before it takes no more than that. The caller saves.
    /// </summary>
    public async Task<DraftPreview> PreviewSavedAsync(RecurringPayment r, DateOnly today, CancellationToken ct = default)
    {
        var draftDate = NextDraftDate(r.DraftDay, today);
        // Changing the card, say, doesn't lift what the notice for this draft said: no new one goes out.
        if (r.NoticePeriod == draftDate.ToString("yyyy-MM") && await VariableNoticeService.IsAnnouncedAsync(db, r, draftDate, ct))
            return await PreviewAsync(r, today, ct);

        (r.NoticePeriod, r.NoticeGross) = (null, null);
        var preview = await PreviewAsync(r, today, ct);
        var config = await configService.GetForPropertyAsync(r.PropertyId, ct);
        if (draftDate.DayNumber - today.DayNumber <= LeadDays(config))
            (r.NoticePeriod, r.NoticeGross) = (draftDate.ToString("yyyy-MM"), preview.Gross);
        return preview;
    }

    /// <summary>
    /// When the last draft run of a UTC day starts (infra/modules/environment/scheduler.tf). After it, a
    /// schedule due today waits for next month, and the resident must be told so.
    /// </summary>
    public static readonly TimeOnly LastRunUtc = new(22, 41);

    /// <summary>The first date a schedule saved at <paramref name="now"/> can still draft on.</summary>
    public static DateOnly FirstDraftDate(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        return TimeOnly.FromDateTime(now.UtcDateTime) < LastRunUtc ? today : today.AddDays(1);
    }

    /// <summary>
    /// The next calendar date on which a mandate with <paramref name="draftDay"/> drafts, on or
    /// after <paramref name="today"/>. The day is clamped to the number of days in the target month
    /// (e.g. day 31 in February drafts on the 28th/29th).
    /// </summary>
    public static DateOnly NextDraftDate(int draftDay, DateOnly today)
    {
        var dayThisMonth = Math.Min(draftDay, DateTime.DaysInMonth(today.Year, today.Month));
        var candidate = new DateOnly(today.Year, today.Month, dayThisMonth);
        if (candidate >= today) return candidate;

        var nextMonth = today.AddMonths(1);
        var dayNextMonth = Math.Min(draftDay, DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month));
        return new DateOnly(nextMonth.Year, nextMonth.Month, dayNextMonth);
    }

    /// <summary>
    /// Charges every active mandate whose draft day matches <paramref name="asOf"/>, skipping any
    /// that have already drafted this period or have nothing due. Each charge is recorded as an
    /// immutable <see cref="PaymentTransaction"/> and, on success, posted to the ledger inside its
    /// own retrying transaction so one failed mandate never rolls back the others. An ACH charge
    /// Stripe is still processing is recorded Pending, with no ledger entry until it settles
    /// (FR-005). A declined draft enqueues its failure alert in the same transaction (FR-015,
    /// FR-034), and a paid one its receipt (FR-007f); the caller dispatches the outbox after the sweep.
    /// </summary>
    public async Task<RunDraftsResponse> RunDueDraftsAsync(DateOnly asOf, CancellationToken ct = default)
    {
        // 030 R9 (defense in depth): only properties in Active communities draft, so a schedule left
        // active in an Onboarding or Archived community never charges (SC-005).
        var due = await db.RecurringPayments
            .Where(r => r.Status == "active"
                && r.DraftDay == asOf.Day
                && r.VaultedPaymentMethodId != null
                && r.Property.Community.Status == Domain.Enums.CommunityStatus.Active)
            .ToListAsync(ct);

        int charged = 0, pending = 0, failed = 0, skipped = 0, errors = 0;

        foreach (var r in due)
        {
            var period = asOf.ToString("yyyy-MM");
            var periodKey = PeriodKey(r.Id, period);

            if (await db.PaymentTransactions.AnyAsync(t => t.IdempotencyKey == periodKey, ct))
            {
                skipped++;
                continue;
            }

            var owed = await ResolveGrossAsync(r, ct);
            var gross = AtMostAnnounced(r, owed, period);
            // Saved before the charge, so that it also holds for one whose answer is lost and that the sweep records.
            var limited = gross < owed;
            (r.LimitedOn, r.LimitedTo) = (limited ? asOf : null, limited ? gross : null);
            await db.SaveChangesAsync(ct);
            // No new charge when nothing is owed, or when the schedule was saved after this day's last run:
            // that resident was told their first draft is next month, so a retry must not charge them today.
            var noNewCharge = gross <= 0m || FirstDraftDate(r.UpdatedAt) > asOf;
            var owner = await db.Owners
                .Where(o => o.PropertyId == r.PropertyId)
                .Select(o => new { o.Id, o.StripeCustomerId })
                .FirstOrDefaultAsync(ct);

            if (owner is null || string.IsNullOrWhiteSpace(owner.StripeCustomerId))
            {
                if (noNewCharge) { skipped++; continue; }
                logger.LogWarning("Recurring {RecurringId} has no vaulted Stripe customer; skipping draft.", r.Id);
                FailureSpans.PaymentFailed("failed", "no_vaulted_customer");
                failed++;
                continue;
            }

            var config = await configService.GetForPropertyAsync(r.PropertyId, ct);
            var fee = feeCalculator.Calculate(gross, r.Method, r.MethodFunding, config);
            var amountCents = (long)Math.Round(fee.Total * 100m, MidpointRounding.AwayFromZero);

            StripePaymentIntentResult result;
            try
            {
                // An earlier run may have charged and lost the answer: look over the whole month, because the
                // draft day can have been moved since. Record that charge, at its own amount.
                var monthStart = new DateOnly(asOf.Year, asOf.Month, 1);
                Task<StripePaymentIntentResult?> FindEarlierAsync() =>
                    gateway.FindRecurringChargeAsync(owner.StripeCustomerId!, r.Id, period, monthStart, ct);

                var earlier = await FindEarlierAsync();
                if (earlier is null && noNewCharge)
                {
                    skipped++;
                    continue;
                }
                result = earlier ?? await ChargeAsync(new CreateOffSessionChargeRequest(
                    owner.StripeCustomerId!,
                    r.VaultedPaymentMethodId!,
                    amountCents,
                    "usd",
                    new Dictionary<string, string>
                    {
                        ["propertyId"] = r.PropertyId.ToString(),
                        ["recurringId"] = r.Id.ToString(),
                        ["period"] = period,
                        ["grossAmount"] = fee.Gross.ToString(CultureInfo.InvariantCulture),
                        ["feeAmount"] = fee.Fee.ToString(CultureInfo.InvariantCulture),
                    },
                    IdempotencyKey: periodKey), FindEarlierAsync, ct);
                fee = ChargedAmounts(result);
            }
            catch (ChargeRefusedException) when (noNewCharge)
            {
                skipped++;   // Refused the lookup; there was nothing to draft, so nothing failed.
                continue;
            }
            catch (ChargeRefusedException ex)
            {
                // A final answer like a decline: recorded and alerted, not retried (FR-011a).
                logger.LogWarning(ex, "Stripe refused the draft of recurring {RecurringId}: {Code}", r.Id, ex.Code);
                result = new StripePaymentIntentResult(
                    string.Empty, string.Empty, "refused", 0, "usd", null, null, null, null, null, ex.Code, ex.Message);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // No outcome to record: Stripe was unreachable, or broke off. The others still draft, and a
                // re-run looks for a charge that did go through before it tries this one again.
                logger.LogError(ex, "Recurring {RecurringId} could not be drafted for {Period}; a re-run will retry it", r.Id, period);
                FailureSpans.PaymentFailed("not attempted", "processor_unavailable");
                errors++;
                continue;
            }

            TransactionStatus txnStatus;
            try
            {
                txnStatus = await RecordDraftAsync(r, owner.Id, fee, result, periodKey, asOf, ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                skipped++;   // Another run, or the webhook sweep, recorded this charge first.
                continue;
            }

            switch (txnStatus)
            {
                case TransactionStatus.Succeeded: charged++; break;
                case TransactionStatus.Pending: pending++; break;
                default: failed++; FailureSpans.PaymentFailed("failed", result.FailureCode); break;
            }
        }

        logger.LogInformation("Run-drafts {AsOf:yyyy-MM-dd}: due={Due} charged={Charged} pending={Pending} failed={Failed} skipped={Skipped} errors={Errors}",
            asOf, due.Count, charged, pending, failed, skipped, errors);

        return new RunDraftsResponse(due.Count, charged, failed, skipped, Pending: pending, Errors: errors);
    }

    /// <summary>
    /// Records an auto-pay charge Stripe reports as succeeded that has no transaction here: its answer was
    /// lost, and no later run looked for it because the schedule was turned off, or nothing was owed any
    /// more. Called by the webhook sweep well after the charge, so it isn't one still being recorded.
    /// </summary>
    public async Task RecordLostChargeAsync(
        string paymentIntentId, Guid recurringId, string period, DateOnly chargedOn, CancellationToken ct = default)
    {
        var r = await db.RecurringPayments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == recurringId, ct);
        var ownerId = r is null ? null
            : await db.Owners.Where(o => o.PropertyId == r.PropertyId).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(ct);
        if (r is null || ownerId is null)
        {
            logger.LogError("Auto-pay charge {PaymentIntentId} matches no schedule or owner; not recorded", paymentIntentId);
            return;
        }
        var charge = await gateway.GetPaymentIntentAsync(paymentIntentId, ct);
        await RecordDraftAsync(r, ownerId.Value, ChargedAmounts(charge), charge, PeriodKey(recurringId, period), chargedOn, ct);
        logger.LogWarning("Recorded auto-pay charge {PaymentIntentId}, whose answer the draft run never got", paymentIntentId);
    }

    /// <summary>
    /// Writes one draft's outcome in one transaction: the payment, its draft row, and the ledger entry and
    /// receipt of a success or the alert of a failure.
    /// </summary>
    private async Task<TransactionStatus> RecordDraftAsync(
        RecurringPayment r, Guid ownerId, FeeResult fee, StripePaymentIntentResult result, string periodKey,
        DateOnly draftDate, CancellationToken ct)
    {
        var (txnStatus, draftStatus) = result.Status switch
        {
            "succeeded" => (TransactionStatus.Succeeded, DraftStatus.Paid),
            "processing" => (TransactionStatus.Pending, DraftStatus.Scheduled),
            _ => (TransactionStatus.Failed, DraftStatus.Failed),
        };
        // What was charged, which a schedule changed since then may no longer say.
        var method = result.PaymentMethodType switch
        {
            "card" => PaymentMethod.Card,
            "us_bank_account" => PaymentMethod.Ach,
            _ => r.Method,
        };
        // The schedule's own card or account only describes the charge if that is what was charged.
        var (brand, last4, funding) = method == r.Method
            ? (result.CardBrand ?? result.BankName ?? r.MethodBrand, result.Last4 ?? r.MethodLast4, result.CardFunding ?? r.MethodFunding)
            : (result.CardBrand ?? result.BankName, result.Last4, result.CardFunding);
        var methodLabel = method == PaymentMethod.Card ? "Card" : "ACH";
        var txnId = Guid.NewGuid();

        void DropEarlierAttempt()
        {
            foreach (var entry in db.ChangeTracker.Entries().ToList())
                if (entry.Entity is PaymentTransaction p && p.Id == txnId
                    || entry.Entity is DraftEntry d && d.TransactionId == txnId
                    || entry.Entity is LedgerEntry l && l.TransactionId == txnId
                    || entry.Entity is Receipt c && c.TransactionId == txnId
                    || entry.Entity is OutboxMessage m && m.TransactionId == txnId)
                    entry.State = EntityState.Detached;
        }

        var strategy = db.Database.CreateExecutionStrategy();
        try
        {
            await strategy.ExecuteAsync(async () =>
            {
                // Built per attempt, without the rows of the last one, so a retried unit can't write them twice.
                DropEarlierAttempt();
                var txn = new PaymentTransaction
                {
                    Id = txnId,
                    PropertyId = r.PropertyId,
                    OwnerId = ownerId,
                    PaidByUserId = r.EnrolledByUserId,
                    StripePaymentIntentId = result.Id.Length == 0 ? null : result.Id,
                    StripeChargeId = result.LatestChargeId,
                    GrossAmount = fee.Gross,
                    FeeAmount = fee.Fee,
                    Total = fee.Total,
                    Currency = result.Currency,
                    Status = txnStatus,
                    PaymentMethod = method,
                    CardFunding = funding,
                    MaskedMethod = ReceiptFactory.MaskMethod(method, brand, last4),
                    FailureCode = result.FailureCode,
                    FailureMessage = result.FailureMessage,
                    IsRecurring = true,
                    IdempotencyKey = periodKey,
                };

                await using var tx = await db.Database.BeginTransactionAsync(ct);
                db.PaymentTransactions.Add(txn);
                db.DraftEntries.Add(new DraftEntry
                {
                    Id = Guid.NewGuid(),
                    PropertyId = r.PropertyId,
                    DraftDate = draftDate,
                    SourceLabel = $"Auto-Pay – {methodLabel}",
                    Amount = fee.Total,
                    Status = draftStatus,
                    TransactionId = txnId,
                });
                if (txnStatus == TransactionStatus.Failed)
                    await alerts.EnqueueFailureAlertAsync(txn, txn.FailureCode, draftDate, ct);
                await db.SaveChangesAsync(ct);

                if (txnStatus == TransactionStatus.Succeeded)
                {
                    await alerts.IssueReceiptAsync(txn, draftDate, ct);
                    await ledger.AddPaymentAsync(r.PropertyId, txnId, fee.Gross,
                        $"Auto-Pay – {methodLabel} – {txn.StripeChargeId}",
                        entryDate: draftDate, ct: ct);
                }

                await tx.CommitAsync(ct);
            });
        }
        finally
        {
            DropEarlierAttempt();   // Nothing of a failed unit may ride on the caller's next save.
        }
        return txnStatus;
    }

    private const int MaxChargeKeys = 10;

    /// <summary>
    /// Charges under the month's idempotency key. Stripe answers a used key with what it stored, an error
    /// included, for a day or more. So when a key is spent and no charge came of it, the next one in a
    /// fixed sequence is tried: two runs at once walk the same sequence, so they still can't both charge.
    /// </summary>
    private async Task<StripePaymentIntentResult> ChargeAsync(
        CreateOffSessionChargeRequest request, Func<Task<StripePaymentIntentResult?>> findEarlier, CancellationToken ct)
    {
        for (var n = 1; ; n++)
        {
            try
            {
                return await gateway.ChargeOffSessionAsync(
                    n == 1 ? request : request with { IdempotencyKey = $"{request.IdempotencyKey}:{n}" }, ct);
            }
            catch (IdempotencyKeySpentException) when (n < MaxChargeKeys)
            {
                if (await findEarlier() is { } charge) return charge;
            }
        }
    }

    internal static string PeriodKey(Guid recurringId, string period) => $"draft:{recurringId:N}:{period}";

    /// <summary>The amounts stamped on a charge when it was made.</summary>
    private static FeeResult ChargedAmounts(StripePaymentIntentResult charge)
    {
        decimal Amount(string key) => decimal.Parse(charge.Metadata![key], NumberStyles.Number, CultureInfo.InvariantCulture);
        return new FeeResult(Amount("grossAmount"), Amount("feeAmount"), Amount("grossAmount") + Amount("feeAmount"));
    }
}
