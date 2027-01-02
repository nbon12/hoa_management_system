using FastEndpoints;
using FluentValidation;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Features.Payments.Webhooks;
using HOAManagementCompany.Infrastructure.Observability;
using HOAManagementCompany.Infrastructure.Payments;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.Extensions.Logging;
using PaymentMethod = HOAManagementCompany.Domain.Enums.PaymentMethod;
using HOAManagementCompany.Features.Residents;

namespace HOAManagementCompany.Features.Payments.OneTime;

/// <summary>
/// POST /payments/one-time/confirm — records the immutable <see cref="PaymentTransaction"/> for a
/// confirmed PaymentIntent and, for a settled card charge, writes the ledger payment + receipt in
/// one transaction. Gross/fee come from the PaymentIntent metadata (server-authoritative, FR-007b),
/// never from the client. Replaying the same PaymentIntent collapses to the original record (FR-017).
/// ACH stays Pending — its ledger entry is deferred to the settlement webhook (FR-007 ACH).
/// </summary>
public class ConfirmPaymentEndpoint(ResidentAccess access, 
    IStripeGateway gateway, ApplicationDbContext db, LedgerService ledger, IdempotencyService idempotency,
    AlertService alerts, OutboxDispatcher dispatcher, DeclinedPaymentRecorder declines,
    WebhookProcessor processor)
    : Endpoint<ConfirmPaymentRequest, ConfirmPaymentResponse>
{
    public override void Configure()
    {
        Post("/payments/one-time/confirm");
        Description(x => x.WithName("ConfirmOneTimePayment").WithTags("Payments").RequireRateLimiting("payments"));
    }

    public override async Task HandleAsync(ConfirmPaymentRequest req, CancellationToken ct)
    {
        // 030 FR-024g: re-check the resident link and the community status on every request.
        var home = await access.RequireAsync(User, ResidentOperation.Write, ct);
        var propertyId = home.PropertyId;
        var idempotencyKey = HttpContext.Request.Headers[IdempotencyService.HeaderName].FirstOrDefault();

        // Replay collapse (FR-007a/FR-035): a re-submitted confirm — keyed by the client idempotency
        // header or by the PaymentIntent itself — returns the original transaction unchanged.
        var byKey = await idempotency.FindExistingAsync(propertyId, idempotencyKey, ct);
        var existing = byKey is not null
            ? await db.PaymentTransactions.Include(t => t.Receipt).FirstAsync(t => t.Id == byKey.Id, ct)
            : await db.PaymentTransactions.Include(t => t.Receipt)
                .FirstOrDefaultAsync(t => t.StripePaymentIntentId == req.PaymentIntentId && t.PropertyId == propertyId, ct);
        if (existing is not null) { await SendOkAsync(Map(existing), ct); return; }

        var pi = await gateway.GetPaymentIntentAsync(req.PaymentIntentId, ct);

        // Server-authoritative amounts: trust the metadata we stamped at intent creation, not the client.
        var intent = IntentDetails.From(pi.Metadata);
        if (intent is null || intent.PropertyId != propertyId)
        {
            await SendForbiddenAsync(ct);
            return;
        }
        var (_, gross, fee, _) = intent;
        var method = intent.ChargedMethod(pi.PaymentMethodType);

        // A decline is a row of its own, so that a retry on this intent can still be recorded (FR-007).
        if (MapStatus(pi.Status) == TransactionStatus.Failed)
        {
            var declined = await declines.RecordAsync(intent, pi.Id, pi.Currency, pi.Decline ?? new StripeDecline(
                pi.LatestChargeId, null, pi.PaymentMethodType, pi.CardFunding, pi.CardBrand ?? pi.BankName, pi.Last4,
                pi.FailureCode, pi.FailureMessage), ct);
            if (declined is null) { await SendNotFoundAsync(ct); return; }
            FailureSpans.PaymentFailed("failed", declined.FailureCode);
            await SendOkAsync(Map(declined), ct);
            return;
        }

        var ownerId = await db.Owners.Where(o => o.PropertyId == propertyId).Select(o => o.Id).FirstOrDefaultAsync(ct);

        var txn = new PaymentTransaction
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            OwnerId = ownerId,
            PaidByUserId = home.UserId,
            StripePaymentIntentId = pi.Id,
            StripeChargeId = pi.LatestChargeId,
            GrossAmount = gross,
            FeeAmount = fee,
            Total = gross + fee,
            Currency = pi.Currency,
            // A bank payment is only ever settled by SettleSucceededAsync, which checks the amount (018 FR-B5).
            Status = method == PaymentMethod.Ach ? TransactionStatus.Pending : MapStatus(pi.Status),
            PaymentMethod = method,
            CardFunding = pi.CardFunding,
            MaskedMethod = ReceiptFactory.MaskMethod(method, pi.CardBrand ?? pi.BankName, pi.Last4),
            IdempotencyKey = HttpContext.Request.Headers[IdempotencyService.HeaderName].FirstOrDefault(),
        };

        Receipt? receipt = null;
        // Wrap the write in the retrying execution strategy: EnableRetryOnFailure forbids a bare
        // user-initiated transaction, and a transient Neon disconnect must retry the whole unit.
        var strategy = db.Database.CreateExecutionStrategy();
        try
        {
            await strategy.ExecuteAsync(async () =>
            {
                // Start each attempt clean, so a retry can't write the first attempt's rows twice.
                db.ChangeTracker.Clear();
                receipt = null;
                txn.Receipt = null;
                txn.LedgerEntries.Clear();
                txn.Owner = null!;   // Issuing the receipt loads it, and Add(txn) would insert it again.
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                db.PaymentTransactions.Add(txn);
                await db.SaveChangesAsync(ct);

                // A card charge is settled at confirm → write the ledger payment + receipt now. ACH is still
                // processing (Pending): its ledger entry waits for the settlement webhook to avoid double-posting.
                if (txn.Status == TransactionStatus.Succeeded)
                {
                    await ledger.AddPaymentAsync(propertyId, txn.Id, gross,
                        $"Online Payment – Card – {txn.StripeChargeId}", ct: ct);
                    receipt = await alerts.IssueReceiptAsync(txn, ct: ct);
                    await db.SaveChangesAsync(ct);
                }

                await tx.CommitAsync(ct);
            });
        }
        catch (DbUpdateException ex) when (IsReplayCollision(ex))
        {
            // A concurrent confirm with the same key (or the same intent) for this property committed
            // first: collapse to its result instead of surfacing a 500 (018 FR-B4).
            foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList())
                entry.State = EntityState.Detached;
            db.Entry(txn).State = EntityState.Detached;
            var original = await db.PaymentTransactions.AsNoTracking().Include(t => t.Receipt)
                .FirstAsync(t => t.PropertyId == propertyId
                    && (t.StripePaymentIntentId == txn.StripePaymentIntentId
                        || (txn.IdempotencyKey != null && t.IdempotencyKey == txn.IdempotencyKey)), ct);
            await SendOkAsync(Map(original), ct);
            return;
        }
        txn.Receipt = receipt;
        if (method == PaymentMethod.Ach && MapStatus(pi.Status) == TransactionStatus.Succeeded)
        {
            // Already settled, and its webhook may have gone by before this row existed. If this fails, the
            // payment is recorded as Pending and the hourly sweep settles it.
            try
            {
                await processor.SettleSucceededAsync(txn, pi.LatestChargeId, pi.AmountReceived, ct);
                receipt = txn.Receipt;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Settling transaction {TransactionId} at confirm failed; the sweep will retry", txn.Id);
            }
        }
        // Audit trail (FR-029): record the financial-record write with non-PII identifiers only —
        // no card/bank data, names, or amounts-as-PII. Serilog ships this to the structured sink.
        Logger.LogInformation(
            "audit payments.one-time.confirm recorded transaction {TransactionId} status {Status} method {Method} property {PropertyId}",
            txn.Id, txn.Status, method, propertyId);
        if (receipt is not null)
        {
            // The payment stands whatever happens to its email; the next dispatch retries.
            try
            {
                await dispatcher.DispatchForTransactionAsync(txn.Id);
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Receipt dispatch failed for transaction {TransactionId}; the next dispatch will retry", txn.Id);
            }
        }
        await SendOkAsync(Map(txn), ct);
    }

    private static bool IsReplayCollision(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
        && pg.ConstraintName is PaymentIndexNames.PropertyIdempotencyKey or StripePaymentIntentIndex;

    // The intent-level unique index (one transaction per PaymentIntent, FR-007a).
    private const string StripePaymentIntentIndex = "IX_PaymentTransactions_StripePaymentIntentId";

    private static ConfirmPaymentResponse Map(PaymentTransaction txn) => new(
        txn.Id,
        txn.Status.ToString(),
        txn.GrossAmount,
        txn.FeeAmount,
        txn.Total,
        txn.Receipt?.MaskedMethod ?? ReceiptFactory.LabelFor(txn),
        txn.Receipt?.ConfirmationNumber,
        txn.Receipt?.Id);

    private static TransactionStatus MapStatus(string stripeStatus) => stripeStatus switch
    {
        "succeeded" => TransactionStatus.Succeeded,
        "processing" => TransactionStatus.Pending,
        _ => TransactionStatus.Failed,
    };
}

public class ConfirmPaymentValidator : Validator<ConfirmPaymentRequest>
{
    public ConfirmPaymentValidator() => RuleFor(x => x.PaymentIntentId).NotEmpty();
}
