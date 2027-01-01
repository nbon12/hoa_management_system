using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Webhooks;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using PaymentMethod = HOAManagementCompany.Domain.Enums.PaymentMethod;

namespace HOAManagementCompany.Tests.Integration.Payments;

/// <summary>US3 scenarios 7 and 8 (FR-031): a STOP reply turns SMS alerts off and is recorded as consent proof.</summary>
public class SmsStopTests(TestDatabaseFixture fixture) : AlertTestBase(fixture)
{
    private const string Phone = "+19195550277";
    private const string AuthToken = "test-twilio-token";
    private const string PublicUrl = "https://api.example.com/api/v1/payments/webhooks/twilio/sms";
    private static readonly Guid PropertyId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
    [
        .. base.ExtraConfiguration(),
        new("Twilio:AccountSid", "AC_test"),
        new("Twilio:FromNumber", "+15005550006"),
        new("Twilio:AuthToken", AuthToken),
        new("Twilio:InboundSmsUrl", PublicUrl),
    ];

    private async Task<T> WithDbAsync<T>(Func<ApplicationDbContext, Task<T>> work)
    {
        using var scope = Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private Task<Guid> OptInAsync() => WithDbAsync(async db =>
    {
        await db.OutboxMessages.ExecuteDeleteAsync();
        var owner = await db.Owners.FirstAsync(o => o.PropertyId == PropertyId);
        await db.AlertConsents.Where(c => c.OwnerId == owner.Id).ExecuteDeleteAsync();
        owner.AlertSmsOptIn = true;
        owner.AlertPhone = Phone;
        await db.SaveChangesAsync();
        return owner.Id;
    });

    /// <summary>Signs as Twilio does: HMAC-SHA1 over the URL and the sorted form fields.</summary>
    private static string Sign(Dictionary<string, string> form, string token = AuthToken)
    {
        var signed = PublicUrl + string.Concat(form.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + f.Value));
        return Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(signed)));
    }

    private Task<HttpResponseMessage> ReplyAsync(string body, string? signature = null)
    {
        var form = new Dictionary<string, string> { ["From"] = Phone, ["Body"] = body, ["MessageSid"] = "SM1" };
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhooks/twilio/sms")
        {
            Content = new FormUrlEncodedContent(form),
        };
        req.Headers.Add("X-Twilio-Signature", signature ?? Sign(form));
        return Client.SendAsync(req);
    }

    private Task<(bool OptedIn, List<AlertConsent> Consents)> StateAsync(Guid ownerId) => WithDbAsync(async db => (
        (await db.Owners.AsNoTracking().SingleAsync(o => o.Id == ownerId)).AlertSmsOptIn,
        await db.AlertConsents.AsNoTracking().Where(c => c.OwnerId == ownerId).ToListAsync()));

    /// <summary>A recurring payment fails, and the outbox is sent.</summary>
    private async Task FailRecurringPaymentAsync(Guid ownerId, Func<Task>? beforeSending = null)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var txn = new PaymentTransaction
        {
            Id = Guid.NewGuid(), PropertyId = PropertyId, OwnerId = ownerId, StripePaymentIntentId = $"pi_{Guid.NewGuid():N}",
            GrossAmount = 20m, Total = 20m, Status = TransactionStatus.Pending, PaymentMethod = PaymentMethod.Card, IsRecurring = true,
        };
        db.PaymentTransactions.Add(txn);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<WebhookProcessor>().FailAsync(txn, "card_declined", "declined");
        if (beforeSending is not null) await beforeSending();
        await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchPendingAsync();
    }

    [Theory]
    [InlineData("STOP")]
    [InlineData(" stop ")]
    [InlineData("Unsubscribe")]
    public async Task StopReply_TurnsSmsOff_RecordsConsent_AndSendsNoMoreTexts(string reply)
    {
        var ownerId = await OptInAsync();

        var res = await ReplyAsync(reply);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("<Response/>", await res.Content.ReadAsStringAsync());

        var (optedIn, consents) = await StateAsync(ownerId);
        Assert.False(optedIn);
        var consent = Assert.Single(consents);
        Assert.Equal(("sms", "opt_out"), (consent.Channel, consent.Action));
        Assert.Contains(reply.Trim(), consent.ConsentText);

        await AuthenticateAsync();
        var prefs = await Client.GetFromJsonAsync<JsonElement>("/api/v1/payments/alert-preferences");
        Assert.False(prefs.GetProperty("smsOptIn").GetBoolean());

        await FailRecurringPaymentAsync(ownerId);
        Assert.Empty(Sms.Sent);
    }

    [Fact]
    public async Task TextQueuedBeforeTheStop_IsNotSent()
    {
        var ownerId = await OptInAsync();

        await FailRecurringPaymentAsync(ownerId, beforeSending: () => ReplyAsync("STOP"));

        Assert.Empty(Sms.Sent);
        var queued = await WithDbAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Kind == "sms_alert"));
        Assert.Equal(OutboxStatus.Failed, queued.Status);
    }

    [Fact]
    public async Task ReplyWithoutASignature_IsRefused()
    {
        var res = await Client.PostAsync("/api/v1/payments/webhooks/twilio/sms",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["From"] = Phone, ["Body"] = "STOP" }));
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task RefusedSend_BecauseTheyRepliedStop_TurnsSmsOff_AndRecordsConsent()
    {
        var ownerId = await OptInAsync();
        Sms.RecipientOptedOut = true;

        await FailRecurringPaymentAsync(ownerId);

        var (optedIn, consents) = await StateAsync(ownerId);
        Assert.False(optedIn);
        Assert.Equal("opt_out", Assert.Single(consents).Action);
    }

    [Fact]
    public async Task StopWithAWrongSignature_IsRefused_AndChangesNothing()
    {
        var ownerId = await OptInAsync();
        var form = new Dictionary<string, string> { ["From"] = Phone, ["Body"] = "STOP", ["MessageSid"] = "SM1" };

        var res = await ReplyAsync("STOP", Sign(form, token: "someone-else"));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        var (optedIn, consents) = await StateAsync(ownerId);
        Assert.True(optedIn);
        Assert.Empty(consents);
    }

    [Fact]
    public async Task PageLoadedBeforeTheStop_SavingEmail_LeavesSmsOff()
    {
        var ownerId = await OptInAsync();
        Assert.Equal(HttpStatusCode.OK, (await ReplyAsync("STOP")).StatusCode);

        await AuthenticateAsync();
        // What the page sends when only the email box changed.
        var res = await Client.PutAsJsonAsync("/api/v1/payments/alert-preferences", new { emailOptIn = true, alertPhone = Phone });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var saved = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(saved.GetProperty("smsOptIn").GetBoolean());
        Assert.True(saved.GetProperty("emailOptIn").GetBoolean());
        var (optedIn, consents) = await StateAsync(ownerId);
        Assert.False(optedIn);
        Assert.DoesNotContain(consents, c => c is { Channel: "sms", Action: "opt_in" });
    }

    // The outbox sends inside a transaction that is retried after a lost connection.
    [Fact]
    public async Task OptOut_RolledBackAndRunAgain_TurnsSmsOffWithOneConsent()
    {
        var ownerId = await OptInAsync();
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var optOuts = scope.ServiceProvider.GetRequiredService<SmsOptOutService>();
            var commit = false;
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                for (; ; commit = true)
                {
                    await using var tx = await db.Database.BeginTransactionAsync();
                    Assert.Equal(1, await optOuts.OptOutAsync(Phone, "Replied STOP."));
                    await db.SaveChangesAsync();
                    if (!commit) { await tx.RollbackAsync(); continue; }
                    await tx.CommitAsync();
                    return;
                }
            });
        }

        var (optedIn, consents) = await StateAsync(ownerId);
        Assert.False(optedIn);
        Assert.Single(consents);
    }

    [Theory]
    [InlineData("Thanks!")]
    [InlineData("please don't stop")]
    public async Task OtherReply_IsAcknowledged_AndChangesNothing(string reply)
    {
        var ownerId = await OptInAsync();

        Assert.Equal(HttpStatusCode.OK, (await ReplyAsync(reply)).StatusCode);

        var (optedIn, consents) = await StateAsync(ownerId);
        Assert.True(optedIn);
        Assert.Empty(consents);
    }
}

/// <summary>Inbound SMS ships switched off: with no Twilio settings the endpoint isn't there.</summary>
public class SmsStopDisabledTests(TestDatabaseFixture fixture) : AlertTestBase(fixture)
{
    [Fact]
    public async Task WithoutSettings_TheEndpointAnswers404()
    {
        var res = await Client.PostAsync("/api/v1/payments/webhooks/twilio/sms",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["From"] = "+19195550277", ["Body"] = "STOP" }));
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}
