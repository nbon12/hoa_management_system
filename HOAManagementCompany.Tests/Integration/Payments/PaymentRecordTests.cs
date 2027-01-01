using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Payments;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using PaymentMethod = HOAManagementCompany.Domain.Enums.PaymentMethod;

namespace HOAManagementCompany.Tests.Integration.Payments;

/// <summary>
/// What a payment leaves on record: a declined card attempt (US1 scenario 3), the bank name and last 4 of
/// an ACH payment (US1 scenario 2, FR-004c), and the payout that carried the money to the bank (FR-037).
/// </summary>
public class PaymentRecordTests(TestDatabaseFixture fixture) : AlertTestBase(fixture)
{
    private static readonly Guid PropertyId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
    }

    private async Task<T> WithDbAsync<T>(Func<ApplicationDbContext, Task<T>> work)
    {
        using var scope = Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private async Task<string> CreateIntentAsync(string method)
    {
        await WithDbAsync(async db =>
        {
            await db.LedgerEntries.Where(e => e.TransactionId != null && e.PropertyId == PropertyId).ExecuteDeleteAsync();
            return await db.PaymentTransactions.Where(t => t.PropertyId == PropertyId).ExecuteDeleteAsync();
        });
        await AuthenticateAsync();
        var intent = await JsonAsync(await Client.PostAsJsonAsync("/api/v1/payments/intent", new { amount = 250m, method }));
        return intent.GetProperty("paymentIntentId").GetString()!;
    }

    private async Task<JsonElement> ConfirmAsync(string intentId) => await JsonAsync(
        await Client.PostAsJsonAsync("/api/v1/payments/one-time/confirm", new { paymentIntentId = intentId }));

    private async Task PostWebhookAsync(string type, object intent)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhooks/stripe")
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                id = $"evt_{Guid.NewGuid():N}", @object = "event", type,
                api_version = global::Stripe.StripeConfiguration.ApiVersion, request = (string?)null,
                data = new { @object = intent },
            }), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("Stripe-Signature", "valid");
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(req)).StatusCode);
    }

    /// <summary>Stripe's event for a declined card on a one-time intent, with the metadata we stamped on it.</summary>
    private Task PostDeclineAsync(
        string intentId, string? chargeId, string methodId = "pm_declined", string? latestCharge = null, string type = "card") => PostWebhookAsync("payment_intent.payment_failed", new
    {
        id = intentId, @object = "payment_intent", currency = "usd", latest_charge = latestCharge ?? chargeId,
        metadata = Stripe.CreatedIntents[^1].Metadata,
        last_payment_error = new
        {
            code = "card_declined", message = "Your card was declined.", charge = chargeId,
            payment_method = new
            {
                id = methodId, @object = "payment_method", type,
                card = type == "card" ? new { brand = "visa", last4 = "0002", funding = "credit" } : null,
            },
        },
    });

    private Task<List<PaymentTransaction>> TransactionsAsync() => WithDbAsync(db => db.PaymentTransactions.AsNoTracking()
        .Where(t => t.PropertyId == PropertyId).OrderBy(t => t.CreatedAt).ToListAsync());

    [Fact]
    public async Task DeclinedCard_IsRecorded_AndARetryOnTheSameIntentStillSettles()
    {
        var intentId = await CreateIntentAsync("card");
        var chargeId = $"ch_{Guid.NewGuid():N}";

        await PostDeclineAsync(intentId, chargeId);
        await PostDeclineAsync(intentId, chargeId);   // Stripe sends it again

        var declined = Assert.Single(await TransactionsAsync());
        Assert.Equal(TransactionStatus.Failed, declined.Status);
        Assert.Equal("card_declined", declined.FailureCode);
        Assert.Equal("Your card was declined.", declined.FailureMessage);
        Assert.Equal(257.50m, declined.Total);
        Assert.Contains(intentId, declined.Metadata);

        var history = await JsonAsync(await Client.GetAsync("/api/v1/payments/transactions"));
        var shown = Assert.Single(history.GetProperty("items").EnumerateArray());
        Assert.Equal("Failed", shown.GetProperty("status").GetString());
        Assert.Equal("Visa •• 0002", shown.GetProperty("maskedMethod").GetString());

        // The resident fixes the card and pays with the same intent.
        var paid = await ConfirmAsync(intentId);
        Assert.Equal("Succeeded", paid.GetProperty("status").GetString());
        Assert.NotEqual(declined.Id.ToString(), paid.GetProperty("transactionId").GetString());
        Assert.Equal([TransactionStatus.Failed, TransactionStatus.Succeeded], (await TransactionsAsync()).Select(t => t.Status));
        Assert.Equal(1, await WithDbAsync(db => db.LedgerEntries
            .CountAsync(e => e.PropertyId == PropertyId && e.TransactionId != null)));
    }

    // Stripe doesn't promise order: the decline can be reported after the retry has succeeded.
    [Fact]
    public async Task DeclineReportedAfterTheRetrySucceeded_LeavesThePaymentSucceeded()
    {
        var intentId = await CreateIntentAsync("card");
        var paid = await ConfirmAsync(intentId);

        await PostDeclineAsync(intentId, $"ch_{Guid.NewGuid():N}");

        var rows = await TransactionsAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(TransactionStatus.Succeeded, rows.Single(t => t.Id.ToString() == paid.GetProperty("transactionId").GetString()).Status);
        Assert.Single(rows, t => t.Status == TransactionStatus.Failed);
        Assert.Empty(Sms.Sent);
    }

    [Fact]
    public async Task ConfirmOfADecline_AndItsWebhook_GiveOneRecord()
    {
        var intentId = await CreateIntentAsync("card");
        var succeeded = await Stripe.GetPaymentIntentAsync(intentId);
        Stripe.SetOutcome(intentId, succeeded with
        {
            Status = "requires_payment_method",
            Decline = new StripeDecline(succeeded.LatestChargeId, "pm_declined", "card", CardFunding.Credit, "visa", "0002",
                "card_declined", "Your card was declined."),
        });

        var declined = await ConfirmAsync(intentId);
        Assert.Equal("Failed", declined.GetProperty("status").GetString());
        await PostDeclineAsync(intentId, succeeded.LatestChargeId!);
        Assert.Single(await TransactionsAsync());

        Stripe.SetOutcome(intentId, succeeded with { LatestChargeId = $"ch_{Guid.NewGuid():N}" });
        Assert.Equal("Succeeded", (await ConfirmAsync(intentId)).GetProperty("status").GetString());
    }

    // A failed 3D Secure check makes no charge, and the intent keeps pointing at an earlier declined one.
    [Fact]
    public async Task AttemptsThatMadeNoCharge_AreEachRecordedOnce()
    {
        var intentId = await CreateIntentAsync("card");
        var declinedCharge = $"ch_{Guid.NewGuid():N}";

        await PostDeclineAsync(intentId, declinedCharge, "pm_1");
        await PostDeclineAsync(intentId, null, "pm_2", latestCharge: declinedCharge);
        await PostDeclineAsync(intentId, null, "pm_3", latestCharge: declinedCharge);
        await PostDeclineAsync(intentId, null, "pm_3", latestCharge: declinedCharge);   // Stripe sends it again

        var rows = await TransactionsAsync();
        Assert.Equal([declinedCharge, null, null], rows.Select(t => t.StripeChargeId));
        Assert.All(rows, t => Assert.Equal(TransactionStatus.Failed, t.Status));
    }

    // Stripe's form can offer a bank account whichever button the resident clicked. What was charged decides
    // how the payment settles, and whether a return takes the credit back (FR-014c).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]   // Stripe only promises to name the charge on card errors.
    public async Task BankAccountUsedAfterClickingCard_IsAnAchPayment_AndItsReturnIsReversed(bool errorNamesCharge)
    {
        var intentId = await CreateIntentAsync("card");
        var intent = await Stripe.GetPaymentIntentAsync(intentId);
        Stripe.SetOutcome(intentId, intent with
        {
            Status = "processing", PaymentMethodType = "us_bank_account", CardFunding = null, CardBrand = null,
            BankName = "STRIPE TEST BANK", Last4 = "6789",
        });
        await ConfirmAsync(intentId);
        await PostWebhookAsync("payment_intent.succeeded", new
        {
            id = intentId, @object = "payment_intent", latest_charge = intent.LatestChargeId, amount_received = 25750L,
        });
        var settled = Assert.Single(await TransactionsAsync());
        Assert.Equal((PaymentMethod.Ach, TransactionStatus.Succeeded), (settled.PaymentMethod, settled.Status));

        await PostWebhookAsync("payment_intent.payment_failed", new
        {
            id = intentId, @object = "payment_intent", currency = "usd", latest_charge = intent.LatestChargeId,
            metadata = Stripe.CreatedIntents[^1].Metadata,
            last_payment_error = new { code = "insufficient_funds", message = "Returned.", charge = errorNamesCharge ? intent.LatestChargeId : null },
        });

        var returned = Assert.Single(await TransactionsAsync());
        Assert.Equal((TransactionStatus.Returned, "insufficient_funds"), (returned.Status, returned.ReturnCode));
        Assert.Equal(250m, await WithDbAsync(db => db.LedgerEntries
            .Where(e => e.TransactionId == returned.Id && e.EntryType == LedgerEntryType.Reversal).Select(e => e.ChargeAmount).SingleAsync()));
    }

    // One intent can take a declined try and then a bank payment, and the decline can be reported last.
    [Theory]
    [InlineData(false, true, "card")]
    [InlineData(false, false, "card")]
    [InlineData(true, true, "card")]
    [InlineData(true, false, "card")]
    [InlineData(false, false, "us_bank_account")]   // Another bank account that failed verification.
    [InlineData(true, false, "us_bank_account")]
    public async Task EarlierDeclineReportedAfterABankPayment_LeavesTheBankPaymentAlone(
        bool settled, bool declineMadeCharge, string declinedType)
    {
        var intentId = await CreateIntentAsync("ach");
        var intent = await Stripe.GetPaymentIntentAsync(intentId);
        Stripe.SetOutcome(intentId, intent with
        {
            Status = "processing", PaymentMethodType = "us_bank_account", CardFunding = null, CardBrand = null,
            BankName = "STRIPE TEST BANK", Last4 = "6789",
        });
        await ConfirmAsync(intentId);
        Task SettleAsync() => PostWebhookAsync("payment_intent.succeeded", new
        {
            id = intentId, @object = "payment_intent", latest_charge = intent.LatestChargeId, amount_received = 25000L,
        });
        if (settled) await SettleAsync();

        await PostDeclineAsync(intentId, declineMadeCharge ? $"ch_{Guid.NewGuid():N}" : null, type: declinedType);
        if (!settled) await SettleAsync();

        var rows = await TransactionsAsync();
        Assert.Equal(2, rows.Count);
        Assert.Single(rows, t => t.Status == TransactionStatus.Failed && t.StripePaymentIntentId is null);
        Assert.Single(rows, t => t.Status == TransactionStatus.Succeeded && t.StripePaymentIntentId == intentId);
        Assert.Equal(LedgerEntryType.Payment, await WithDbAsync(db => db.LedgerEntries
            .Where(e => e.PropertyId == PropertyId && e.TransactionId != null).Select(e => e.EntryType).SingleAsync()));
    }

    [Fact]
    public async Task BankPaymentAlreadySettledAtConfirm_IsCreditedWithAReceipt()
    {
        var intentId = await CreateIntentAsync("ach");
        var intent = await Stripe.GetPaymentIntentAsync(intentId);
        Stripe.SetOutcome(intentId, intent with { PaymentMethodType = "us_bank_account", CardFunding = null, CardBrand = null });

        Assert.Equal("Succeeded", (await ConfirmAsync(intentId)).GetProperty("status").GetString());

        var paid = Assert.Single(await TransactionsAsync());
        var entry = await WithDbAsync(db => db.LedgerEntries.AsNoTracking().SingleAsync(e => e.TransactionId == paid.Id));
        Assert.Equal((LedgerEntryType.Payment, 250m), (entry.EntryType, entry.PaymentAmount));
        Assert.Contains("ACH", entry.Description);
        Assert.Equal(1, await WithDbAsync(db => db.Receipts.CountAsync(r => r.TransactionId == paid.Id)));
        Assert.Single(Email.Sent);
    }

    // 018 FR-B5 holds on this path too: what Stripe received must equal what we expected.
    [Fact]
    public async Task BankPaymentSettledAtConfirmWithAnotherAmount_IsHeldForReview()
    {
        var intentId = await CreateIntentAsync("ach");
        var intent = await Stripe.GetPaymentIntentAsync(intentId);
        Stripe.SetOutcome(intentId, intent with { PaymentMethodType = "us_bank_account", AmountReceived = 24999 });

        Assert.Equal("Pending", (await ConfirmAsync(intentId)).GetProperty("status").GetString());

        var held = Assert.Single(await TransactionsAsync());
        Assert.Equal(1, await WithDbAsync(db => db.SettlementReviewQueue.CountAsync(r => r.TransactionId == held.Id)));
        Assert.Equal(0, await WithDbAsync(db => db.LedgerEntries.CountAsync(e => e.TransactionId == held.Id)));
    }

    // The other way round: a card charge is settled at once, and no later event would credit it.
    [Fact]
    public async Task CardUsedAfterClickingBank_IsCreditedAtOnce()
    {
        var intentId = await CreateIntentAsync("ach");   // The fake's default outcome is a paid card.

        Assert.Equal("Succeeded", (await ConfirmAsync(intentId)).GetProperty("status").GetString());

        var paid = Assert.Single(await TransactionsAsync());
        Assert.Equal(PaymentMethod.Card, paid.PaymentMethod);
        Assert.Equal(1, await WithDbAsync(db => db.LedgerEntries.CountAsync(e => e.TransactionId == paid.Id)));
    }

    [Fact]
    public async Task Ach_ShowsBankAndLast4_WhilePendingAndOnTheReceipt()
    {
        var intentId = await CreateIntentAsync("ach");
        var intent = await Stripe.GetPaymentIntentAsync(intentId);
        Stripe.SetOutcome(intentId, intent with
        {
            Status = "processing", PaymentMethodType = "us_bank_account", CardFunding = null, CardBrand = null,
            BankName = "STRIPE TEST BANK", Last4 = "6789",
        });

        var pending = await ConfirmAsync(intentId);
        Assert.Equal("Pending", pending.GetProperty("status").GetString());
        Assert.Equal("STRIPE TEST BANK •• 6789", pending.GetProperty("maskedMethod").GetString());

        // US1-AS2: the ledger entry is deferred until the success webhook confirms settlement.
        var pendingTxn = Assert.Single(await TransactionsAsync());
        Assert.Equal(TransactionStatus.Pending, pendingTxn.Status);
        Assert.Equal(0, await WithDbAsync(db => db.LedgerEntries.CountAsync(e => e.TransactionId == pendingTxn.Id)));

        await PostWebhookAsync("payment_intent.succeeded", new
        {
            id = intentId, @object = "payment_intent", latest_charge = intent.LatestChargeId, amount_received = 25000L,
        });

        var settled = Assert.Single(await WithDbAsync(db => db.LedgerEntries.AsNoTracking()
            .Where(e => e.TransactionId == pendingTxn.Id).ToListAsync()));
        Assert.Equal(LedgerEntryType.Payment, settled.EntryType);
        Assert.Equal(250m, settled.PaymentAmount);

        var receipt = await WithDbAsync(db => db.Receipts.AsNoTracking().SingleAsync(r => r.Transaction.PropertyId == PropertyId));
        Assert.Equal("STRIPE TEST BANK •• 6789", receipt.MaskedMethod);
        Assert.Contains("Payment method: STRIPE TEST BANK •• 6789", Assert.Single(Email.Sent).Body);
    }

    // FR-037: the hourly sweep matches payouts to payments; one unreadable payout doesn't stop the others.
    [Fact]
    public async Task Reconcile_RecordsThePayout_OnlyOnThePaymentsItCarried()
    {
        await CreateIntentAsync("card");   // clears this home's payments
        async Task<Guid> SeedAsync(string? balanceTransaction, int paidDaysAgo = 3) =>
            await WithDbAsync(async db =>
            {
                var txn = new PaymentTransaction
                {
                    Id = Guid.NewGuid(), PropertyId = PropertyId,
                    OwnerId = await db.Owners.Where(o => o.PropertyId == PropertyId).Select(o => o.Id).FirstAsync(),
                    StripePaymentIntentId = $"pi_{Guid.NewGuid():N}", StripeChargeId = $"ch_{Guid.NewGuid():N}",
                    GrossAmount = 10m, Total = 10m, Status = TransactionStatus.Succeeded, PaymentMethod = PaymentMethod.Card,
                    StripeBalanceTransactionId = balanceTransaction, CreatedAt = DateTimeOffset.UtcNow.AddDays(-paidDaysAgo), UpdatedAt = DateTimeOffset.UtcNow.AddDays(-3),
                };
                db.PaymentTransactions.Add(txn);
                await db.SaveChangesAsync();
                return txn.Id;
            });
        var carried = await SeedAsync("txn_carried");
        var heldForReview = await SeedAsync("txn_held", paidDaysAgo: 90);   // Settled long after it was paid.
        var notYet = await SeedAsync("txn_not_yet");
        var unsettled = await SeedAsync(null);
        Stripe.Payouts["po_unreadable"] = [];
        Stripe.Payouts["po_paid"] = ["txn_carried", "txn_held", "txn_someone_else"];
        Stripe.Unreachable.Add("po_unreadable");

        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/jobs/reconcile");
        req.Headers.Add("X-Scheduler-Secret", "test-scheduler-secret");
        var swept = await JsonAsync(await Client.SendAsync(req));

        Assert.Equal(2, swept.GetProperty("capturedPayouts").GetInt32());
        var rows = (await TransactionsAsync()).ToDictionary(t => t.Id);
        Assert.Equal("po_paid", rows[carried].StripePayoutId);
        Assert.Equal("po_paid", rows[heldForReview].StripePayoutId);
        Assert.Null(rows[notYet].StripePayoutId);
        Assert.Null(rows[unsettled].StripePayoutId);
        // Its success webhook came before the payment was recorded, so the sweep fetches the reference.
        Assert.StartsWith("txn_test_", rows[unsettled].StripeBalanceTransactionId);
    }
}
