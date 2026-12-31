using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HOAManagementCompany.Features.Payments.Services;

/// <summary>One declined attempt at a one-time payment, as Stripe reported it.</summary>
public sealed record DeclinedAttempt(
    string PaymentIntentId, string? ChargeId, string Currency, string? Code, string? Message,
    CardFunding? Funding, string? BrandOrBank, string? Last4);

/// <summary>
/// Records a declined one-time payment (FR-007, SC-003). The resident can retry on the same PaymentIntent,
/// and that intent has at most one transaction, so a declined attempt is a row of its own: it leaves
/// <see cref="PaymentTransaction.StripePaymentIntentId"/> empty for the payment that may still succeed and
/// keeps the intent in <see cref="PaymentTransaction.Metadata"/>. Keyed by the failed charge, so the
/// webhook, its redelivery and a confirm of the same decline all give one row.
/// </summary>
public sealed class DeclinedPaymentRecorder(ApplicationDbContext db, ILogger<DeclinedPaymentRecorder> logger)
{
    public async Task<PaymentTransaction?> RecordAsync(IntentDetails intent, DeclinedAttempt attempt, CancellationToken ct = default)
    {
        var key = $"declined:{attempt.ChargeId ?? attempt.PaymentIntentId}";
        var existing = await FindAsync(intent.PropertyId, key, ct);
        if (existing is not null) return existing;

        var ownerId = await db.Owners.Where(o => o.PropertyId == intent.PropertyId).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(ct);
        if (ownerId is null)
        {
            logger.LogWarning("Declined payment {PaymentIntentId} is for a property with no owner; not recorded", attempt.PaymentIntentId);
            return null;
        }

        var txn = new PaymentTransaction
        {
            Id = Guid.NewGuid(),
            PropertyId = intent.PropertyId,
            OwnerId = ownerId.Value,
            StripeChargeId = attempt.ChargeId,
            GrossAmount = intent.Gross,
            FeeAmount = intent.Fee,
            Total = intent.Gross + intent.Fee,
            Currency = attempt.Currency,
            Status = TransactionStatus.Failed,
            PaymentMethod = intent.Method,
            CardFunding = attempt.Funding,
            MaskedMethod = ReceiptFactory.MaskMethod(intent.Method, attempt.BrandOrBank, attempt.Last4),
            FailureCode = attempt.Code,
            FailureMessage = attempt.Message,
            IdempotencyKey = key,
            Metadata = JsonSerializer.Serialize(new { paymentIntentId = attempt.PaymentIntentId }),
        };
        db.PaymentTransactions.Add(txn);
        try
        {
            await db.SaveChangesAsync(ct);
            return txn;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: PaymentIndexNames.PropertyIdempotencyKey })
        {
            db.Entry(txn).State = EntityState.Detached;   // The webhook and a confirm raced; one row is right.
            return await FindAsync(intent.PropertyId, key, ct);
        }
    }

    private Task<PaymentTransaction?> FindAsync(Guid propertyId, string key, CancellationToken ct) =>
        db.PaymentTransactions.FirstOrDefaultAsync(t => t.PropertyId == propertyId && t.IdempotencyKey == key, ct);
}
