using System.Collections.Concurrent;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Payments;
using Stripe;

namespace HOAManagementCompany.Tests.Fixtures;

/// <summary>
/// In-memory <see cref="IStripeGateway"/> for integration tests — no network calls. Tests drive
/// PaymentIntent outcomes by configuring <see cref="SetOutcome"/> after creating an intent, and
/// build webhook events from raw JSON via <see cref="EventUtility.ParseEvent(string)"/> (offline,
/// signature not verified).
/// </summary>
public sealed class FakeStripeGateway : IStripeGateway
{
    private readonly ConcurrentDictionary<string, StripePaymentIntentResult> _outcomes = new();
    private readonly ConcurrentDictionary<string, StripeVaultedMethod> _vaultedMethods = new();
    private readonly ConcurrentDictionary<string, StripePaymentIntentResult> _offSessionOutcomes = new();

    /// <summary>PaymentIntents created via this gateway, in creation order (for assertions).</summary>
    public List<CreatePaymentIntentRequest> CreatedIntents { get; } = new();

    /// <summary>Off-session charges created via this gateway, in order (for recurring-draft assertions).</summary>
    public List<CreateOffSessionChargeRequest> OffSessionCharges { get; } = new();

    /// <summary>SetupIntents created via this gateway (for assertions).</summary>
    public List<string> CreatedSetupIntents { get; } = new();

    /// <summary>Overrides the result returned by <see cref="GetPaymentIntentAsync"/> for an intent.</summary>
    public void SetOutcome(string paymentIntentId, StripePaymentIntentResult result) =>
        _outcomes[paymentIntentId] = result;

    /// <summary>Registers the vaulted method a given SetupIntent resolves to (else a default card is used).</summary>
    public void SetVaultedMethod(string setupIntentId, StripeVaultedMethod method) =>
        _vaultedMethods[setupIntentId] = method;

    /// <summary>Forces the outcome of an off-session charge against a vaulted payment method.</summary>
    public void SetOffSessionOutcome(string paymentMethodId, StripePaymentIntentResult result) =>
        _offSessionOutcomes[paymentMethodId] = result;

    /// <summary>PaymentIntent or payment-method ids Stripe can't answer for: calls about them throw.</summary>
    public HashSet<string> Unreachable { get; } = [];

    private void ThrowIfUnreachable(string id)
    {
        if (Unreachable.Contains(id)) throw new StripeException("Stripe is unreachable");
    }

    public Task<StripePaymentIntentResult> CreatePaymentIntentAsync(CreatePaymentIntentRequest request, CancellationToken ct = default)
    {
        CreatedIntents.Add(request);
        var id = $"pi_test_{Guid.NewGuid():N}";
        var result = new StripePaymentIntentResult(
            id, $"{id}_secret_test", "requires_payment_method",
            AmountReceived: 0, request.Currency, PaymentMethodType: null, LatestChargeId: null,
            CardFunding: null, CardBrand: null, Last4: null, Metadata: request.Metadata);
        // Default to a successful credit-card outcome so happy-path confirm works without setup.
        _outcomes[id] = result with
        {
            Status = "succeeded",
            AmountReceived = request.AmountCents,
            PaymentMethodType = "card",
            LatestChargeId = $"ch_test_{Guid.NewGuid():N}",
            CardFunding = CardFunding.Credit,
            CardBrand = "visa",
            Last4 = "4242",
        };
        return Task.FromResult(result);
    }

    public Task<StripePaymentIntentResult> GetPaymentIntentAsync(string paymentIntentId, CancellationToken ct = default)
    {
        ThrowIfUnreachable(paymentIntentId);
        return Task.FromResult(_outcomes.TryGetValue(paymentIntentId, out var r)
            ? r
            : new StripePaymentIntentResult(paymentIntentId, $"{paymentIntentId}_secret_test", "succeeded",
                0, "usd", "card", $"ch_test_{Guid.NewGuid():N}", CardFunding.Credit, "visa", "4242"));
    }

    public Task<StripeChargeResult?> GetChargeAsync(string chargeId, CancellationToken ct = default) =>
        Task.FromResult<StripeChargeResult?>(
            new StripeChargeResult(chargeId, $"txn_test_{Guid.NewGuid():N}", 0m, null, 0m));

    /// <summary>Paid payouts and the balance transactions each one settled.</summary>
    public Dictionary<string, string[]> Payouts { get; } = [];

