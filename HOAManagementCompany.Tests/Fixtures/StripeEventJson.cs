using System.Text.Json;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Payments;

namespace HOAManagementCompany.Tests.Fixtures;

/// <summary>A declined card payment as Stripe reports it, with the payer's personal data in all the usual places.</summary>
public static class StripeEventJson
{
    public static readonly string[] PersonalData =
        ["Dana Payer", "dana.payer@example.com", "+14085550199", "12 Private Lane", "95199", "203.0.113.77", "cus_dana", "fp_dana", "Old Name"];

    public static StripeDecline ExpectedDecline(string chargeId) => new(
        chargeId, "pm_scrub", "card", CardFunding.Credit, "visa", "0002", "card_declined", "Your card was declined.");

    public static string Decline(string eventId, string intentId, string chargeId, object? metadata = null)
    {
        var address = new { line1 = "12 Private Lane", city = "San Jose", postal_code = "95199" };
        var billing = new { name = "Dana Payer", email = "dana.payer@example.com", phone = "+14085550199", address };
        var method = new
        {
            id = "pm_scrub", @object = "payment_method", type = "card", customer = "cus_dana", billing_details = billing,
            card = new { brand = "visa", funding = "credit", last4 = "0002", fingerprint = "fp_dana" },
        };
        return JsonSerializer.Serialize(new
        {
            id = eventId, @object = "event", type = "payment_intent.payment_failed",
            api_version = global::Stripe.StripeConfiguration.ApiVersion, created = 1784817665, livemode = false,
            request = new { id = "req_1", idempotency_key = "dana.payer@example.com" },
            data = new
            {
                @object = new
                {
                    id = intentId, @object = "payment_intent", amount = 25750, amount_received = 0, currency = "usd",
                    status = "requires_payment_method", customer = "cus_dana", receipt_email = "dana.payer@example.com",
                    description = "Dues of Dana Payer", shipping = new { name = "Dana Payer", phone = "+14085550199", address },
                    metadata = metadata ?? new { propertyId = Guid.Empty, grossAmount = "250.00", feeAmount = "7.50", method = "Card" },
                    charges = new { data = new[] { new { id = chargeId, billing_details = billing, client_ip = "203.0.113.77" } } },
                    last_payment_error = new
                    {
                        charge = chargeId, code = "card_declined", decline_code = "generic_decline",
                        message = "Your card was declined.", type = "card_error", payment_method = method,
                    },
                },
                previous_attributes = new { shipping = new { name = "Old Name" } },
            },
        });
    }
}
