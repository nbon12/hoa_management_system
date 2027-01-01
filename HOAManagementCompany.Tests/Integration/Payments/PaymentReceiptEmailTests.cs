using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Alerts;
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
    private static readonly Guid PropertyId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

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
        Assert.Equal("resident@nekohoa.dev", email.Target);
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

    // A co-resident pays: the receipt is theirs, not the owner's on file. At settlement too, days later.
    [Theory]
    [InlineData("card")]
    [InlineData("ach")]
    public async Task Receipt_GoesToTheResidentWhoPaid_NotTheOwnerOnFile(string method)
    {
        var intentId = await CreateIntentAsync(method);
        if (method == "ach") await SetStatusAsync(intentId, "processing");
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Owners.Where(o => o.PropertyId == PropertyId)
                .ExecuteUpdateAsync(u => u.SetProperty(o => o.Email, "owner-on-file@nekohoa.dev"));
        }
        try
        {
            await ConfirmAsync(intentId);
            if (method == "ach") await PostSucceededAsync(intentId);
        }
        finally
        {
            using var scope = Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Owners.Where(o => o.PropertyId == PropertyId)
                .ExecuteUpdateAsync(u => u.SetProperty(o => o.Email, "resident@nekohoa.dev"));
        }

        Assert.Equal("resident@nekohoa.dev", Assert.Single(Email.Sent).Target);
    }

    // The receipt links to the statement, so both must show the same day. The community's clock is set to
    // whichever side of the world is on another date than UTC right now.
    [Fact]
    public async Task Receipt_AndStatement_ShowTheSameDate_WhenUtcIsOnAnotherDay()
    {
        var zone = DateTime.UtcNow.Hour < 11 ? "Pacific/Pago_Pago" : "Pacific/Kiritimati";   // UTC-11 and UTC+14
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime);
        Assert.NotEqual(DateOnly.FromDateTime(DateTime.UtcNow), today);
        var intentId = await CreateIntentAsync("card");
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.CommunityArcSettings.Where(s => s.CommunityId == TestDataSeeder.SakuraCommunityId).ExecuteDeleteAsync();
            db.CommunityArcSettings.Add(new CommunityArcSettings { CommunityId = TestDataSeeder.SakuraCommunityId, TimeZoneId = zone });
            await db.SaveChangesAsync();
        }
        try
        {
            var confirmed = await ConfirmAsync(intentId);

            Assert.Contains($"Date: {today.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US"))}",
                Assert.Single(Email.Sent).Body);
            using var scope = Services.CreateScope();
            var id = Guid.Parse(confirmed.GetProperty("transactionId").GetString()!);
            Assert.Equal(today, (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .LedgerEntries.SingleAsync(e => e.TransactionId == id)).EntryDate);
        }
        finally
        {
            using var scope = Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().CommunityArcSettings
                .Where(s => s.CommunityId == TestDataSeeder.SakuraCommunityId).ExecuteDeleteAsync();
        }
    }

    // 11:30 pm on July 15 in Charlotte is already July 16 in UTC; the receipt says July 15.
    [Fact]
    public async Task Receipt_IsDatedInTheCommunitysTimeZone()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<AlertService>();
        var txn = new PaymentTransaction
        {
            Id = Guid.NewGuid(), PropertyId = PropertyId, GrossAmount = 5m, Total = 5m, IsRecurring = true,
            OwnerId = await db.Owners.Where(o => o.PropertyId == PropertyId).Select(o => o.Id).FirstAsync(),
            CreatedAt = new DateTimeOffset(2026, 7, 16, 3, 30, 0, TimeSpan.Zero),
        };
        var owner = await db.Owners.FirstAsync(o => o.Id == txn.OwnerId);
        owner.AlertEmailOptIn = true;   // never saved

        await alerts.EnqueueFailureAlertAsync(txn, "card_declined");
        var receipt = await alerts.IssueReceiptAsync(txn);

        var local = TimeZoneInfo.ConvertTime(receipt.IssuedAt, TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        var bodies = db.ChangeTracker.Entries<OutboxMessage>()
            .ToDictionary(e => e.Entity.Kind, e => e.Entity.PayloadJson);
        Assert.Contains("on Jul 15, 2026", bodies["email_alert"]);
        Assert.Contains($"Date: {local.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US"))}", bodies["receipt_email"]);
    }

    // The resident is waiting for this answer, so a backlog of other people's mail stays for the jobs.
    [Fact]
    public async Task Confirm_SendsItsOwnReceipt_AndLeavesTheBacklogAlone()
    {
        var intentId = await CreateIntentAsync("card");
        var backlog = await SeedOutboxAsync("backlog@nekohoa.dev");

        await ConfirmAsync(intentId);

        Assert.Contains("receipt for your", Assert.Single(Email.Sent).Subject);
        using var scope = Services.CreateScope();
        var row = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == backlog);
        Assert.Equal(OutboxStatus.Pending, row.Status);
    }

    // The tab closes while the mail is going out: it still counts as sent, so the webhook sends no second one.
    [Fact]
    public async Task Confirm_AbandonedWhileSending_DoesNotEmailTwice()
    {
        var intentId = await CreateIntentAsync("card");
        Email.SendDelay = TimeSpan.FromSeconds(1);
        using var tab = new CancellationTokenSource();

        var confirm = Client.PostAsJsonAsync("/api/v1/payments/one-time/confirm", new { paymentIntentId = intentId }, tab.Token);
        await WaitUntilAsync(() => Email.Started > 0);
        await tab.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => confirm);
        await WaitUntilAsync(() => Email.Sent.Count > 0);
        Email.SendDelay = TimeSpan.Zero;
        await PostSucceededAsync(intentId);

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await WaitUntilAsync(() => !db.OutboxMessages.Any(m => m.Status == OutboxStatus.Pending));
        Assert.Single(Email.Sent);
    }

    // A short database outage while the receipt is saved: the charge is recorded once, on the retry.
    [Fact]
    public async Task Confirm_TransientDatabaseFailure_RecordsThePaymentOnce()
    {
        var intentId = await CreateIntentAsync("card");
        await ExecuteSqlAsync("""
            CREATE SEQUENCE receipt_attempts;
            CREATE FUNCTION fail_first_receipt() RETURNS trigger AS $$
            BEGIN
              IF nextval('receipt_attempts') = 1 THEN RAISE EXCEPTION 'outage' USING ERRCODE = '57P03'; END IF;
              RETURN NEW;
            END $$ LANGUAGE plpgsql;
            CREATE TRIGGER fail_first_receipt BEFORE INSERT ON "Receipts" FOR EACH ROW EXECUTE FUNCTION fail_first_receipt();
            """);
        JsonElement confirmed;
        try
        {
            confirmed = await ConfirmAsync(intentId);
        }
        finally
        {
            await ExecuteSqlAsync("""
                DROP TRIGGER fail_first_receipt ON "Receipts"; DROP FUNCTION fail_first_receipt(); DROP SEQUENCE receipt_attempts;
                """);
        }

        Assert.Equal("Succeeded", confirmed.GetProperty("status").GetString());
        Assert.Single(await ReceiptRowsAsync(confirmed.GetProperty("transactionId").GetString()!));
        Assert.Single(Email.Sent);
        using var scope = Services.CreateScope();
        var id = Guid.Parse(confirmed.GetProperty("transactionId").GetString()!);
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .LedgerEntries.CountAsync(e => e.TransactionId == id));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition(), "Timed out waiting.");
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRawAsync(sql);
    }

    private async Task<Guid> SeedOutboxAsync(string target)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var message = new OutboxMessage
        {
            Id = Guid.NewGuid(), Kind = "email_alert", OwnerId = await db.Owners.Select(o => o.Id).FirstAsync(),
            PayloadJson = JsonSerializer.Serialize(new { Target = target, Subject = "other", Body = "other" }),
            CreatedAt = DateTimeOffset.UtcNow.AddHours(-1),
        };
        db.OutboxMessages.Add(message);
        await db.SaveChangesAsync();
        return message.Id;
    }
}
