using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Payments;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HOAManagementCompany.Features.Payments.Services;

/// <summary>
/// Records a declined one-time payment (FR-007, SC-003). The resident can retry on the same PaymentIntent,
/// and that intent has at most one transaction, so a declined attempt is a row of its own: it leaves
/// <see cref="PaymentTransaction.StripePaymentIntentId"/> empty for the payment that may still succeed and
/// keeps the intent in <see cref="PaymentTransaction.Metadata"/>. Keyed by the failed charge,
/// or by the payment method when the attempt made no charge (a failed 3D Secure check; Stripe's form makes a
/// new method for each try), so the webhook, its redelivery and a confirm of the same decline give one row.
/// </summary>
public sealed class DeclinedPaymentRecorder(ApplicationDbContext db, ILogger<DeclinedPaymentRecorder> logger)
{
    public async Task<PaymentTransaction?> RecordAsync(
        IntentDetails intent, string paymentIntentId, string currency, StripeDecline decline, CancellationToken ct = default)
    {
        var key = $"declined:{decline.ChargeId ?? $"{paymentIntentId}:{decline.MethodId}"}";
        var existing = await FindAsync(intent.PropertyId, key, ct);
        if (existing is not null) return existing;

        var ownerId = await db.Owners.Where(o => o.PropertyId == intent.PropertyId).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(ct);
        if (ownerId is null)
        {
            logger.LogWarning("Declined payment {PaymentIntentId} is for a property with no owner; not recorded", paymentIntentId);
            return null;
        }

        var method = intent.ChargedMethod(decline.MethodType);
        var txn = new PaymentTransaction
        {
            Id = Guid.NewGuid(),
            PropertyId = intent.PropertyId,
            OwnerId = ownerId.Value,
            StripeChargeId = decline.ChargeId,
            GrossAmount = intent.Gross,
            FeeAmount = intent.Fee,
            Total = intent.Gross + intent.Fee,
            Currency = currency,
            Status = TransactionStatus.Failed,
            PaymentMethod = method,
            CardFunding = decline.Funding,
            MaskedMethod = ReceiptFactory.MaskMethod(method, decline.BrandOrBank, decline.Last4),
            FailureCode = decline.Code,
            FailureMessage = decline.Message is { Length: > 200 } m ? m[..200] : decline.Message,
            IdempotencyKey = key,
            Metadata = JsonSerializer.Serialize(new { paymentIntentId }),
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
