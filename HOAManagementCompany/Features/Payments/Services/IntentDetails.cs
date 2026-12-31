using System.Globalization;
using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Features.Payments.Services;

/// <summary>
/// The property, method and amounts stamped on a one-time PaymentIntent's metadata when it was created
/// (FR-007b). They are the server's own figures, so confirm and the webhook read them, never the client.
/// </summary>
public sealed record IntentDetails(Guid PropertyId, decimal Gross, decimal Fee, PaymentMethod Method)
{
    /// <summary>Null when the metadata isn't from a one-time payment of ours.</summary>
    public static IntentDetails? From(IReadOnlyDictionary<string, string>? metadata)
    {
        if (metadata is null || metadata.ContainsKey("recurringId")
            || !metadata.TryGetValue("propertyId", out var property) || !Guid.TryParse(property, out var propertyId))
            return null;
        var method = metadata.TryGetValue("method", out var m) && m.Equals(nameof(PaymentMethod.Ach), StringComparison.OrdinalIgnoreCase)
            ? PaymentMethod.Ach
            : PaymentMethod.Card;
        return new IntentDetails(propertyId, Amount(metadata, "grossAmount"), Amount(metadata, "feeAmount"), method);
    }

    private static decimal Amount(IReadOnlyDictionary<string, string> metadata, string key) =>
        metadata.TryGetValue(key, out var v) && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)
            ? d
            : 0m;
}
