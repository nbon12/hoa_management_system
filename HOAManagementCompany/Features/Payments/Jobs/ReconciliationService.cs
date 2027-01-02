using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Webhooks;
using HOAManagementCompany.Infrastructure.Payments;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Stripe;
using PaymentMethod = HOAManagementCompany.Domain.Enums.PaymentMethod;

namespace HOAManagementCompany.Features.Payments.Jobs;

// <!-- REPOWISE:START domain=payments-jobs -->
// Reconciliation sweep (Cloud Scheduler-triggered): resolves ACH transactions stuck Pending past
// their settlement window against Stripe (system-of-record), and retries undelivered/failed
// webhook events from the durable inbox, dead-lettering after a threshold (FR-032/FR-033).
// <!-- REPOWISE:END -->

/// <summary>Backstop for missed webhooks and stuck ACH settlements. Safe to re-run.</summary>
public sealed class ReconciliationService(
    ApplicationDbContext db,
    IStripeGateway gateway,
    WebhookProcessor processor,
    IOptions<PaymentsOptions> options,
    ILogger<ReconciliationService> logger)
{
    private const int MaxWebhookAttempts = 5;

    /// <summary>Longer than a webhook request can run (Cloud Run stops one after 5 minutes).</summary>
    private static readonly TimeSpan WebhookRequestLimit = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Resolves transactions (ACH, and the rare card charge Stripe left processing) still <see cref="TransactionStatus.Pending"/> beyond the
    /// configured window by asking Stripe for the current PaymentIntent status (FR-033).
    /// Returns the number of transactions resolved.
    /// </summary>
    public async Task<int> ResolvePendingAchAsync(CancellationToken ct = default)
    {
        var cutoff = DateTimeOffset.UtcNow.AddHours(-options.Value.ReconcilePendingAchAfterHours);
        var pending = await db.PaymentTransactions
            .Where(t => t.Status == TransactionStatus.Pending
                     && t.CreatedAt <= cutoff
                     && t.StripePaymentIntentId != null
                     // A settlement held for review stays Pending on purpose; an operator owns it now.
                     && !db.SettlementReviewQueue.Any(r => r.TransactionId == t.Id))
            .ToListAsync(ct);

        var resolved = 0;
        foreach (var txn in pending)
        {
            try
            {
                var pi = await gateway.GetPaymentIntentAsync(txn.StripePaymentIntentId!, ct);
                if (pi.Status == "succeeded")
                {
                    var outcome = await processor.SettleSucceededAsync(txn, pi.LatestChargeId, pi.AmountReceived, ct);
                    if (outcome != SettlementOutcome.HeldForReview) resolved++;
                }
                else if (pi.Status is "canceled" or "requires_payment_method")
                {
                    // The same path as the missed webhook, so the draft and the owner's alert follow too.
                    if (await processor.FailAsync(txn, pi.FailureCode, pi.FailureMessage, pendingOnly: true, ct))
                        resolved++;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // One payment Stripe can't answer for must not hold up the rest, the webhook retries or
                // the outbox. It stays Pending, and the next hourly run asks again.
                logger.LogError(ex, "Reconcile could not resolve transaction {TransactionId}", txn.Id);
            }
        }
        if (resolved > 0) logger.LogInformation("Reconcile resolved {Count} pending ACH transaction(s)", resolved);
        return resolved;
    }

    /// <summary>One Stripe call each, so a backlog is worked off over several hourly runs.</summary>
    private const int MaxLookupsPerRun = 100;

    /// <summary>
    /// How long after its last change a payment's payout is still looked for. Longer than a monthly payout
    /// schedule, and not counted from the payment itself: one held for review can settle weeks later.
    /// </summary>
    private static readonly TimeSpan PayoutWindow = TimeSpan.FromDays(60);

    /// <summary>
    /// Fills in the settlement references a settled payment is still missing (FR-037): first the charge's
    /// balance transaction, which the success webhook can't store when it arrives before the payment is
    /// recorded, then the payout that carried it to the bank. A payment has no payout until days after it
    /// settles, so this runs in the hourly sweep. Returns the number of payments matched to a payout.
    /// </summary>
    public async Task<int> CapturePayoutsAsync(CancellationToken ct = default)
    {
        var since = DateTimeOffset.UtcNow - PayoutWindow;
        var waiting = await db.PaymentTransactions
            .Where(t => t.StripePayoutId == null && t.StripeChargeId != null && t.UpdatedAt >= since
                     && t.Status != TransactionStatus.Pending && t.Status != TransactionStatus.Failed)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync(ct);
        if (waiting.Count == 0) return 0;

        foreach (var txn in waiting.Where(t => t.StripeBalanceTransactionId == null).Take(MaxLookupsPerRun))
            await LogStripeErrorsAsync($"settlement of charge {txn.StripeChargeId}", () => processor.AttachSettlementAsync(txn, ct), ct);
        await db.SaveChangesAsync(ct);

        IReadOnlyList<string> payouts = [];
        await LogStripeErrorsAsync("paid payouts", async () =>
            payouts = await gateway.ListPaidPayoutsAsync(waiting[0].CreatedAt, ct), ct);

        var captured = 0;
        foreach (var payoutId in payouts)
            await LogStripeErrorsAsync($"payout {payoutId}", async () =>
            {
                var settled = await gateway.ListPayoutBalanceTransactionsAsync(payoutId, ct);
                captured += await db.PaymentTransactions
                    .Where(t => t.StripePayoutId == null && settled.Contains(t.StripeBalanceTransactionId!))
                    .ExecuteUpdateAsync(u => u.SetProperty(t => t.StripePayoutId, payoutId), ct);
            }, ct);
        return captured;
    }

    // Bookkeeping only: a Stripe error here is logged and the next hourly run tries again.
    private async Task LogStripeErrorsAsync(string what, Func<Task> work, CancellationToken ct)
    {
        try
        {
            await work();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Reconcile could not read {What} from Stripe", what);
        }
    }

    /// <summary>
    /// Re-processes durable inbox events still in <see cref="WebhookProcessingStatus.Received"/>,
    /// dead-lettering after <see cref="MaxWebhookAttempts"/> failed attempts. Leaves recent ones alone,
    /// because their own request may still be working on them. Returns count processed.
    /// </summary>
    public async Task<int> RetryPendingWebhooksAsync(CancellationToken ct = default)
    {
        var pending = await db.WebhookEventInbox
            .Where(w => w.Status == WebhookProcessingStatus.Received
                     && w.ReceivedAt <= DateTimeOffset.UtcNow - WebhookRequestLimit)
            .OrderBy(w => w.ReceivedAt)   // A refund after the payment it takes back.
            .ToListAsync(ct);

        var processed = 0;
        foreach (var inbox in pending)
        {
            // Saved first: a rollback while processing would take the count with it, and the event would be
            // retried for ever instead of being dead-lettered.
            inbox.Attempts++;
            await db.SaveChangesAsync(ct);
            try
            {
                var evt = EventUtility.ParseEvent(inbox.Payload);
                await processor.ProcessAsync(evt, ct, isRetry: true);
                inbox.Status = WebhookProcessingStatus.Processed;
                inbox.ProcessedAt = DateTimeOffset.UtcNow;
                processed++;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Webhook {EventId} failed on attempt {Attempts}", inbox.StripeEventId, inbox.Attempts);
                inbox.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                if (inbox.Attempts >= MaxWebhookAttempts)
                {
                    inbox.Status = WebhookProcessingStatus.DeadLettered;
                    logger.LogError(ex, "Webhook {EventId} dead-lettered after {Attempts} attempts", inbox.StripeEventId, inbox.Attempts);
                }
            }
            await db.SaveChangesAsync(ct);
        }
        return processed;
    }

    /// <summary>
    /// Scrubs recent events that were stored unscrubbed (FR-032a). During a deploy the previous version still
    /// takes webhooks after the migration has cleaned the table, and a rollback brings that version back.
    /// </summary>
    public async Task ScrubRecentPayloadsAsync(CancellationToken ct = default)
    {
        var since = DateTimeOffset.UtcNow.AddDays(-7);
        var recent = await db.WebhookEventInbox.Where(w => w.ReceivedAt >= since)
            .Select(w => new { w.Id, w.Payload }).ToListAsync(ct);
        foreach (var stored in recent)
        {
            var scrubbed = StripePayloadScrubber.Scrub(stored.Payload);
            if (scrubbed != stored.Payload)
                await db.WebhookEventInbox.Where(w => w.Id == stored.Id)
                    .ExecuteUpdateAsync(u => u.SetProperty(w => w.Payload, scrubbed), ct);
        }
    }
}
