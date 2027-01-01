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
}
