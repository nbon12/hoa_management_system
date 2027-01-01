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
    /// <summary>The error alone settles it: a decline, an impossible amount, or an unknown customer.</summary>
    public static bool IsFinal(StripeException ex) =>
        ex.HttpStatusCode == HttpStatusCode.PaymentRequired
        || ex.StripeError?.Code is "amount_too_small" or "amount_too_large"
        || (ex.StripeError is { Code: "resource_missing", Param: "customer" } && !IsWrongMode(ex));

    /// <summary>It may be about the saved method, which the caller then looks up.</summary>
    public static bool MayBeTheMethod(StripeException ex) =>
        ex.HttpStatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound
        && ex.StripeError?.Type != "idempotency_error"   // An earlier attempt may have charged.
        && !IsWrongMode(ex);

    // "No such customer: 'cus_…'; a similar object exists in live mode, but a test mode key was used …"
    private static bool IsWrongMode(StripeException ex) =>
        ex.Message.Contains("similar object exists in", StringComparison.OrdinalIgnoreCase);
}
