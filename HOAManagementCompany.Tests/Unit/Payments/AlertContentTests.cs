using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Payments.Alerts;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Payments;

/// <summary>The words residents receive (FR-007f, FR-021, FR-022; contracts/webhook-events.md).</summary>
public class AlertContentTests
{
    private static readonly DateTimeOffset When = new(2026, 7, 15, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PaymentFailed_IncludesAmountDateAndLink()
    {
        var txn = new PaymentTransaction { Total = 257.50m, IsRecurring = true, CreatedAt = When };

        var copy = AlertContent.PaymentFailed(txn, "insufficient funds", "https://app.example.com/app/payments/recurring");

        Assert.Equal(
            "NekoHOA: your automatic payment of $257.50 on Jul 15, 2026 could not be completed (insufficient funds). "
            + "Update your payment method at https://app.example.com/app/payments/recurring. Reply STOP to opt out.",
            copy.Sms);
        Assert.Contains("$257.50 on Jul 15, 2026", copy.EmailBody);
        Assert.Contains("Reason: insufficient funds.", copy.EmailBody);
        Assert.Contains("https://app.example.com/app/payments/recurring", copy.EmailBody);
    }

    [Fact]
    public void PaymentReceipt_ShowsMethodAmountsDateAndConfirmation()
    {
        var receipt = new Receipt
        {
            ConfirmationNumber = "CONF-1A2B3C4D5E", MaskedMethod = "Visa •• 4242",
            GrossAmount = 250m, FeeAmount = 7.50m, Total = 257.50m, IssuedAt = When,
        };

        var (subject, body) = AlertContent.PaymentReceipt(receipt, isRecurring: false, "https://app.example.com/app/payments/statement");

        Assert.Equal("NekoHOA: receipt for your $257.50 payment", subject);
        Assert.Contains("Confirmation number: CONF-1A2B3C4D5E", body);
        Assert.Contains("Date: July 15, 2026", body);
        Assert.Contains("Payment method: Visa •• 4242", body);
        Assert.Contains("Amount: $250.00", body);
        Assert.Contains("Processing fee: $7.50", body);
        Assert.Contains("Total charged: $257.50", body);
        Assert.Contains("https://app.example.com/app/payments/statement", body);
    }
}
