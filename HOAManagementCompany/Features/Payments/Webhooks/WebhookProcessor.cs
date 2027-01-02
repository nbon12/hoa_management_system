using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Recurring;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Features.Payments.Settlement;
using HOAManagementCompany.Infrastructure.Observability;
using HOAManagementCompany.Infrastructure.Payments;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Stripe;
using PaymentMethod = HOAManagementCompany.Domain.Enums.PaymentMethod;

namespace HOAManagementCompany.Features.Payments.Webhooks;

// <!-- REPOWISE:START domain=payments-webhooks -->
// Durable Stripe webhook lifecycle handling: payment success/failure (incl. deferred ACH ledger),
// partial/cumulative refunds, dispute create/resolve, and ACH return-after-settlement. Each handler
// is idempotent via terminal-status guards and writes compensating (never mutating) ledger entries.
// <!-- REPOWISE:END -->

/// <summary>
/// Applies a verified Stripe event to local state. Resolves the owning
/// <see cref="PaymentTransaction"/> by Stripe reference, never mutates ledger rows (only appends
/// compensating entries), and is safe to re-run (FR-014, FR-017).
/// </summary>
/// <summary>What <see cref="WebhookProcessor.SettleSucceededAsync"/> did with a succeeded payment.</summary>
public enum SettlementOutcome
{
    /// <summary>This call wrote the credit and moved the transaction to Succeeded.</summary>
    Settled,
    /// <summary>Already settled (card path, an earlier settler, or a collapsed replay); no new credit.</summary>
    AlreadySettled,
    /// <summary>Amount mismatch: no credit, transaction left Pending, review record exists.</summary>
    HeldForReview,
}