    public Task<IReadOnlyList<string>> ListPaidPayoutsAsync(DateTimeOffset since, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>([.. Payouts.Keys]);

    public Task<IReadOnlyList<string>> ListPayoutBalanceTransactionsAsync(string payoutId, CancellationToken ct = default)
    {
        ThrowIfUnreachable(payoutId);
        return Task.FromResult<IReadOnlyList<string>>(Payouts[payoutId]);
    }

    /// <summary>
    /// Offline event construction. A <c>signatureHeader</c> of <c>"invalid"</c> simulates a failed
    /// signature check (the real adapter throws <see cref="StripeException"/>); otherwise the raw
    /// JSON is parsed without signature verification.
    /// </summary>
    public Event ConstructEvent(string json, string signatureHeader)
    {
        if (signatureHeader == "invalid") throw new StripeException("Invalid signature");
        return EventUtility.ParseEvent(json);
    }

    public Task<string> EnsureCustomerAsync(string? existingCustomerId, string email, string? name, CancellationToken ct = default) =>
        Task.FromResult(string.IsNullOrWhiteSpace(existingCustomerId) ? $"cus_test_{Guid.NewGuid():N}" : existingCustomerId);

    public Task<StripeSetupIntentResult> CreateSetupIntentAsync(string customerId, CancellationToken ct = default)
    {
        var id = $"seti_test_{Guid.NewGuid():N}";
        CreatedSetupIntents.Add(id);
        return Task.FromResult(new StripeSetupIntentResult(id, $"{id}_secret_test", customerId, "requires_payment_method"));
    }

    public Task<StripeVaultedMethod> GetSetupIntentResultAsync(string setupIntentId, CancellationToken ct = default) =>
        Task.FromResult(_vaultedMethods.TryGetValue(setupIntentId, out var m)
            ? m
            // Default: a vaulted credit card with a mandate, so the happy-path setup works without configuration.
            : new StripeVaultedMethod($"pm_test_{Guid.NewGuid():N}", $"mandate_test_{Guid.NewGuid():N}",
                "card", CardFunding.Credit, "visa", "4242"));

    /// <summary>Payment methods whose next charge goes through at Stripe but whose answer never arrives.</summary>
    public HashSet<string> LoseAnswer { get; } = [];

    /// <summary>Payment methods or customers Stripe refuses outright, without creating a PaymentIntent.</summary>
    public HashSet<string> Refused { get; } = [];

    /// <summary>Idempotency keys that already have an answer, which Stripe would replay.</summary>
    public HashSet<string> SpentKeys { get; } = [];

    /// <summary>The earliest date each lookup for an earlier auto-pay charge searched from.</summary>
    public List<DateOnly> LookedFrom { get; } = [];

    private readonly Dictionary<(string Recurring, string Period), StripePaymentIntentResult> _recurringCharges = [];

    public Task<StripePaymentIntentResult?> FindRecurringChargeAsync(
        string customerId, Guid recurringId, string period, DateOnly notBefore, CancellationToken ct = default)
    {
        LookedFrom.Add(notBefore);
        if (Refused.Contains(customerId)) throw new ChargeRefusedException("resource_missing", "No such customer.");
        return Task.FromResult(_recurringCharges.GetValueOrDefault((recurringId.ToString(), period)));
    }

    public Task<StripePaymentIntentResult> ChargeOffSessionAsync(CreateOffSessionChargeRequest request, CancellationToken ct = default)
    {
        if (SpentKeys.Contains(request.IdempotencyKey!)) throw new IdempotencyKeySpentException(new StripeException("replayed"));
        if (Unreachable.Contains(request.PaymentMethodId)) SpentKeys.Add(request.IdempotencyKey!);   // Stripe stores a 500 too.
        if (Refused.Contains(request.PaymentMethodId))
            throw new ChargeRefusedException("resource_missing", "No such PaymentMethod.");
        ThrowIfUnreachable(request.PaymentMethodId);
        OffSessionCharges.Add(request);
        if (_offSessionOutcomes.TryGetValue(request.PaymentMethodId, out var forced))
            return Answer(forced with { Metadata = request.Metadata });

        // Default: a successful off-session card charge for the requested amount.
        var id = $"pi_test_{Guid.NewGuid():N}";
        return Answer(new StripePaymentIntentResult(
            id, $"{id}_secret_test", "succeeded", request.AmountCents, request.Currency,
            "card", $"ch_test_{Guid.NewGuid():N}", CardFunding.Credit, "visa", "4242",
            Metadata: request.Metadata));

        Task<StripePaymentIntentResult> Answer(StripePaymentIntentResult result)
        {
            _outcomes[result.Id] = result;
            _recurringCharges[(request.Metadata!["recurringId"], request.Metadata["period"])] = result;
            if (LoseAnswer.Remove(request.PaymentMethodId)) throw new StripeException("The connection was closed");
            return Task.FromResult(result);
        }
    }
}
