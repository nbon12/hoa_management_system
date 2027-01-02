using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Notifications;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Violations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Notifications;

/// <summary>043 user story 4: turning a kind of email off from the email itself.</summary>
public partial class UnsubscribeTests(TestDatabaseFixture fixture) : ViolationsTestBase(fixture)
{
    private const string Base = "/api/v1/notifications/unsubscribe";

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.PostConfigure<AiConnectionOptions>(o => o.PublicBaseUrl = "https://api.example.com");
    }

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
        new Dictionary<string, string?> { ["DevTools:E2ECleanupEnabled"] = "true" };

    [GeneratedRegex(@"/unsubscribe#t=(\S+)")]
    private static partial Regex PageLink();

    private static string TokenIn(AlertMessage mail) => PageLink().Match(mail.Body).Groups[1].Value;

    private async Task<AlertMessage> AnnounceAsync(Setup s)
    {
        var post = Announcement();
        post["emailResidents"] = true;
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", post));
        (await s.Manager.PostAsync(Posts(s.CommunityId, $"/{id}/emails"), JsonContent.Create(new { }))).EnsureSuccessStatusCode();
        return Email.Sent.Last(m => m.Target == EmailOf(s.ResidentId));
    }

    private Task<bool?> ChoiceAsync(string userId, string type, Guid placeId) => WithDbAsync(db => db.NotificationChoices
        .Where(c => c.UserId == userId && c.Type == type && c.PlaceId == placeId).Select(c => (bool?)c.On).SingleOrDefaultAsync());

    private async Task<HttpResponseMessage> SendAsync(string path, string token) => await CreateClient().PostAsJsonAsync(Base + path, new { token });

    // US4-AS1, US4-AS3, US4-AS4 and the Independent Test
    [Fact]
    public async Task TheLinkInAnEmail_NamesTheType_AndTurnsItOff_ForThatPlaceOnly()
    {
        var s = await SetupAsync($"Willow Bend {Guid.NewGuid():N}");
        var neighbor = await ResidentOfAsync(s.CommunityId);
        var elsewhere = await CreateCommunityInAsync(s.CompanyId);
        await LinkResidentAsync(s.ResidentId, await CreatePropertyAsync(elsewhere));
        var mail = await AnnounceAsync(s);
        Assert.Contains("/app/account/notifications", mail.Body);
        var token = TokenIn(mail);
        var community = await WithDbAsync(db => db.Communities.Where(c => c.Id == s.CommunityId).Select(c => c.CommunityName).SingleAsync());

        // Opening it says what it is about, and changes nothing.
        var check = await SendAsync("/check", token);
        Assert.Equal(new UnsubscribeDto("announcements", "Announcements", community, true), await check.Content.ReadFromJsonAsync<UnsubscribeDto>());
        Assert.Null(await ChoiceAsync(s.ResidentId, "announcements", s.CommunityId));

        var off = await SendAsync("", token);
        Assert.Equal(new UnsubscribeDto("announcements", "Announcements", community, false), await off.Content.ReadFromJsonAsync<UnsubscribeDto>());
        Assert.False(await ChoiceAsync(s.ResidentId, "announcements", s.CommunityId));
        Assert.Equal(1, await WithDbAsync(db => db.NotificationChoices.CountAsync(c => c.UserId == s.ResidentId || c.UserId == neighbor.UserId)));
        Assert.False((await (await SendAsync("/check", token)).Content.ReadFromJsonAsync<UnsubscribeDto>())!.On);

        // The next one goes to the neighbor only.
        Email.Sent.Clear();
        var post = Announcement("Pool closes");
        post["emailResidents"] = true;
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", post));
        Assert.Equal([neighbor.UserId], await WithDbAsync(db => db.OutboxMessages.Where(m => m.PostId == id).Select(m => m.RecipientUserId!).ToArrayAsync()));
        Assert.Contains(LogSink.JsonLines, l => l.Contains("NotificationSettingChanged") && l.Contains(s.ResidentId));
    }

    // US4-AS2
    [Fact]
    public async Task AnAlwaysOnEmail_LinksToTheSettings_AndHasNoLinkToTurnItOff()
    {
        var s = await SetupAsync();
        await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId));

        var mail = Assert.Single(Email.Sent, m => m.Target == OwnerEmail(s.HomeId));

        Assert.Contains("/app/account/notifications", mail.Body);
        Assert.DoesNotContain("/unsubscribe", mail.Body);
        Assert.Null(mail.UnsubscribeUrl);
    }

    // US4-AS5
    [Fact]
    public async Task ALinkThatWeDidntSign_IsRefused_AndChangesNothing()
    {
        var s = await SetupAsync();
        var real = TokenIn(await AnnounceAsync(s));
        using var scope = Services.CreateScope();
        var links = scope.ServiceProvider.GetRequiredService<NotificationLinks>();
        var other = links.Create(new UnsubscribeTarget(s.ResidentId, "events", s.CommunityId));
        string[] broken =
        [
            "nothing", "a.b", "!.!", $"{real}x", $"{other.Split('.')[0]}.{real.Split('.')[1]}",   // never issued, and changed
            links.Create(new UnsubscribeTarget(s.ResidentId, "no_such_type", s.CommunityId)),
            links.Create(new UnsubscribeTarget(s.ResidentId, "events", Guid.NewGuid())),
            links.Create(new UnsubscribeTarget("nobody", "events", s.CommunityId)),
            links.Create(new UnsubscribeTarget(UnsubscribeTarget.OwnerOf(OwnerEmail(s.HomeId)), "payment_failed", Guid.NewGuid())),
        ];

        foreach (var token in broken)
        {
            await RefusedAsync(await SendAsync("/check", token), HttpStatusCode.NotFound, "UNSUBSCRIBE_LINK_INVALID");
            await RefusedAsync(await SendAsync("", token), HttpStatusCode.NotFound, "UNSUBSCRIBE_LINK_INVALID");
            await RefusedAsync(await CreateClient().PostAsync($"{Base}/one-click?t={Uri.EscapeDataString(token)}", null), HttpStatusCode.NotFound, "UNSUBSCRIBE_LINK_INVALID");
        }
        await InvalidAsync(await SendAsync("", ""), "token");
        Assert.Equal(0, await WithDbAsync(db => db.NotificationChoices.CountAsync(c => c.UserId == s.ResidentId)));
    }

    // US4-AS6
    [Fact]
    public async Task AMailAppsOwnButton_TurnsItOff_WithOneRequest()
    {
        var s = await SetupAsync();
        var mail = await AnnounceAsync(s);
        Assert.Equal($"https://api.example.com{Base}/one-click?t={TokenIn(mail)}", mail.UnsubscribeUrl);
        var path = new Uri(mail.UnsubscribeUrl!).PathAndQuery;

        // Opening the same address only leads to the page.
        using var browser = CreateClientWithoutRedirects();
        var opened = await browser.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
        Assert.EndsWith($"/unsubscribe#t={TokenIn(mail)}", opened.Headers.Location!.OriginalString);
        Assert.Null(await ChoiceAsync(s.ResidentId, "announcements", s.CommunityId));

        var res = await CreateClient().PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string> { ["List-Unsubscribe"] = "One-Click" }));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Empty(await res.Content.ReadAsStringAsync());
        Assert.False(await ChoiceAsync(s.ResidentId, "announcements", s.CommunityId));
    }

    // US4-AS4 for payment alerts, which belong to the home, and for the company
    [Fact]
    public async Task LinksForAHomeAndACompany_NameThem_AndTurnThemOff()
    {
        var s = await SetupAsync();
        var (admin, _) = await CreateCompanyAdminAsync(s.CompanyId);
        await WithDbAsync(async db => { await db.Owners.Where(o => o.PropertyId == s.HomeId).ExecuteUpdateAsync(u => u.SetProperty(o => o.AlertEmailOptIn, true).SetProperty(o => o.AlertSmsOptIn, true)); });
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HOAManagementCompany.Infrastructure.Persistence.ApplicationDbContext>();
            var txn = new Domain.Entities.PaymentTransaction
            {
                Id = Guid.NewGuid(), PropertyId = s.HomeId, OwnerId = await db.Owners.Where(o => o.PropertyId == s.HomeId).Select(o => o.Id).SingleAsync(),
                GrossAmount = 120m, Total = 120m, Status = TransactionStatus.Failed, PaymentMethod = PaymentMethod.Card, IsRecurring = true, FailureCode = "card_declined",
            };
            db.PaymentTransactions.Add(txn);
            await scope.ServiceProvider.GetRequiredService<AlertService>().EnqueueFailureAlertAsync(txn, txn.FailureCode);
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchForTransactionAsync(txn.Id);
        }

        var token = TokenIn(Assert.Single(Email.Sent, m => m.Target == OwnerEmail(s.HomeId)));
        var address = await WithDbAsync(db => db.Properties.Where(p => p.Id == s.HomeId).Select(p => p.Address).SingleAsync());
        Assert.Equal(new UnsubscribeDto("payment_failed", "Failed payments", address, false), await (await SendAsync("", token)).Content.ReadFromJsonAsync<UnsubscribeDto>());
        var owner = await WithDbAsync(db => db.Owners.SingleAsync(o => o.PropertyId == s.HomeId));
        Assert.Equal((false, true), (owner.AlertEmailOptIn, owner.AlertSmsOptIn));
        Assert.Equal(["email opt_out"], await WithDbAsync(db => db.AlertConsents.Where(c => c.Owner.PropertyId == s.HomeId).Select(c => c.Channel + " " + c.Action).ToArrayAsync()));

        // FR-011: once the home has another owner, the one before can't turn the new one's emails off.
        await WithDbAsync(async db => { await db.Owners.Where(o => o.PropertyId == s.HomeId).ExecuteUpdateAsync(u => u.SetProperty(o => o.AlertEmailOptIn, true).SetProperty(o => o.Email, "next@nekohoa.dev")); });
        await RefusedAsync(await SendAsync("/check", token), HttpStatusCode.NotFound, "UNSUBSCRIBE_LINK_INVALID");
        await RefusedAsync(await SendAsync("", token), HttpStatusCode.NotFound, "UNSUBSCRIBE_LINK_INVALID");
        Assert.True(await WithDbAsync(db => db.Owners.Where(o => o.PropertyId == s.HomeId).Select(o => o.AlertEmailOptIn).SingleAsync()));

        using var links = Services.CreateScope();
        var company = links.ServiceProvider.GetRequiredService<NotificationLinks>().Create(new UnsubscribeTarget(admin, "community_added", s.CompanyId));
        Assert.False((await (await SendAsync("", company)).Content.ReadFromJsonAsync<UnsubscribeDto>())!.On);
        Assert.False(await ChoiceAsync(admin, "community_added", s.CompanyId));
    }

    // For neko-hoa/e2e/notification-settings.spec.ts
    [Fact]
    public async Task TheEndToEndHelper_ReturnsALinkThatWorks()
    {
        var s = await SetupAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/e2e/auth-codes?contact={Uri.EscapeDataString(EmailOf(s.ResidentId))}");
        request.Headers.Add("X-Scheduler-Secret", "test-scheduler-shared-secret-placeholder");
        var link = Text(await JsonAsync(await CreateClient().SendAsync(request)), "unsubscribeLink")!;
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("/check", PageLink().Match(link).Groups[1].Value)).StatusCode);
    }

    // FR-010: a notice of a break-in has one thing to say.
    [Fact]
    public async Task ANoticeAboutTheAccount_HasNoLinksToSettings()
    {
        var s = await SetupAsync();
        Guid id;
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HOAManagementCompany.Infrastructure.Persistence.ApplicationDbContext>();
            id = scope.ServiceProvider.GetRequiredService<HOAManagementCompany.Features.Auth.AccountNotices>().QueuePasswordChanged(await db.Users.SingleAsync(u => u.Id == s.ResidentId));
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchAsync(id);
        }
        var mail = Assert.Single(Email.Sent, m => m.Target == EmailOf(s.ResidentId));
        Assert.DoesNotContain("/app/account/notifications", mail.Body);
        Assert.DoesNotContain("/unsubscribe", mail.Body);
    }
}