public sealed class WebhookProcessor(
    ApplicationDbContext db,
    LedgerService ledger,
    PaymentConfigService config,
    IStripeGateway gateway,
    AlertService alerts,
    RecurringDraftService drafts,
    DeclinedPaymentRecorder declines,
    PaymentMetrics metrics,
    ILogger<WebhookProcessor> logger)
{
    /// <param name="isRetry">
    /// True from the reconcile sweep, at least 10 minutes after the event. By then a charge that still has
    /// no transaction was never recorded, rather than being recorded right now.
    /// </param>
    public async Task ProcessAsync(Event evt, CancellationToken ct = default, bool isRetry = false)
    {
        switch (evt.Type)
        {
            case "payment_intent.succeeded":
                await HandleSucceededAsync((PaymentIntent)evt.Data.Object, isRetry, ct);
                break;
            case "payment_intent.payment_failed":
                await HandleFailedAsync((PaymentIntent)evt.Data.Object, ct);
                break;
            // Not charge.refund.updated: its payload is a Refund object, not a Charge. charge.refunded
            // fires for every full or partial refund with the cumulative amount_refunded (FR-014b).
            case "charge.refunded":
                await HandleRefundAsync((Charge)evt.Data.Object, ct);
                break;
            case "charge.dispute.created":
                await HandleDisputeCreatedAsync((Dispute)evt.Data.Object, ct);
                break;
            case "charge.dispute.closed":
                await HandleDisputeClosedAsync((Dispute)evt.Data.Object, ct);
                break;
            default:
                logger.LogInformation("Unhandled Stripe event type {EventType} ({EventId})", evt.Type, evt.Id);
                break;
        }
    }

    private async Task HandleSucceededAsync(PaymentIntent pi, bool isRetry, CancellationToken ct)
    {
        var txn = await FindByIntentAsync(pi.Id, ct);
        if (txn is null && Guid.TryParse(pi.Metadata?.GetValueOrDefault("recurringId"), out var recurringId)
            && pi.Metadata.TryGetValue("period", out var period))
        {
            // Usually the draft job is still saving it. Failing keeps the event for the sweep, which then
            // finds the transaction, or records the charge if its answer was lost.
            if (!isRetry) throw new InvalidOperationException("Auto-pay charge not recorded yet; the sweep will retry.");
            await drafts.RecordLostChargeAsync(pi.Id, recurringId, period, DateOnly.FromDateTime(pi.Created), ct);
            txn = await FindByIntentAsync(pi.Id, ct);   // On to its settlement references, like any other.
        }
        if (txn is null) { LogUnknown("payment_intent.succeeded", pi.Id); return; }
        await SettleSucceededAsync(txn, pi.LatestChargeId, pi.AmountReceived, ct);
    }

    // <!-- REPOWISE:START domain=payments-settlement -->
    // Deferred (ACH) settlement, 018 Sub-spec B: the status flip, ledger credit and receipt commit in
    // one transaction (FR-B1); the partial unique index IX_LedgerEntries_TransactionId_EntryType is the
    // exactly-once guarantee across instances — a second settler's credit INSERT is caught and
    // collapsed to a no-op replay (FR-B2/B3); and a provider amount that differs from the server
    // total in integer minor units writes no credit and is queued in SettlementReviewQueue (FR-B5).
    // <!-- REPOWISE:END -->

    /// <summary>
    /// Marks a transaction settled: attaches settlement references and, for a still-Pending ACH
    /// charge, writes the deferred ledger credit + receipt. The status transition, credit and receipt
    /// commit together (018 FR-B1). Exactly one credit results under redelivery, a crash replay or a
    /// concurrent reconciliation sweep, because the settlement-credit unique index rejects a second
    /// one and that rejection collapses to a replay (FR-B2/B3). A credit is written only when
    /// <paramref name="amountReceivedMinor"/> equals the server total exactly in minor units;
    /// otherwise the settlement is held for review (FR-B5). Shared by the webhook and the
    /// reconciliation sweep (FR-033).
    /// </summary>
    public async Task<SettlementOutcome> SettleSucceededAsync(
        PaymentTransaction txn, string? chargeId, long amountReceivedMinor, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(chargeId)) txn.StripeChargeId = chargeId;
        await AttachSettlementAsync(txn, ct);   // Provider call stays outside the database transaction.

        // Card already settled at confirm; only ACH defers the ledger entry until settlement (FR-007 ACH).
        if (txn.Status != TransactionStatus.Pending)
        {
            txn.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return SettlementOutcome.AlreadySettled;
        }

        // A credit already on the ledger (a pre-018 half-settled row) settles the question before
        // the amount check: finish it without a second credit instead of holding it for review.
        if (await db.LedgerEntries.AnyAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Payment, ct))
        {
            await CollapseSettlementReplayAsync(txn, SettlementReferences.From(txn), ct);
            return SettlementOutcome.AlreadySettled;
        }

        // An open review item means an operator owns this payment now: no event credits it, even one
        // reporting a matching amount, until the item is dismissed (FR-B5).
        if (await db.SettlementReviewQueue.AnyAsync(r => r.TransactionId == txn.Id && r.Status == SettlementReviewStatus.Open, ct))
        {
            txn.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return SettlementOutcome.HeldForReview;
        }

        if (!SettlementAmounts.Matches(txn.Total, amountReceivedMinor))
        {
            await HoldForReviewAsync(txn, amountReceivedMinor, ct);
            return SettlementOutcome.HeldForReview;
        }

        return await CreditSettlementAsync(txn, ct);
    }

    /// <summary>
    /// Closes a review item and applies the operator's decision to its held payment in one
    /// database transaction, so the item and the payment can't disagree after a crash (FR-B5).
    /// The item row is locked; it must still be Open (else 409 ALREADY_CLOSED).
    /// <see cref="SettlementReviewStatus.Dismissed"/>: the mismatch was benign, so the payment settles
    /// normally at the server amounts (one credit, a receipt). It must still be Pending, else 409
    /// PAYMENT_NOT_PENDING naming its status, and nothing is recorded.
    /// <see cref="SettlementReviewStatus.Resolved"/>: handled outside the ledger. A Pending payment
    /// closes as Failed with no credit; one that already moved on (refunded, failed) keeps its status.
    /// </summary>
    public async Task<SettlementReviewItem> CloseReviewAsync(
        Guid itemId, SettlementReviewStatus decision, Guid? resolvedByUserId, string note, CancellationToken ct = default)
    {
        SettlementReviewItem? item = null;
        PaymentTransaction? txn = null;
        var strategy = db.Database.CreateExecutionStrategy();
        try
        {
            await strategy.ExecuteAsync(async () =>
            {
                if (txn is not null) DiscardPendingSettlementWrites(txn);
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                item = await db.SettlementReviewQueue
                    .FromSqlInterpolated($"SELECT * FROM \"SettlementReviewQueue\" WHERE \"Id\" = {itemId} FOR UPDATE")
                    .FirstOrDefaultAsync(ct)
                    ?? throw new DomainException("NOT_FOUND", "Settlement review item not found.", StatusCodes.Status404NotFound);
                if (item.Status != SettlementReviewStatus.Open)
                    throw new DomainException("ALREADY_CLOSED", "Settlement review item is already closed.", StatusCodes.Status409Conflict);

                txn = await db.PaymentTransactions.FirstAsync(t => t.Id == item.TransactionId, ct);
                if (decision == SettlementReviewStatus.Dismissed)
                {
                    if (txn.Status != TransactionStatus.Pending)
                        throw new DomainException("PAYMENT_NOT_PENDING",
                            $"The payment is {txn.Status}, so dismissing can't settle it. Resolve the item instead.",
                            StatusCodes.Status409Conflict);
                    if (!await WriteSettlementCreditAsync(txn, ct))
                        throw new DomainException("PAYMENT_NOT_PENDING",
                            "The payment changed while it was being dismissed. Re-check it and resolve the item instead.",
                            StatusCodes.Status409Conflict);
                }
                else
                {
                    // Conditional, so a payment a concurrent webhook just moved on keeps its state.
                    var now = DateTimeOffset.UtcNow;
                    await db.PaymentTransactions
                        .Where(t => t.Id == txn.Id && t.Status == TransactionStatus.Pending)
                        .ExecuteUpdateAsync(u => u
                            .SetProperty(t => t.Status, TransactionStatus.Failed)
                            .SetProperty(t => t.FailureCode, "settlement_review_resolved")
                            .SetProperty(t => t.UpdatedAt, now), ct);
                    await SetDraftStatusAsync(txn, DraftStatus.Failed, ct, onlyScheduled: true);
                }

                item.Status = decision;
                item.ResolvedAt = DateTimeOffset.UtcNow;
                item.ResolvedByUserId = resolvedByUserId;
                item.ResolutionNote = note;
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            });
        }
        catch
        {
            db.ChangeTracker.Clear();   // nothing from the rolled-back unit may ride on a later save
            throw;
        }
        metrics.RecordPaymentProcessed(decision == SettlementReviewStatus.Dismissed ? "succeeded" : "review_resolved");
        return item!;
    }

    /// <summary>
    /// Status flip, ledger credit and receipt, inside the caller's transaction. The flip is a
    /// conditional UPDATE (… WHERE Status = Pending): it takes the row lock, writes only the settlement
    /// columns, and changes nothing if a concurrent webhook (refund, failure, another settler) already
    /// moved the payment on. Returns false in that case, with no credit written.
    /// </summary>
    private async Task<bool> WriteSettlementCreditAsync(PaymentTransaction txn, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        string? chargeId = txn.StripeChargeId, balanceTxn = txn.StripeBalanceTransactionId, payout = txn.StripePayoutId;
        decimal? processorFee = txn.ProcessorFeeAmount;
        var flipped = await db.PaymentTransactions
            .Where(t => t.Id == txn.Id && t.Status == TransactionStatus.Pending)
            .ExecuteUpdateAsync(u => u
                .SetProperty(t => t.Status, TransactionStatus.Succeeded)
                .SetProperty(t => t.UpdatedAt, now)
                .SetProperty(t => t.StripeChargeId, t => chargeId ?? t.StripeChargeId)
                .SetProperty(t => t.StripeBalanceTransactionId, t => balanceTxn ?? t.StripeBalanceTransactionId)
                .SetProperty(t => t.ProcessorFeeAmount, t => processorFee ?? t.ProcessorFeeAmount)
                .SetProperty(t => t.StripePayoutId, t => payout ?? t.StripePayoutId), ct);
        if (flipped == 0) return false;

        // Read the row back, so the tracked copy matches it. Marking the copy Unchanged instead would put its
        // old values back, and a later save in the same scope would then undo the settlement.
        await db.Entry(txn).ReloadAsync(ct);
        await ledger.AddPaymentAsync(txn.PropertyId, txn.Id, txn.GrossAmount,
            $"{(txn.IsRecurring ? "Auto-Pay" : "Online Payment")} – {(txn.PaymentMethod == PaymentMethod.Card ? "Card" : "ACH")} – {txn.StripeChargeId}", ct: ct);
        await SetDraftStatusAsync(txn, DraftStatus.Paid, ct);
        await alerts.IssueReceiptAsync(txn, ct: ct);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>The atomic credit itself: status flip, ledger credit and receipt in one unit.</summary>
    private async Task<SettlementOutcome> CreditSettlementAsync(PaymentTransaction txn, CancellationToken ct)
    {
        // Settlement references gathered above; kept so a collapsed replay can still store them.
        var references = SettlementReferences.From(txn);

        try
        {
            // The retrying strategy re-runs the whole unit on a transient disconnect; each attempt
            // first drops the previous attempt's unsaved credit/receipt so a retry can't double them.
            var strategy = db.Database.CreateExecutionStrategy();
            var credited = false;
            await strategy.ExecuteAsync(async () =>
            {
                DiscardPendingSettlementWrites(txn);
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                credited = await WriteSettlementCreditAsync(txn, ct);
                if (credited) await tx.CommitAsync(ct);
            });
            if (!credited)
            {
                // Someone else moved it off Pending first; keep their state.
                DiscardPendingSettlementWrites(txn);
                await db.Entry(txn).ReloadAsync(ct);
                return SettlementOutcome.AlreadySettled;
            }
            metrics.RecordPaymentProcessed("succeeded");
            return SettlementOutcome.Settled;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex, PaymentIndexNames.SettlementCredit))
        {
            await CollapseSettlementReplayAsync(txn, references, ct);
            return SettlementOutcome.AlreadySettled;
        }
        catch
        {
            // The database rolled the unit back; drop it from the change tracker too, so the
            // caller's next SaveChanges (e.g. the webhook inbox recording the error) can't write a
            // half-settlement after the fact (FR-B1).
            DiscardPendingSettlementWrites(txn);
            await db.Entry(txn).ReloadAsync(CancellationToken.None);
            throw;
        }
    }

    /// <summary>
    /// Another settler already wrote this transaction's credit (redelivery, reconcile race, or a
    /// pre-018 half-settled row). Drop this attempt's writes and keep the existing credit. If the
    /// stored row is still Pending — a credit committed without its status flip before 018 — finish
    /// the status and receipt without crediting again.
    /// </summary>
    private async Task CollapseSettlementReplayAsync(
        PaymentTransaction txn, SettlementReferences references, CancellationToken ct)
    {
        DiscardPendingSettlementWrites(txn);
        await db.Entry(txn).ReloadAsync(ct);
        logger.LogInformation(
            "Settlement credit for transaction {TransactionId} already exists; replay collapsed with no new credit",
            txn.Id);

        // The reload dropped the charge and payout references fetched for this event; keep any the
        // stored row lacks, so reconciliation data isn't lost on the collapse path.
        references.FillMissing(txn);
        txn.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        if (txn.Status != TransactionStatus.Pending) return;

        // A credited row still Pending (pre-018 half state). Several settlers can get here at once,
        // so the flip is conditional: only the one whose UPDATE moves it off Pending adds the
        // receipt, in the same transaction; the rest see 0 rows and stop.
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            DiscardPendingSettlementWrites(txn);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var flipped = await db.PaymentTransactions
                .Where(t => t.Id == txn.Id && t.Status == TransactionStatus.Pending)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(t => t.Status, TransactionStatus.Succeeded)
                    .SetProperty(t => t.UpdatedAt, DateTimeOffset.UtcNow), ct);
            if (flipped == 1)
            {
                await SetDraftStatusAsync(txn, DraftStatus.Paid, ct);
                await alerts.IssueReceiptAsync(txn, ct: ct);
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
        });
        await db.Entry(txn).ReloadAsync(ct);
    }

    /// <summary>The settlement references a settler gathers before its database transaction.</summary>
    private sealed record SettlementReferences(
        string? ChargeId, string? BalanceTransactionId, decimal? ProcessorFeeAmount, string? PayoutId)
    {
        public static SettlementReferences From(PaymentTransaction t) =>
            new(t.StripeChargeId, t.StripeBalanceTransactionId, t.ProcessorFeeAmount, t.StripePayoutId);

        public void FillMissing(PaymentTransaction t)
        {
            t.StripeChargeId ??= ChargeId;
            t.StripeBalanceTransactionId ??= BalanceTransactionId;
            t.ProcessorFeeAmount ??= ProcessorFeeAmount;
            t.StripePayoutId ??= PayoutId;
        }
    }

    /// <summary>
    /// Blocks the credit for a settlement whose provider amount differs from the server total and
    /// records it once in the review queue (FR-B5). The transaction stays Pending; no ledger row.
    /// </summary>
    private async Task HoldForReviewAsync(PaymentTransaction txn, long amountReceivedMinor, CancellationToken ct)
    {
        txn.UpdatedAt = DateTimeOffset.UtcNow;
        var alreadyQueued = await db.SettlementReviewQueue.AnyAsync(r => r.TransactionId == txn.Id, ct);
        SettlementReviewItem? item = null;
        if (!alreadyQueued)
        {
            item = new SettlementReviewItem
            {
                Id = Guid.NewGuid(),
                PropertyId = txn.PropertyId,
                TransactionId = txn.Id,
                ExpectedAmount = txn.Total,
                ProviderAmount = SettlementAmounts.FromMinorUnits(amountReceivedMinor),
                Currency = txn.Currency,
            };
            db.SettlementReviewQueue.Add(item);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (item is not null && IsUniqueViolation(ex, null))
        {
            // A concurrent settler queued it first; one review record is enough.
            db.Entry(item).State = EntityState.Detached;
            await db.SaveChangesAsync(ct);
        }

        logger.LogWarning(
            "Settlement amount mismatch for transaction {TransactionId} property {PropertyId}: expected {Expected} minor units, provider reported {Provider}; credit blocked for review",
            txn.Id, txn.PropertyId, SettlementAmounts.ToMinorUnits(txn.Total), amountReceivedMinor);
        if (!alreadyQueued) metrics.RecordPaymentProcessed("held_for_review");
    }

    /// <summary>
    /// Detaches every tracked ledger, receipt, outbox and draft row for this transaction, whatever its state: a failed
    /// attempt's SaveChanges can leave them Unchanged although its transaction rolled back.
    /// </summary>
    private void DiscardPendingSettlementWrites(PaymentTransaction txn)
    {
        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            if ((entry.Entity is LedgerEntry le && le.TransactionId == txn.Id)
                || (entry.Entity is Receipt r && r.TransactionId == txn.Id)
                || (entry.Entity is OutboxMessage m && m.TransactionId == txn.Id)
                || (entry.Entity is DraftEntry d && d.TransactionId == txn.Id))
                entry.State = EntityState.Detached;
        }
    }

    /// <summary>
    /// False only for a payment the amount cross-check held and that was never credited (FR-B5):
    /// its refund or chargeback has nothing to take back from the owner. Every other payment is
    /// treated as credited, as before 018.
    /// </summary>
    private async Task<bool> HasSettlementCreditAsync(PaymentTransaction txn, CancellationToken ct) =>
        !await db.SettlementReviewQueue.AnyAsync(r => r.TransactionId == txn.Id, ct)
        || await db.LedgerEntries.AnyAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Payment, ct);

    private static bool IsUniqueViolation(DbUpdateException ex, string? constraint) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
        && (constraint is null || pg.ConstraintName == constraint);

    private async Task HandleFailedAsync(PaymentIntent pi, CancellationToken ct)
    {
        var txn = await FindByIntentAsync(pi.Id, ct);

        // A resident can try again on the same intent, with the same or another method, so this decline may
        // belong to no transaction yet, or to another try than the recorded one. Record it as its own attempt
        // and leave the transaction alone (FR-007).
        var intent = IntentDetails.From(pi.Metadata);
        var decline = StripeDecline.From(pi.LastPaymentError);
        if (intent is not null && decline is not null && (txn is null || IsAnotherAttempt(txn, intent, decline, pi.LatestChargeId)))
        {
            var recorded = await declines.RecordAsync(intent, pi.Id, pi.Currency ?? "usd", decline, ct);
            if (recorded is not null)
            {
                metrics.RecordPaymentProcessed("failed");
                FailureSpans.PaymentFailed("failed", decline.Code);
            }
            return;
        }
        if (txn is null) { LogUnknown("payment_intent.payment_failed", pi.Id); return; }
        await FailAsync(txn, pi.LastPaymentError?.Code, pi.LastPaymentError?.Message, ct: ct);
    }

    /// <summary>
    /// Whether a decline is of another try than the recorded payment. An error that names no charge is judged
    /// by the intent's latest one as of the event: if that isn't the recorded payment's, the try came before
    /// it. Failing that, the kind of method tells, and a card payment that went through can't be the one declined.
    /// </summary>
    private static bool IsAnotherAttempt(
        PaymentTransaction txn, IntentDetails intent, StripeDecline decline, string? latestChargeId)
    {
        if (txn.StripeChargeId is not null)
        {
            if ((decline.ChargeId ?? latestChargeId) != txn.StripeChargeId) return true;
            if (decline.ChargeId is not null) return false;
        }
        return (decline.MethodType is not null && intent.ChargedMethod(decline.MethodType) != txn.PaymentMethod)
            || txn is { PaymentMethod: PaymentMethod.Card, Status: not TransactionStatus.Pending };
    }

    /// <summary>
    /// Records a payment Stripe reports as failed: a settled ACH debit becomes Returned with its credit
    /// reversed (FR-014c), an open one becomes Failed. The status, the linked auto-pay draft, the
    /// opted-in owner's alert and any ledger entries commit together, decided on the locked row, so a
    /// concurrent settler or a second report changes nothing twice. Shared by the webhook and the
    /// reconciliation sweep (FR-033), which passes <paramref name="pendingOnly"/> because what it read
    /// from Stripe says nothing about a payment that has settled since. Returns whether anything changed.
    /// </summary>
    public Task<bool> FailAsync(
        PaymentTransaction txn, string? code, string? message, bool pendingOnly = false, CancellationToken ct = default) =>
        ChangeLockedAsync(txn, async () =>
        {
            string outcome;
            if (txn.Status == TransactionStatus.Succeeded && txn.PaymentMethod == PaymentMethod.Ach && !pendingOnly)
            {
                // A previously-settled ACH debit was returned (e.g. R01 insufficient funds) — FR-014c.
                outcome = "returned";
                txn.Status = TransactionStatus.Returned;
                txn.ReturnCode = code;
                await ledger.AddCompensatingChargeAsync(txn.PropertyId, txn.Id, txn.GrossAmount,
                    LedgerEntryType.Reversal, $"ACH return – {txn.ReturnCode ?? "unknown"}", ct: ct);
                await ApplyNsfFeeAsync(txn, ct);
            }
            else if (txn.Status == TransactionStatus.Pending)   // A card that succeeded can't fail afterwards.
            {
                outcome = "failed";
                txn.Status = TransactionStatus.Failed;
                txn.FailureCode = code;
                txn.FailureMessage = Scrub(message);
            }
            else
            {
                return null;
            }

            await SetDraftStatusAsync(txn, DraftStatus.Failed, ct);
            // Only a recurring payment alerts (FR-014c, FR-015): a one-time failure is shown inline.
            if (txn.IsRecurring) await alerts.EnqueueFailureAlertAsync(txn, code, ct: ct);
            return outcome;
        }, ct);

    /// <summary>
    /// Applies one processor event to a payment on its locked, freshly read row, and commits everything it
    /// writes together. Two reports at once (a webhook and the reconcile sweep retrying it) therefore take
    /// turns, and the second sees what the first did. <paramref name="change"/> returns the metric to
    /// record, or null to change nothing. Returns whether anything changed.
    /// </summary>
    private async Task<bool> ChangeLockedAsync(PaymentTransaction txn, Func<Task<string?>> change, CancellationToken ct)
    {
        string? outcome = null;
        try
        {
            var strategy = db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                outcome = null;
                DiscardPendingSettlementWrites(txn);
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"PaymentTransactions\" WHERE \"Id\" = {txn.Id} FOR UPDATE", ct);
                await db.Entry(txn).ReloadAsync(ct);

                outcome = await change();
                if (outcome is null) return;
                txn.UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            });
        }
        catch
        {
            // Rolled back, so drop it from the tracker too: the caller's next SaveChanges (the webhook
            // inbox recording the error) must not write half of it.
            DiscardPendingSettlementWrites(txn);
            await db.Entry(txn).ReloadAsync(CancellationToken.None);
            throw;
        }
        if (outcome is not null) metrics.RecordPaymentProcessed(outcome);
        if (outcome is "failed" or "returned" or "dispute_lost")
            FailureSpans.PaymentFailed(outcome, txn.ReturnCode ?? txn.FailureCode);
        return outcome is not null;
    }

    /// <summary>
    /// Moves the auto-pay draft behind this transaction in step with it (FR-010b). Tracked, not saved:
    /// the caller's SaveChanges commits both together. A one-time payment has no draft.
    /// <paramref name="onlyScheduled"/> closes a draft that never settled and leaves a paid one alone.
    /// </summary>
    private async Task SetDraftStatusAsync(
        PaymentTransaction txn, DraftStatus status, CancellationToken ct, bool onlyScheduled = false)
    {
        if (!txn.IsRecurring) return;
        var draft = await db.DraftEntries.FirstOrDefaultAsync(d => d.TransactionId == txn.Id, ct);
        if (draft is null || (onlyScheduled && draft.Status != DraftStatus.Scheduled)) return;
        draft.Status = status;
    }

    private async Task HandleRefundAsync(Charge charge, CancellationToken ct)
    {
        var txn = await FindByChargeAsync(charge.Id, ct);
        // A refund of an auto-pay charge that isn't recorded yet waits, like its success, for the sweep.
        if (txn is null && charge.Metadata?.ContainsKey("recurringId") == true)
            throw new InvalidOperationException("Refund of an auto-pay charge that isn't recorded yet; the sweep will retry.");
        if (txn is null) { LogUnknown("charge.refunded", charge.Id); return; }

        await ChangeLockedAsync(txn, async () =>
        {
            var cumulative = charge.AmountRefunded / 100m;       // Stripe's cumulative source of truth (FR-014b).
            if (cumulative <= txn.CumulativeRefundedAmount) return null;   // Idempotent: already applied.

            // Only the principal (GrossAmount) was credited to the owner's ledger; the card fee is HOA
            // fee-income (FR-004d). So a refund restores at most the principal: refunded fee money goes
            // back to the card but adds nothing to the owner's balance.
            var principalDelta = Math.Min(cumulative, txn.GrossAmount)
                                 - Math.Min(txn.CumulativeRefundedAmount, txn.GrossAmount);

            txn.CumulativeRefundedAmount = cumulative;
            txn.Status = cumulative >= txn.Total ? TransactionStatus.Refunded : TransactionStatus.PartiallyRefunded;
            // A payment never credited to the owner (e.g. held for review) has nothing to take back.
            if (principalDelta > 0m && await HasSettlementCreditAsync(txn, ct))
                await ledger.AddCompensatingChargeAsync(txn.PropertyId, txn.Id, principalDelta,
                    LedgerEntryType.Refund, $"Refund – {charge.Id}", ct: ct);
            // A held draft that is refunded in full never settles; a paid draft stays Paid.
            if (txn.Status == TransactionStatus.Refunded)
                await SetDraftStatusAsync(txn, DraftStatus.Failed, ct, onlyScheduled: true);
            return txn.Status == TransactionStatus.Refunded ? "refunded" : "partially_refunded";
        }, ct);
    }

    private async Task HandleDisputeCreatedAsync(Dispute dispute, CancellationToken ct)
    {
        var txn = await FindByChargeAsync(dispute.ChargeId, ct);
        if (txn is null) { await WaitIfAutoPayAsync(dispute, ct); LogUnknown("charge.dispute.created", dispute.ChargeId); return; }

        await ChangeLockedAsync(txn, async () =>
        {
            if (txn.Status == TransactionStatus.Disputed) return null;

            // The dispute is always recorded (Disputed blocks a review dismiss while it is open). Only a
            // payment the owner was credited for has anything to claw back: a held, never-credited one
            // (FR-B5) gets no chargeback.
            txn.Status = TransactionStatus.Disputed;
            if (await HasSettlementCreditAsync(txn, ct))
                await ledger.AddCompensatingChargeAsync(txn.PropertyId, txn.Id, txn.GrossAmount,
                    LedgerEntryType.Chargeback, $"Dispute opened – {dispute.Id}", ct: ct);
            return "disputed";
        }, ct);
    }

    /// <summary>
    /// A dispute of an auto-pay charge that isn't recorded yet waits for the sweep, like its success and
    /// refunds. A dispute doesn't carry the charge's metadata, so this asks Stripe for it.
    /// </summary>
    private async Task WaitIfAutoPayAsync(Dispute dispute, CancellationToken ct)
    {
        if (dispute.PaymentIntentId is null) return;
        var charge = await gateway.GetPaymentIntentAsync(dispute.PaymentIntentId, ct);
        if (charge.Metadata?.ContainsKey("recurringId") == true)
            throw new InvalidOperationException("Dispute of an auto-pay charge that isn't recorded yet; the sweep will retry.");
    }

    private async Task HandleDisputeClosedAsync(Dispute dispute, CancellationToken ct)
    {
        var txn = await FindByChargeAsync(dispute.ChargeId, ct);
        if (txn is null) { await WaitIfAutoPayAsync(dispute, ct); LogUnknown("charge.dispute.closed", dispute.ChargeId); return; }

        await ChangeLockedAsync(txn, async () =>
        {
            string outcome;
            if (dispute.Status == "won")
            {
                // A win restores only a chargeback that actually stands (a held payment's dispute posted none).
                // A Credit, not a Payment: the one Payment entry per transaction is the settlement
                // credit, which the settlement-credit unique index guards (018 FR-B2).
                if (await ChargebackOutstandingAsync(txn, ct))
                    await ledger.AddPaymentAsync(txn.PropertyId, txn.Id, txn.GrossAmount,
                        $"Dispute won – funds restored – {dispute.Id}", entryType: LedgerEntryType.Credit, ct: ct);
                // Back to where it was before the dispute: settled if it was credited; still held if its
                // review item is open; otherwise the operator already resolved it, so it stays closed.
                txn.Status = await HasSettlementCreditAsync(txn, ct) ? TransactionStatus.Succeeded
                    : await db.SettlementReviewQueue.AnyAsync(r => r.TransactionId == txn.Id && r.Status == SettlementReviewStatus.Open, ct)
                        ? TransactionStatus.Pending
                        : TransactionStatus.Failed;
                outcome = "dispute_won";
            }
            else if (dispute.Status == "lost" && txn.Status != TransactionStatus.DisputeLost)   // One fee per loss.
            {
                txn.Status = TransactionStatus.DisputeLost;
                // No fee for a held payment the owner was never credited for.
                if (await HasSettlementCreditAsync(txn, ct)) await ApplyNsfFeeAsync(txn, ct);
                outcome = "dispute_lost";
            }
            else
            {
                return null;
            }
            // A held, never-credited draft whose dispute closed it for good never settles.
            if (txn.Status is TransactionStatus.DisputeLost or TransactionStatus.Failed)
                await SetDraftStatusAsync(txn, DraftStatus.Failed, ct, onlyScheduled: true);
            return outcome;
        }, ct);
    }

    /// <summary>A chargeback was posted and not yet restored by a won dispute's credit.</summary>
    private async Task<bool> ChargebackOutstandingAsync(PaymentTransaction txn, CancellationToken ct)
    {
        var chargebacks = await db.LedgerEntries.CountAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Chargeback, ct);
        var restores = await db.LedgerEntries.CountAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Credit, ct);
        return chargebacks > restores;
    }

    /// <summary>Copies the charge's balance transaction and processor fee (FR-037). Tracked, not saved.</summary>
    public async Task AttachSettlementAsync(PaymentTransaction txn, CancellationToken ct)
    {
        if (txn.StripeChargeId is null || txn.StripeBalanceTransactionId is not null) return;
        var settlement = await gateway.GetChargeAsync(txn.StripeChargeId, ct);
        if (settlement is null) return;
        txn.StripeBalanceTransactionId = settlement.BalanceTransactionId;
        txn.ProcessorFeeAmount = settlement.ProcessorFeeAmount;
        txn.StripePayoutId = settlement.PayoutId;
    }

    private async Task ApplyNsfFeeAsync(PaymentTransaction txn, CancellationToken ct)
    {
        var cfg = await config.GetForPropertyAsync(txn.PropertyId, ct);
        if (!cfg.NsfFeeEnabled || cfg.NsfFeeAmount <= 0m) return;
        await ledger.AddCompensatingChargeAsync(txn.PropertyId, txn.Id, cfg.NsfFeeAmount,
            LedgerEntryType.ReturnedPaymentFee, "Returned payment fee (NSF)", ct: ct);
    }

    private Task<PaymentTransaction?> FindByIntentAsync(string intentId, CancellationToken ct) =>
        db.PaymentTransactions.FirstOrDefaultAsync(t => t.StripePaymentIntentId == intentId, ct);

    private Task<PaymentTransaction?> FindByChargeAsync(string chargeId, CancellationToken ct) =>
        db.PaymentTransactions.FirstOrDefaultAsync(t => t.StripeChargeId == chargeId, ct);

    private void LogUnknown(string eventType, string reference) =>
        logger.LogWarning("{EventType} referenced unknown transaction {Reference}; no mutation applied", eventType, reference);

    private static string? Scrub(string? message) =>
        string.IsNullOrWhiteSpace(message) ? null : message.Length > 200 ? message[..200] : message;
}
