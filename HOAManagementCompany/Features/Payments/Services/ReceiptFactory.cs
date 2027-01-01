using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Features.Payments.Services;

/// <summary>Builds a durable <see cref="Receipt"/> snapshot for a settled transaction (FR-007f).</summary>
public static class ReceiptFactory
{
    /// <summary>Human-facing confirmation number, e.g. <c>CONF-1A2B3C4D5E6F</c>.</summary>
    public static string NewConfirmationNumber() =>
        $"CONF-{Guid.NewGuid():N}"[..15].ToUpperInvariant();

    /// <summary>
    /// Masked method label (FR-004c): <c>Visa •• 4242</c> or <c>Chase •• 6789</c>, and plain <c>Card</c>
    /// or <c>ACH</c> when the processor gave no details.
    /// </summary>
    public static string MaskMethod(PaymentMethod method, string? brandOrBank, string? last4)
    {
        if (string.IsNullOrEmpty(last4)) return method == PaymentMethod.Ach ? "ACH" : "Card";
        var name = Capitalize(brandOrBank) ?? (method == PaymentMethod.Ach ? "Bank" : "Card");
        return $"{(name.Length > 40 ? name[..40].TrimEnd() : name)} •• {last4}";   // Bank names can be long.
    }

    /// <summary>The label for a transaction, including one recorded before labels were stored.</summary>
    public static string LabelFor(PaymentTransaction txn) => txn.MaskedMethod ?? MaskMethod(txn.PaymentMethod, null, null);

    public static Receipt Create(PaymentTransaction txn) => new()
    {
        TransactionId = txn.Id,
        OwnerId = txn.OwnerId,
        ConfirmationNumber = NewConfirmationNumber(),
        MaskedMethod = LabelFor(txn),
        GrossAmount = txn.GrossAmount,
        FeeAmount = txn.FeeAmount,
        Total = txn.Total,
        RenderModel = JsonSerializer.Serialize(new
        {
            txn.GrossAmount,
            txn.FeeAmount,
            txn.Total,
            method = LabelFor(txn),
        }),
    };

    private static string? Capitalize(string? s) =>
        string.IsNullOrEmpty(s) ? null : char.ToUpperInvariant(s[0]) + s[1..];
}
