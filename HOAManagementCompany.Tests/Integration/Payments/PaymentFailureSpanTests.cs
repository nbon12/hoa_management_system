using System.Diagnostics;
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
/// FR-026: a failed payment or alert marks the trace of its request as errored, with a code and no personal
/// data. These requests answer 200, so the status code alone says that nothing went wrong.
/// </summary>
public class PaymentFailureSpanTests(TestDatabaseFixture fixture) : AlertTestBase(fixture)
{
    private static readonly Guid PropertyId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    private async Task<PaymentTransaction> SeedAsync(TransactionStatus status, PaymentMethod method, bool recurring = true, bool optedIn = false)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.OutboxMessages.ExecuteDeleteAsync();
        var owner = await db.Owners.FirstAsync(o => o.PropertyId == PropertyId);
        owner.AlertEmailOptIn = optedIn;
        owner.AlertSmsOptIn = false;
        var txn = new PaymentTransaction
        {
            Id = Guid.NewGuid(), PropertyId = PropertyId, OwnerId = owner.Id,
            StripePaymentIntentId = $"pi_test_{Guid.NewGuid():N}", StripeChargeId = $"ch_test_{Guid.NewGuid():N}",
            GrossAmount = 250m, Total = 250m, Status = status, PaymentMethod = method, IsRecurring = recurring,
        };
        db.PaymentTransactions.Add(txn);
        await db.SaveChangesAsync();
        return txn;
    }

    private async Task PostWebhookAsync(string json)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhooks/stripe")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("Stripe-Signature", "valid");
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(req)).StatusCode);
    }

    private static string Event(string type, object data) => JsonSerializer.Serialize(new
    {
        id = $"evt_{Guid.NewGuid():N}", @object = "event", type,
        api_version = global::Stripe.StripeConfiguration.ApiVersion, request = (string?)null, data = new { @object = data },
    });

    [Fact]
    public async Task FailedRecurringPayment_IsAnErrorSpan_WithoutPersonalData()
    {
        var txn = await SeedAsync(TransactionStatus.Pending, PaymentMethod.Card);

        await PostWebhookAsync(StripeEventJson.Decline($"evt_{Guid.NewGuid():N}", txn.StripePaymentIntentId!, txn.StripeChargeId!));

        var span = await RequestSpanAsync("/webhooks/stripe");
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal("payment failed: card_declined", span.StatusDescription);
        var exported = string.Join('\n', span.TagObjects.Concat(span.Events.SelectMany(e => e.Tags))
            .Select(t => $"{t.Key}={t.Value}").Append(span.DisplayName).Append(span.StatusDescription));
        Assert.All(StripeEventJson.PersonalData, personal => Assert.DoesNotContain(personal, exported));
    }

    [Fact]
    public async Task ReturnedBankPayment_IsAnErrorSpan()
    {
        var txn = await SeedAsync(TransactionStatus.Succeeded, PaymentMethod.Ach);

        await PostWebhookAsync(Event("payment_intent.payment_failed", new
        {
            id = txn.StripePaymentIntentId, @object = "payment_intent", last_payment_error = new { code = "R01", message = "returned" },
        }));

        var span = await RequestSpanAsync("/webhooks/stripe");
        Assert.Equal((ActivityStatusCode.Error, "payment returned: R01"), (span.Status, span.StatusDescription));
    }

    [Fact]
    public async Task LostDispute_IsAnErrorSpan()
    {
        var txn = await SeedAsync(TransactionStatus.Disputed, PaymentMethod.Card, recurring: false);

        await PostWebhookAsync(Event("charge.dispute.closed",
            new { id = "dp_1", @object = "dispute", charge = txn.StripeChargeId, status = "lost" }));

        var span = await RequestSpanAsync("/webhooks/stripe");
        Assert.Equal((ActivityStatusCode.Error, "payment dispute_lost"), (span.Status, span.StatusDescription));
    }

    [Fact]
    public async Task SettledPayment_IsNotAnErrorSpan()
    {
        var txn = await SeedAsync(TransactionStatus.Pending, PaymentMethod.Ach, recurring: false);

        await PostWebhookAsync(Event("payment_intent.succeeded", new
        {
            id = txn.StripePaymentIntentId, @object = "payment_intent", latest_charge = txn.StripeChargeId, amount_received = 25000L,
        }));

        Assert.NotEqual(ActivityStatusCode.Error, (await RequestSpanAsync("/webhooks/stripe")).Status);
    }

    [Fact]
    public async Task DeclinedOneTimePayment_IsAnErrorSpan()
    {
        await AuthenticateAsync();
        var created = await Client.PostAsJsonAsync("/api/v1/payments/intent", new { amount = 250m, method = "card" });
        var intentId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("paymentIntentId").GetString()!;
        var paid = await Stripe.GetPaymentIntentAsync(intentId);
        Stripe.SetOutcome(intentId, paid with
        {
            Status = "requires_payment_method", Decline = StripeEventJson.ExpectedDecline(paid.LatestChargeId!),
        });

        var confirmed = await Client.PostAsJsonAsync("/api/v1/payments/one-time/confirm", new { paymentIntentId = intentId });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        var span = await RequestSpanAsync("/one-time/confirm");
        Assert.Equal((ActivityStatusCode.Error, "payment failed: card_declined"), (span.Status, span.StatusDescription));
    }

    [Fact]
    public async Task AlertThatCannotBeSent_IsAnErrorSpan()
    {
        // The reconcile job sends what is waiting, and nothing else fails in it.
        var txn = await SeedAsync(TransactionStatus.Failed, PaymentMethod.Card, optedIn: true);
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.OutboxMessages.Add(new OutboxMessage
            {
                Kind = "email_alert", OwnerId = txn.OwnerId, TransactionId = txn.Id,
                PayloadJson = """{"Target":"dana.payer@example.com","Subject":"s","Body":"b"}""",
            });
            await db.SaveChangesAsync();
        }
        Email.RejectSends = true;

        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/jobs/reconcile");
        req.Headers.Add("X-Scheduler-Secret", "test-scheduler-secret");
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(req)).StatusCode);

        var span = await RequestSpanAsync("/jobs/reconcile");
        Assert.Equal((ActivityStatusCode.Error, "alert not sent: email"), (span.Status, span.StatusDescription));
    }

    [Fact]
    public async Task FailedPaymentWhoseAlertFailsToo_ShowsThePayment_AndRecordsBoth()
    {
        var txn = await SeedAsync(TransactionStatus.Pending, PaymentMethod.Card, optedIn: true);
        Email.RejectSends = true;

        await PostWebhookAsync(StripeEventJson.Decline($"evt_{Guid.NewGuid():N}", txn.StripePaymentIntentId!, txn.StripeChargeId!));

        var span = await RequestSpanAsync("/webhooks/stripe");
        Assert.Equal("payment failed: card_declined", span.StatusDescription);
        Assert.Equal(["payment failed: card_declined", "alert not sent: email"], span.Events.Select(e => e.Name));
    }
}
