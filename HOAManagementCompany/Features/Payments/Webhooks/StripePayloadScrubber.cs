using System.Text.Json;
using System.Text.Json.Nodes;

namespace HOAManagementCompany.Features.Payments.Webhooks;

/// <summary>
/// Cuts a verified Stripe event down to the fields <see cref="WebhookProcessor"/> reads before it is stored
/// (006 FR-032a). A list of what stays, not of what goes: a field Stripe adds later, or an event type nobody
/// expected, can't bring a name or an address into the database.
/// </summary>
public static class StripePayloadScrubber
{
    // Matched at every depth. A handler that starts to read another field, or a charge that is stamped with
    // another metadata key, needs it here too, or the sweep's retry won't see it.
    private static readonly HashSet<string> Kept = new(StringComparer.Ordinal)
    {
        // The event itself, as Stripe.net needs it to read the payload back.
        "id", "object", "api_version", "created", "livemode", "type", "request", "data",
        // Payments, charges and disputes.
        "amount", "amount_received", "amount_refunded", "currency", "status", "reason",
        "charge", "latest_charge", "payment_intent",
        // Why a payment failed, and the masked method it was tried with.
        "last_payment_error", "code", "decline_code", "message", "payment_method",
        "card", "brand", "funding", "last4", "us_bank_account", "bank_name",
        // What we stamp on our own charges.
        "metadata", "propertyId", "recurringId", "period", "grossAmount", "feeAmount", "method",
    };

    /// <summary>Changes nothing the second time. What isn't JSON can't be processed either, so nothing of it stays.</summary>
    public static string Scrub(string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { return "{}"; }
        Scrub(root);
        return root?.ToJsonString() ?? "{}";
    }

    private static void Scrub(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).Where(k => !Kept.Contains(k)).ToList()) obj.Remove(key);
                // A customer's own events, which nothing here processes, have the customer id as their "id".
                if (obj["object"] is JsonValue kind && kind.TryGetValue(out string? name) && name == "customer") obj.Remove("id");
                foreach (var (_, value) in obj) Scrub(value);
                break;
            case JsonArray array:
                foreach (var item in array) Scrub(item);
                break;
        }
    }
}
