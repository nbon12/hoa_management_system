using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Services;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Payments;

public class ReceiptFactoryTests
{
    [Fact]
    public void NewConfirmationNumber_HasPrefixAndFixedLength()
    {
        var conf = ReceiptFactory.NewConfirmationNumber();
        Assert.StartsWith("CONF-", conf);
        Assert.Equal(15, conf.Length);
        Assert.Equal(conf.ToUpperInvariant(), conf);
    }

    [Theory]
    [InlineData(PaymentMethod.Card, "visa", "4242", "Visa •• 4242")]
    [InlineData(PaymentMethod.Card, null, "1111", "Card •• 1111")]
    [InlineData(PaymentMethod.Card, null, null, "Card")]
    [InlineData(PaymentMethod.Ach, "STRIPE TEST BANK", "6789", "STRIPE TEST BANK •• 6789")]
    [InlineData(PaymentMethod.Ach, null, "6789", "Bank •• 6789")]
    [InlineData(PaymentMethod.Ach, null, null, "ACH")]
    public void MaskMethod_ShowsBrandOrBankAndLast4(PaymentMethod method, string? name, string? last4, string expected) =>
        Assert.Equal(expected, ReceiptFactory.MaskMethod(method, name, last4));

    [Fact]
    public void MaskMethod_LongBankName_FitsTheColumn()
    {
        var label = ReceiptFactory.MaskMethod(PaymentMethod.Ach, new string('B', 90), "6789");
        Assert.True(label.Length <= 50);
        Assert.EndsWith(" •• 6789", label);
    }

    [Fact]
    public void Create_CopiesTransactionAmounts_AndMasksMethod()
    {
        var txn = new PaymentTransaction
        {
            Id = Guid.NewGuid(),
            OwnerId = Guid.NewGuid(),
            GrossAmount = 250m,
            FeeAmount = 7.50m,
            Total = 257.50m,
            MaskedMethod = "Mastercard •• 5555",
        };

        var receipt = ReceiptFactory.Create(txn);

        Assert.Equal(txn.Id, receipt.TransactionId);
        Assert.Equal(txn.OwnerId, receipt.OwnerId);
        Assert.Equal(250m, receipt.GrossAmount);
        Assert.Equal(7.50m, receipt.FeeAmount);
        Assert.Equal(257.50m, receipt.Total);
        Assert.Equal("Mastercard •• 5555", receipt.MaskedMethod);
        Assert.StartsWith("CONF-", receipt.ConfirmationNumber);
        Assert.Contains("257.50", receipt.RenderModel);
    }
}
