using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Webhooks;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Infrastructure.Persistence.Migrations;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using PaymentMethod = HOAManagementCompany.Domain.Enums.PaymentMethod;

namespace HOAManagementCompany.Tests.Integration.Payments;

/// <summary>The webhook sink: signature verification, durable inbox persistence, and dedupe (FR-032/FR-017).</summary>
public class WebhookEndpointTests(TestDatabaseFixture fixture) : PaymentTestBase(fixture)
{
    private static readonly Guid PropertyId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    private async Task<HttpResponseMessage> PostWebhookAsync(string json, string signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhooks/stripe")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Stripe-Signature", signature);
        return await Client.SendAsync(request);
    }

    private async Task<PaymentTransaction> SeedPendingAchAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var ownerId = await db.Owners.Where(o => o.PropertyId == PropertyId).Select(o => o.Id).FirstAsync();
        var txn = new PaymentTransaction
        {
            Id = Guid.NewGuid(),
            PropertyId = PropertyId,
            OwnerId = ownerId,
            StripePaymentIntentId = $"pi_test_{Guid.NewGuid():N}",
            StripeChargeId = $"ch_test_{Guid.NewGuid():N}",
            GrossAmount = 250m,
            Total = 250m,
            Status = TransactionStatus.Pending,
            PaymentMethod = PaymentMethod.Ach,
        };
        db.PaymentTransactions.Add(txn);
        await db.SaveChangesAsync();
        return txn;
    }

    private static string SucceededJson(string eventId, string intentId, string chargeId) =>
        JsonSerializer.Serialize(new
        {
            id = eventId,
            @object = "event",
            type = "payment_intent.succeeded",
            api_version = global::Stripe.StripeConfiguration.ApiVersion,
            request = (string?)null,   // EventConverter dereferences `request`; ParseEvent checks api_version.
            data = new { @object = new { id = intentId, @object = "payment_intent", latest_charge = chargeId, amount_received = 25000L } },
        });

    [Fact]
    public async Task InvalidSignature_Returns400()
    {
        var res = await PostWebhookAsync(SucceededJson($"evt_{Guid.NewGuid():N}", "pi_x", "ch_x"), "invalid");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task ValidEvent_PersistsInboxAndProcesses()
    {
        var txn = await SeedPendingAchAsync();
        var eventId = $"evt_{Guid.NewGuid():N}";

        var res = await PostWebhookAsync(
            SucceededJson(eventId, txn.StripePaymentIntentId!, txn.StripeChargeId!), "t=1,v1=ok");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var inbox = await db.WebhookEventInbox.FirstOrDefaultAsync(w => w.StripeEventId == eventId);
        Assert.NotNull(inbox);
        Assert.Equal(WebhookProcessingStatus.Processed, inbox!.Status);

        var reloaded = await db.PaymentTransactions.FirstAsync(t => t.Id == txn.Id);
        Assert.Equal(TransactionStatus.Succeeded, reloaded.Status);
    }

    [Fact]
    public async Task DuplicateEvent_IsAckedWithoutReprocessing()
    {
        var txn = await SeedPendingAchAsync();
        var eventId = $"evt_{Guid.NewGuid():N}";
        var json = SucceededJson(eventId, txn.StripePaymentIntentId!, txn.StripeChargeId!);

        var first = await PostWebhookAsync(json, "t=1,v1=ok");
        var second = await PostWebhookAsync(json, "t=1,v1=ok");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var payments = await db.LedgerEntries
            .CountAsync(e => e.TransactionId == txn.Id && e.EntryType == LedgerEntryType.Payment);
        Assert.Equal(1, payments);   // settled exactly once despite duplicate delivery
    }

    // FR-032a: a decline carries the payer's name, address, email and phone. None of it is needed to process it.
    [Fact]
    public async Task Webhook_PersistsScrubbedPayload()
    {
        var eventId = $"evt_{Guid.NewGuid():N}";
        var res = await PostWebhookAsync(StripeEventJson.Decline(eventId, "pi_scrub", "ch_scrub"), "t=1,v1=ok");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        using var scope = Services.CreateScope();
        var row = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .WebhookEventInbox.SingleAsync(w => w.StripeEventId == eventId);
        var stored = row.Payload;

        Assert.True(row.PayloadScrubbed);

        Assert.All(StripeEventJson.PersonalData, personal => Assert.DoesNotContain(personal, stored));
        var intent = JsonDocument.Parse(stored).RootElement.GetProperty("data").GetProperty("object");
        Assert.Equal("pi_scrub", intent.GetProperty("id").GetString());
        Assert.Equal(25750, intent.GetProperty("amount").GetInt64());
        Assert.Equal("ch_scrub", intent.GetProperty("last_payment_error").GetProperty("charge").GetString());
        Assert.Equal("card_declined", intent.GetProperty("last_payment_error").GetProperty("code").GetString());
    }

    // FR-032a for the events stored before it: the migration's SQL, run over one of them.
    [Fact]
    public async Task Migration_ScrubsStoredPayloads_AndTheyCanStillBeRead()
    {
        var (raw, broken) = ($"evt_{Guid.NewGuid():N}", $"evt_{Guid.NewGuid():N}");
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.WebhookEventInbox.AddRange(
            new WebhookEventInbox
            {
                StripeEventId = raw, EventType = "payment_intent.payment_failed", Status = WebhookProcessingStatus.Processed,
                Payload = StripeEventJson.Decline(raw, "pi_old", "ch_old"),
            },
            new WebhookEventInbox
            {
                StripeEventId = broken, EventType = "payment_intent.payment_failed", Status = WebhookProcessingStatus.Processed,
                Payload = $"not JSON, but {StripeEventJson.PersonalData[0]}",
            });
        await db.SaveChangesAsync();

        // Through a command: EF would read the braces in the SQL as parameters.
        await db.Database.OpenConnectionAsync();
        await using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText = ScrubWebhookPayloads.ScrubSql;
            await command.ExecuteNonQueryAsync();
        }

        Assert.False(await db.WebhookEventInbox.AnyAsync(w => !w.PayloadScrubbed));
        var stored = await db.WebhookEventInbox.AsNoTracking().Where(w => w.StripeEventId == raw || w.StripeEventId == broken)
            .ToDictionaryAsync(w => w.StripeEventId, w => w.Payload);
        Assert.All(StripeEventJson.PersonalData, personal => Assert.DoesNotContain(personal, stored[raw]));
        Assert.Equal("{}", stored[broken]);
        var intent = (global::Stripe.PaymentIntent)global::Stripe.EventUtility.ParseEvent(stored[raw]).Data.Object;
        Assert.Equal(StripeEventJson.ExpectedDecline("ch_old"), Infrastructure.Payments.StripeDecline.From(intent.LastPaymentError));
        Assert.Equal("250.00", intent.Metadata["grossAmount"]);
    }

    // What a payment is stamped with when it is created has to survive, or a retry can't tell whose it is.
    [Fact]
    public async Task ScrubbedPayload_KeepsEverythingWeStampOnAPayment()
    {
        await AuthenticateAsync();
        var created = await Client.PostAsJsonAsync("/api/v1/payments/intent", new { amount = 250m, method = "card" });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var stamped = Stripe.CreatedIntents[^1].Metadata!;
        Assert.NotEmpty(stamped);

        var scrubbed = StripePayloadScrubber.Scrub(JsonSerializer.Serialize(new { metadata = stamped }));

        Assert.Equal(stamped.OrderBy(m => m.Key),
            JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(scrubbed)!["metadata"].OrderBy(m => m.Key));
    }

    // FR-032a: what the previous version stored during a rollout, or during a rollback of weeks.
    [Fact]
    public async Task Reconcile_ScrubsEventsStoredDuringADeploy()
    {
        var eventId = $"evt_{Guid.NewGuid():N}";
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.WebhookEventInbox.Add(new WebhookEventInbox
        {
            StripeEventId = eventId, EventType = "payment_intent.payment_failed", Status = WebhookProcessingStatus.Processed,
            ReceivedAt = DateTimeOffset.UtcNow.AddDays(-40),
            Payload = StripeEventJson.Decline(eventId, "pi_rollout", "ch_rollout"),
        });
        await db.SaveChangesAsync();

        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/jobs/reconcile");
        req.Headers.Add("X-Scheduler-Secret", "test-scheduler-secret");
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(req)).StatusCode);

        var stored = (await db.WebhookEventInbox.AsNoTracking().SingleAsync(w => w.StripeEventId == eventId)).Payload;
        Assert.All(StripeEventJson.PersonalData, personal => Assert.DoesNotContain(personal, stored));
        Assert.Contains("pi_rollout", stored);
    }

    [Fact]
    public void CustomerEvent_KeepsNothingAboutTheCustomer()
    {
        var scrubbed = StripePayloadScrubber.Scrub(
            """{"id":"evt_1","object":"event","type":"customer.updated","data":{"object":{"id":"cus_dana","object":"customer","email":"dana.payer@example.com"}}}""");

        Assert.Equal("""{"id":"evt_1","object":"event","type":"customer.updated","data":{"object":{"object":"customer"}}}""", scrubbed);
    }

    // A retry has only the stored event, so everything a handler reads from one has to be in it.
    [Fact]
    public void ScrubbedPayload_KeepsWhatEachHandlerReads()
    {
        static T Stored<T>(string type, object data) => (T)global::Stripe.EventUtility.ParseEvent(StripePayloadScrubber.Scrub(
            JsonSerializer.Serialize(new
            {
                id = "evt_1", @object = "event", type, api_version = global::Stripe.StripeConfiguration.ApiVersion,
                request = (string?)null, data = new { @object = data },
            }))).Data.Object;

        var settled = Stored<global::Stripe.PaymentIntent>("payment_intent.succeeded", new
        {
            id = "pi_1", @object = "payment_intent", latest_charge = "ch_1", amount_received = 25000L, currency = "usd", created = 1784817665,
        });
        Assert.Equal(("pi_1", "ch_1", 25000L, "usd", 2026),
            (settled.Id, settled.LatestChargeId, settled.AmountReceived, settled.Currency, settled.Created.Year));

        var refunded = Stored<global::Stripe.Charge>("charge.refunded", new { id = "ch_1", @object = "charge", amount_refunded = 3000L });
        Assert.Equal(("ch_1", 3000L), (refunded.Id, refunded.AmountRefunded));

        var dispute = Stored<global::Stripe.Dispute>("charge.dispute.closed",
            new { id = "dp_1", @object = "dispute", charge = "ch_1", payment_intent = "pi_1", status = "lost" });
        Assert.Equal(("dp_1", "ch_1", "pi_1", "lost"), (dispute.Id, dispute.ChargeId, dispute.PaymentIntentId, dispute.Status));
    }
}
