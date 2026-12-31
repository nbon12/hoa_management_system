using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Payments;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Payments;

/// <summary>
/// FR-007f (US1 scenarios 5 and 6): a payment that succeeds queues exactly one receipt email, however
/// often it is confirmed, redelivered or dispatched, and one that hasn't succeeded queues none.
/// </summary>
public class PaymentReceiptEmailTests(TestDatabaseFixture fixture) : AlertTestBase(fixture)
{
    private static async Task<JsonElement> JsonAsync(HttpResponseMessage res) =>
        JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;

    private async Task<string> CreateIntentAsync(string method)
    {
        using (var scope = Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().OutboxMessages.ExecuteDeleteAsync();
        await AuthenticateAsync();
        var intent = await JsonAsync(await Client.PostAsJsonAsync("/api/v1/payments/intent", new { amount = 250m, method }));
        return intent.GetProperty("paymentIntentId").GetString()!;
    }

    private async Task<JsonElement> ConfirmAsync(string intentId)
    {
        var res = await Client.PostAsJsonAsync("/api/v1/payments/one-time/confirm", new { paymentIntentId = intentId });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await JsonAsync(res);
    }

    private async Task SetStatusAsync(string intentId, string status, string? failureCode = null)
    {
        var current = await Stripe.GetPaymentIntentAsync(intentId);
        Stripe.SetOutcome(intentId, current with
        {
            Status = status, FailureCode = failureCode, CardBrand = null, Last4 = null, CardFunding = null,
        });
    }

    private async Task PostSucceededAsync(string intentId)
    {
        var json = JsonSerializer.Serialize(new
        {
            id = $"evt_{Guid.NewGuid():N}", @object = "event", type = "payment_intent.succeeded",
            api_version = global::Stripe.StripeConfiguration.ApiVersion,
            request = (string?)null,
            data = new { @object = new { id = intentId, @object = "payment_intent", latest_charge = $"ch_{intentId}", amount_received = 25000L } },
        });
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhooks/stripe")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("Stripe-Signature", "valid");
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(req)).StatusCode);
    }

    private async Task<List<OutboxMessage>> ReceiptRowsAsync(string transactionId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var id = Guid.Parse(transactionId);
        return await db.OutboxMessages.AsNoTracking()
            .Where(m => m.TransactionId == id && m.Kind == "receipt_email").ToListAsync();
    }

    [Fact]
    public async Task Confirm_CardSuccess_EnqueuesReceiptEmail()
    {
        var intentId = await CreateIntentAsync("card");

        var confirmed = await ConfirmAsync(intentId);
        await ConfirmAsync(intentId);              // a double-clicked confirm
        await PostSucceededAsync(intentId);        // and Stripe's own success event

        var row = Assert.Single(await ReceiptRowsAsync(confirmed.GetProperty("transactionId").GetString()!));
        Assert.Equal(OutboxStatus.Sent, row.Status);
        var email = Assert.Single(Email.Sent);
        Assert.Equal("NekoHOA: receipt for your $257.50 payment", email.Subject);
        Assert.Contains(confirmed.GetProperty("confirmationNumber").GetString()!, email.Body);
        Assert.Contains("Payment method: Visa •• 4242", email.Body);
        Assert.Contains("Amount: $250.00", email.Body);
        Assert.Contains("Processing fee: $7.50", email.Body);
        Assert.Contains("/app/payments/statement", email.Body);
    }

    [Fact]
    public async Task Ach_QueuesReceiptOnlyOnSettlement_AndOnce()
    {
        var intentId = await CreateIntentAsync("ach");
        await SetStatusAsync(intentId, "processing");

        var confirmed = await ConfirmAsync(intentId);
        var transactionId = confirmed.GetProperty("transactionId").GetString()!;
        Assert.Equal("Pending", confirmed.GetProperty("status").GetString());
        Assert.Empty(await ReceiptRowsAsync(transactionId));

        await PostSucceededAsync(intentId);
        await PostSucceededAsync(intentId);        // a second success event for the same payment

        Assert.Single(await ReceiptRowsAsync(transactionId));
        Assert.Contains("Total charged: $250.00", Assert.Single(Email.Sent).Body);
    }

    [Fact]
    public async Task Confirm_Declined_QueuesNoReceipt()
    {
        var intentId = await CreateIntentAsync("card");
        await SetStatusAsync(intentId, "requires_payment_method", "card_declined");

        var confirmed = await ConfirmAsync(intentId);

        Assert.Equal("Failed", confirmed.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, confirmed.GetProperty("receiptId").ValueKind);
        Assert.Empty(await ReceiptRowsAsync(confirmed.GetProperty("transactionId").GetString()!));
        Assert.Empty(Email.Sent);
    }

    // The payment page's confirm and the success webhook dispatch at nearly the same moment.
    [Fact]
    public async Task TwoDispatchersAtOnce_SendTheEmailOnce()
    {
        Guid messageId;
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.OutboxMessages.ExecuteDeleteAsync();
            var message = new OutboxMessage
            {
                Id = Guid.NewGuid(), Kind = "receipt_email", OwnerId = await db.Owners.Select(o => o.Id).FirstAsync(),
                PayloadJson = JsonSerializer.Serialize(new AlertMessage("race@nekohoa.dev", "receipt", "body")),
            };
            db.OutboxMessages.Add(message);
            await db.SaveChangesAsync();
            messageId = message.Id;
        }
        Email.SendDelay = TimeSpan.FromMilliseconds(500);

        async Task<int> DispatchAsync()
        {
            using var scope = Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchPendingAsync();
        }
        var delivered = await Task.WhenAll(DispatchAsync(), DispatchAsync());

        Assert.Equal(1, delivered.Sum());
        Assert.Single(Email.Sent);
        using var verify = Services.CreateScope();
        var row = await verify.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == messageId);
        Assert.Equal(OutboxStatus.Sent, row.Status);
        Assert.Equal(1, row.Attempts);
    }
}
