using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Features.Payments.Ledger;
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
    PaymentMetrics metrics,
    ILogger<WebhookProcessor> logger)
{
    public async Task ProcessAsync(Event evt, CancellationToken ct = default)
    {
        switch (evt.Type)
        {
            case "payment_intent.succeeded":
                await HandleSucceededAsync((PaymentIntent)evt.Data.Object, ct);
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

    private async Task HandleSucceededAsync(PaymentIntent pi, CancellationToken ct)
    {
        var txn = await FindByIntentAsync(pi.Id, ct);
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

        if (!SettlementAmounts.Matches(txn.Total, amountReceivedMinor))
        {
            await HoldForReviewAsync(txn, amountReceivedMinor, ct);
            return SettlementOutcome.HeldForReview;
        }

        return await CreditSettlementAsync(txn, ct);
    }

    /// <summary>
    /// Applies an operator's review decision to a held settlement (FR-B5), so a held payment
    /// always reaches an end state. <see cref="SettlementReviewStatus.Dismissed"/> means the
    /// mismatch was benign: the payment settles normally at the server amounts, exactly once.
    /// <see cref="SettlementReviewStatus.Resolved"/> means the discrepancy was handled outside the
    /// ledger (e.g. refunded at the provider): the payment is closed as Failed with no credit.
    /// A transaction no longer Pending is left alone.
    /// </summary>
    public async Task<SettlementOutcome> ApplyReviewDecisionAsync(
        Guid transactionId, SettlementReviewStatus decision, CancellationToken ct = default)
    {
        var txn = await db.PaymentTransactions.FirstAsync(t => t.Id == transactionId, ct);
        if (txn.Status != TransactionStatus.Pending) return SettlementOutcome.AlreadySettled;

        if (decision == SettlementReviewStatus.Dismissed)
            return await CreditSettlementAsync(txn, ct);

        txn.Status = TransactionStatus.Failed;
        txn.FailureCode = "settlement_review_resolved";
        txn.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        metrics.RecordPaymentProcessed("failed");
        return SettlementOutcome.AlreadySettled;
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
            await strategy.ExecuteAsync(async () =>
            {
                DiscardPendingSettlementWrites(txn);
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                txn.Status = TransactionStatus.Succeeded;
                txn.UpdatedAt = DateTimeOffset.UtcNow;
                // Write the whole row on every attempt. A failed attempt's SaveChanges already
                // accepted Status = Succeeded as the tracked original, so a retry would otherwise
                // skip the status column and commit the credit beside a Pending row.
                db.Entry(txn).State = EntityState.Modified;
                await ledger.AddPaymentAsync(txn.PropertyId, txn.Id, txn.GrossAmount,
                    $"Online Payment – ACH – {txn.StripeChargeId}", ct: ct);
                await EnsureReceiptAsync(txn, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            });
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
        if (txn.Status == TransactionStatus.Pending)
        {
            txn.Status = TransactionStatus.Succeeded;
            await EnsureReceiptAsync(txn, ct);
        }
        txn.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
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
    /// Detaches every tracked ledger/receipt row for this transaction, whatever its state: a failed
    /// attempt's SaveChanges can leave them Unchanged although its transaction rolled back.
    /// </summary>
    private void DiscardPendingSettlementWrites(PaymentTransaction txn)
    {
        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            if ((entry.Entity is LedgerEntry le && le.TransactionId == txn.Id)
                || (entry.Entity is Receipt r && r.TransactionId == txn.Id))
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
        if (txn is null) { LogUnknown("payment_intent.payment_failed", pi.Id); return; }

        var error = pi.LastPaymentError;
        if (txn.Status == TransactionStatus.Succeeded && txn.PaymentMethod == PaymentMethod.Ach)
        {
            // A previously-settled ACH debit was returned (e.g. R01 insufficient funds) — FR-014c.
            txn.Status = TransactionStatus.Returned;
            txn.ReturnCode = error?.Code;
            await ledger.AddCompensatingChargeAsync(txn.PropertyId, txn.Id, txn.GrossAmount,
                LedgerEntryType.Reversal, $"ACH return – {txn.ReturnCode ?? "unknown"}", ct: ct);
            await ApplyNsfFeeAsync(txn, ct);
            // A settled debit was clawed back — alert the opted-in owner only for a recurring
            // payment (FR-014c); a one-time payer is not alerted, as for failures (FR-015).
            if (txn.IsRecurring)
                await alerts.EnqueueFailureAlertAsync(txn, txn.ReturnCode, ct);
            metrics.RecordPaymentProcessed("returned");
        }
        else if (txn.Status is TransactionStatus.Pending or TransactionStatus.Succeeded)
        {
            txn.Status = TransactionStatus.Failed;
            txn.FailureCode = error?.Code;
            txn.FailureMessage = Scrub(error?.Message);
            // Only recurring (off-session) failures alert; a one-time failure is shown inline (FR-015).
            if (txn.IsRecurring)
                await alerts.EnqueueFailureAlertAsync(txn, txn.FailureCode, ct);
            metrics.RecordPaymentProcessed("failed");
        }
        txn.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private async Task HandleRefundAsync(Charge charge, CancellationToken ct)
    {
        var txn = await FindByChargeAsync(charge.Id, ct);
        if (txn is null) { LogUnknown("charge.refunded", charge.Id); return; }

        var cumulative = charge.AmountRefunded / 100m;       // Stripe's cumulative source of truth (FR-014b).
        var delta = cumulative - txn.CumulativeRefundedAmount;
        if (delta <= 0m) return;                              // Idempotent: already applied.

        // Only the principal (GrossAmount) was credited to the owner's ledger; the card fee is HOA
        // fee-income (FR-004d). So a refund restores at most the principal: refunded fee money goes
        // back to the card but adds nothing to the owner's balance.
        var principalDelta = Math.Min(cumulative, txn.GrossAmount)
                             - Math.Min(txn.CumulativeRefundedAmount, txn.GrossAmount);

        txn.CumulativeRefundedAmount = cumulative;
        txn.Status = cumulative >= txn.Total ? TransactionStatus.Refunded : TransactionStatus.PartiallyRefunded;
        metrics.RecordPaymentProcessed(txn.Status == TransactionStatus.Refunded ? "refunded" : "partially_refunded");
        // A payment never credited to the owner (e.g. held for review) has nothing to take back.
        if (principalDelta > 0m && await HasSettlementCreditAsync(txn, ct))
            await ledger.AddCompensatingChargeAsync(txn.PropertyId, txn.Id, principalDelta,
                LedgerEntryType.Refund, $"Refund – {charge.Id}", ct: ct);
        txn.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private async Task HandleDisputeCreatedAsync(Dispute dispute, CancellationToken ct)
    {
        var txn = await FindByChargeAsync(dispute.ChargeId, ct);
        if (txn is null) { LogUnknown("charge.dispute.created", dispute.ChargeId); return; }
        if (txn.Status == TransactionStatus.Disputed) return;

        txn.Status = TransactionStatus.Disputed;
        if (await HasSettlementCreditAsync(txn, ct))   // nothing to claw back from a never-credited payment
            await ledger.AddCompensatingChargeAsync(txn.PropertyId, txn.Id, txn.GrossAmount,
                LedgerEntryType.Chargeback, $"Dispute opened – {dispute.Id}", ct: ct);
        metrics.RecordPaymentProcessed("disputed");
        txn.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private async Task HandleDisputeClosedAsync(Dispute dispute, CancellationToken ct)
    {
        var txn = await FindByChargeAsync(dispute.ChargeId, ct);
        if (txn is null) { LogUnknown("charge.dispute.closed", dispute.ChargeId); return; }

        if (dispute.Status == "won")
        {
            // Funds restored — undo the chargeback reversal and return to Succeeded.
            txn.Status = TransactionStatus.Succeeded;
            // A Credit, not a Payment: the one Payment entry per transaction is the settlement
            // credit, which the settlement-credit unique index guards (018 FR-B2).
            // Restore only what a chargeback took: a never-credited payment had no chargeback.
            if (await HasSettlementCreditAsync(txn, ct))
                await ledger.AddPaymentAsync(txn.PropertyId, txn.Id, txn.GrossAmount,
                    $"Dispute won – funds restored – {dispute.Id}", entryType: LedgerEntryType.Credit, ct: ct);
            metrics.RecordPaymentProcessed("dispute_won");
        }
        else if (dispute.Status == "lost")
        {
            txn.Status = TransactionStatus.DisputeLost;   // Reversal already stands from creation.
            await ApplyNsfFeeAsync(txn, ct);
            metrics.RecordPaymentProcessed("dispute_lost");
        }
        txn.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private async Task AttachSettlementAsync(PaymentTransaction txn, CancellationToken ct)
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

    private async Task EnsureReceiptAsync(PaymentTransaction txn, CancellationToken ct)
    {
        if (await db.Receipts.AnyAsync(r => r.TransactionId == txn.Id, ct)) return;
        db.Receipts.Add(ReceiptFactory.Create(txn));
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
