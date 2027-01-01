using System.Net;
using Stripe;

namespace HOAManagementCompany.Infrastructure.Payments;

/// <summary>
/// Tells a charge Stripe will never make for this resident from one that failed for any other reason. A
/// setup mistake of ours (a wrong key, a bad parameter) must not count: it would record every draft of the
/// day as failed, and a later run would skip them all.
/// </summary>
public static class StripeRefusals
{
    // https://docs.stripe.com/error-codes. Left out on purpose: codes about our own account, such as
    // payment_method_unactivated and payment_method_unsupported_type.
    private static readonly HashSet<string> ResidentCodes =
    [
        "amount_too_small", "amount_too_large",
        "bank_account_unusable", "bank_account_unverified",
        "payment_intent_mandate_invalid", "payment_method_bank_account_blocked", "payment_method_customer_decline",
        "payment_method_provider_decline", "payment_method_unexpected_state",
    ];

    /// <summary>
    /// The answer belongs to an earlier request with the same idempotency key: Stripe replays it, a 500
    /// included, or rejects the key because the details changed. This request itself was never tried.
    /// </summary>
    public static bool IsEarlierAnswer(StripeException ex) =>
        ex.StripeError?.Type == "idempotency_error" && ex.HttpStatusCode != HttpStatusCode.Conflict   // 409: still running
        || ex.StripeResponse?.Headers?.TryGetValues("Idempotent-Replayed", out var values) == true && values.Contains("true");

    /// <summary>The error alone settles it: a decline, an unusable account or mandate, an impossible
    /// amount, or an unknown customer.</summary>
    public static bool IsFinal(StripeException ex) =>
        ex.HttpStatusCode == HttpStatusCode.PaymentRequired
        || (ex.StripeError?.Code is { } code && ResidentCodes.Contains(code))
        || (ex.StripeError is { Code: "resource_missing", Param: "customer" } && !IsWrongMode(ex));

    /// <summary>
    /// False for an intent Stripe created but broke off before charging, which a 500 can leave behind. It
    /// says nothing about the resident's payment and must not stand in for the month's charge.
    /// </summary>
    public static bool WasAttempted(PaymentIntent intent) =>
        intent.LatestChargeId is not null || intent.LastPaymentError is not null
        || intent.Status is "succeeded" or "processing";

    /// <summary>It may be about the saved method, which the caller then looks up.</summary>
    public static bool MayBeTheMethod(StripeException ex) =>
        ex.HttpStatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound
        && ex.StripeError?.Type != "idempotency_error"   // An earlier attempt may have charged.
        && !IsWrongMode(ex);

    // "No such customer: 'cus_…'; a similar object exists in live mode, but a test mode key was used …"
    private static bool IsWrongMode(StripeException ex) =>
        ex.Message.Contains("similar object exists in", StringComparison.OrdinalIgnoreCase);
}
