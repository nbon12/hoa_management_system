using HOAManagementCompany.Domain.Enums;
using Stripe;

namespace HOAManagementCompany.Infrastructure.Payments;

/// <summary>Inputs for creating a one-time PaymentIntent.</summary>
public sealed record CreatePaymentIntentRequest(
    long AmountCents,
    string Currency,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? IdempotencyKey = null);

/// <summary>Inputs for charging a vaulted payment method off-session (recurring draft, FR-010).</summary>
public sealed record CreateOffSessionChargeRequest(
    string CustomerId,
    string PaymentMethodId,
    long AmountCents,
    string Currency,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? IdempotencyKey = null);

/// <summary>
/// Stripe answered that it won't make this charge at all, without creating a PaymentIntent: the saved
/// method was detached, the customer deleted, or the amount is too small. Trying again can't help.
/// </summary>
public sealed class ChargeRefusedException(string? code, string message, Exception? inner = null) : Exception(message, inner)
{
    public string? Code { get; } = code;
}

/// <summary>
/// Stripe answered for an earlier request under this idempotency key (an error it stored, or other
/// details), so this one was never tried. Once no charge turns up, the next key can be.
/// </summary>
public sealed class IdempotencyKeySpentException(Exception inner) : Exception("The idempotency key already has an answer.", inner);

/// <summary>Gateway-neutral view of a PaymentIntent, including masked method details when settled.</summary>
public sealed record StripePaymentIntentResult(
    string Id,
    string ClientSecret,
    string Status,
    long AmountReceived,
    string Currency,
    string? PaymentMethodType,
    string? LatestChargeId,
    CardFunding? CardFunding,
    string? CardBrand,
    string? Last4,
    string? FailureCode = null,
    string? FailureMessage = null,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? BankName = null,
    StripeDecline? Decline = null);

/// <summary>
/// The latest failed attempt on a PaymentIntent, from the error itself. The intent's latest charge can't
/// tell attempts apart: a failed 3D Secure check creates no charge and leaves an earlier one in place.
/// </summary>
public sealed record StripeDecline(
    string? ChargeId, string? MethodId, string? MethodType, CardFunding? Funding, string? BrandOrBank,
    string? Last4, string? Code, string? Message)
{
    public static StripeDecline? From(Stripe.StripeError? error) => error is null ? null : new(
        error.Charge, error.PaymentMethod?.Id, error.PaymentMethod?.Type,
        StripeGateway.MapFunding(error.PaymentMethod?.Card?.Funding),
        error.PaymentMethod?.Card?.Brand ?? error.PaymentMethod?.UsBankAccount?.BankName,
        error.PaymentMethod?.Card?.Last4 ?? error.PaymentMethod?.UsBankAccount?.Last4,
        error.Code, error.Message);
}

/// <summary>Settlement detail for reconciliation (FR-037).</summary>
public sealed record StripeChargeResult(
    string ChargeId,
    string? BalanceTransactionId,
    decimal? ProcessorFeeAmount,
    string? PayoutId,
    decimal AmountRefunded);

/// <summary>Gateway-neutral view of a SetupIntent used to vault a method on file (FR-009).</summary>
public sealed record StripeSetupIntentResult(
    string Id,
    string ClientSecret,
    string? CustomerId,
    string Status);

/// <summary>
/// The vaulted payment method resolved from a completed SetupIntent — only references and masked
/// display detail are returned; no raw PAN/bank number ever reaches the backend (SC-001).
/// </summary>
public sealed record StripeVaultedMethod(
    string PaymentMethodId,
    string? MandateId,
    string? PaymentMethodType,
    CardFunding? CardFunding,
    string? Brand,
    string? Last4);

/// <summary>
/// Abstraction over the Stripe SDK so payment flows are testable behind an in-memory fake
/// (no network in tests). Covers one-time PaymentIntents, charge/settlement lookups,
/// signature-verified webhook event construction, and the recurring vaulting/off-session surface.
/// </summary>
public interface IStripeGateway
{
    /// <summary>Creates a PaymentIntent (dynamic payment methods — no explicit method types).</summary>
    Task<StripePaymentIntentResult> CreatePaymentIntentAsync(CreatePaymentIntentRequest request, CancellationToken ct = default);

    /// <summary>Fetches a PaymentIntent with payment-method details expanded.</summary>
    Task<StripePaymentIntentResult> GetPaymentIntentAsync(string paymentIntentId, CancellationToken ct = default);

    /// <summary>Fetches settlement detail for a charge (balance transaction, processor fee, payout).</summary>
    Task<StripeChargeResult?> GetChargeAsync(string chargeId, CancellationToken ct = default);

    /// <summary>Ids of the paid automatic payouts created since <paramref name="since"/>, newest first (FR-037).</summary>
    Task<IReadOnlyList<string>> ListPaidPayoutsAsync(DateTimeOffset since, CancellationToken ct = default);

    /// <summary>Ids of the balance transactions an automatic payout settled (FR-037).</summary>
    Task<IReadOnlyList<string>> ListPayoutBalanceTransactionsAsync(string payoutId, CancellationToken ct = default);

    /// <summary>Verifies the webhook signature and returns the parsed event, or throws on failure.</summary>
    Event ConstructEvent(string json, string signatureHeader);

    /// <summary>
    /// Returns the Stripe customer id for a resident, creating one if <paramref name="existingCustomerId"/>
    /// is null/blank and reusing it otherwise (FR-009). The customer anchors vaulted methods off-session.
    /// </summary>
    Task<string> EnsureCustomerAsync(string? existingCustomerId, string email, string? name, CancellationToken ct = default);

    /// <summary>Creates a SetupIntent for the customer so the browser can vault a method on file (FR-009).</summary>
    Task<StripeSetupIntentResult> CreateSetupIntentAsync(string customerId, CancellationToken ct = default);

    /// <summary>Resolves the vaulted payment method (and mandate) from a completed SetupIntent.</summary>
    Task<StripeVaultedMethod> GetSetupIntentResultAsync(string setupIntentId, CancellationToken ct = default);

    /// <summary>
    /// The charge already made for this schedule and period, or null. An attempt can reach Stripe and lose
    /// its answer; Stripe forgets idempotency keys after a day, so the draft job asks before it charges.
    /// Throws <see cref="ChargeRefusedException"/> when Stripe doesn't know the customer.
    /// </summary>
    Task<StripePaymentIntentResult?> FindRecurringChargeAsync(
        string customerId, Guid recurringId, string period, DateOnly notBefore, CancellationToken ct = default);

    /// <summary>
    /// Charges a vaulted method off-session for a recurring draft (FR-010). Throws
    /// <see cref="ChargeRefusedException"/> when Stripe refuses outright and
    /// <see cref="IdempotencyKeySpentException"/> when the key already has an answer; any other exception means the
    /// outcome is unknown.
    /// </summary>
    Task<StripePaymentIntentResult> ChargeOffSessionAsync(CreateOffSessionChargeRequest request, CancellationToken ct = default);
}
