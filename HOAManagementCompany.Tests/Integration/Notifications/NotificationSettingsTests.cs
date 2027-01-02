using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Architectural;
using HOAManagementCompany.Features.Board.Posts;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Notifications;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Violations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Notifications;

/// <summary>043 user stories 1 to 3: choosing which emails one gets, and every sender following it.</summary>
public class NotificationSettingsTests(TestDatabaseFixture fixture) : ViolationsTestBase(fixture)
{
    private const string Settings = "/api/v1/account/notifications";

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string type, Guid placeId, bool on) =>
        client.PutAsJsonAsync(Settings, new { type, placeId, on });

    private static async Task SetAsync(HttpClient client, string type, Guid placeId, bool on)
    {
        var res = await PutAsync(client, type, placeId, on);
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"{(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        Assert.Equal(new NotificationChoiceDto(type, placeId, on), await res.Content.ReadFromJsonAsync<NotificationChoiceDto>());
    }

    private static async Task<NotificationSettingsDto> ReadAsync(HttpClient client) => (await client.GetFromJsonAsync<NotificationSettingsDto>(Settings))!;

    private static bool IsOn(NotificationSettingsDto settings, string type, Guid placeId) =>
        settings.Groups.SelectMany(g => g.Items).Single(i => i.Type == type && i.PlaceId == placeId).On;

    private static async Task<HomeAlertsDto> HomeAsync(HttpClient client, Guid homeId) =>
        (await ReadAsync(client)).Groups.SelectMany(g => g.Homes).Single(h => h.HomeId == homeId);

    private Task<string?[]> QueuedForAsync(Guid postId) =>
        WithDbAsync(db => db.OutboxMessages.Where(m => m.PostId == postId).Select(m => m.RecipientUserId).Order().ToArrayAsync());

    private static Task<Guid> PublishAsync(Setup s, string type) => PublishAsync(s, type, type == "events" ? null : Announcement());

    private static async Task<Guid> PublishAsync(Setup s, string type, Dictionary<string, object?>? post)
    {
        post ??= new() { ["title"] = "Annual meeting", ["startsAt"] = $"{DateTime.UtcNow.Year + 1}-06-14T19:00", ["category"] = "Board", ["location"] = "Clubhouse", ["description"] = "", ["rsvpEnabled"] = true, ["publish"] = "now" };
        post["emailResidents"] = true;
        return Id(await AddAsync(s.Manager, s.CommunityId, type, post));
    }

    private Task<int> ChoicesAsync(string userId) => WithDbAsync(db => db.NotificationChoices.CountAsync(c => c.UserId == userId));

    private static string[] TypesOf(NotificationAudience audience) => NotificationCatalogue.Types
        .Where(t => t.Audience == audience && t.Id != NotificationCatalogue.PaymentFailed).Select(t => t.Id).ToArray();

    // ── User story 1 ─────────────────────────────────────────────────────────

    // US1-AS1, US1-AS2
    [Fact]
    public async Task EachPersonSeesTheTypesOfTheirRoles_AsTheCatalogueStartsThem()
    {
        var company = await CreateCompanyAsync($"Tidewater {Guid.NewGuid():N}");
        var (home, board, managed) = (await CreateCommunityInAsync(company, name: $"A Willow Bend {Guid.NewGuid():N}"), await CreateCommunityInAsync(company), await CreateCommunityInAsync(company));
        var (client, userId, homeId) = await ResidentOfAsync(home);
        await WithDbAsync(async db =>
        {
            db.CommunityMemberships.Add(new() { Id = Guid.NewGuid(), UserId = userId, CommunityId = board, Role = CommunityRole.BoardMember, StartDate = new(2026, 1, 1) });
            db.CommunityMemberships.Add(new() { Id = Guid.NewGuid(), UserId = userId, CommunityId = managed, Role = CommunityRole.CommunityManager, StartDate = new(2026, 1, 1) });
            db.CompanyAdministratorGrants.Add(new() { Id = Guid.NewGuid(), CompanyId = company, UserId = userId, Source = CompanyGrantSource.Setup });
            await db.SaveChangesAsync();
        });

        var settings = await ReadAsync(client);

        Assert.Equal(EmailOf(userId), settings.Email);
        Assert.Equal([("resident", home), ("board", board), ("manager", managed), ("company", company)], settings.Groups.Select(g => (g.Audience, g.PlaceId)));
        Assert.Equal(TypesOf(NotificationAudience.Resident), settings.Groups[0].Items.Select(i => i.Type));
        Assert.Equal(TypesOf(NotificationAudience.Board), settings.Groups[1].Items.Select(i => i.Type));
        Assert.Equal(TypesOf(NotificationAudience.Manager), settings.Groups[2].Items.Select(i => i.Type));
        Assert.Equal(TypesOf(NotificationAudience.Company), settings.Groups[3].Items.Select(i => i.Type));
        Assert.StartsWith("A Willow Bend", settings.Groups[0].Place);
        Assert.StartsWith("Tidewater", settings.Groups[3].Place);
        Assert.All(settings.Groups.SelectMany(g => g.Items), i => Assert.Equal(NotificationCatalogue.Find(i.Type)!.StartsOn, i.On));
        var alerts = Assert.Single(settings.Groups[0].Homes);
        Assert.Equal((homeId, OwnerEmail(homeId), false, false, null), (alerts.HomeId, alerts.OwnerEmail, alerts.EmailOn, alerts.TextOn, alerts.Phone));
        Assert.Equal(NotificationCatalogue.AlwaysOn.Count, settings.AlwaysOn.Count);

        // Somebody who only manages sees nothing about homes or the board.
        var (_, email) = await CreateManagerAsync(managed);
        var manager = await ReadAsync(await ClientForAsync(email));
        Assert.Equal([("manager", managed)], manager.Groups.Select(g => (g.Audience, g.PlaceId)));
        Assert.Equal(["Sign-in, passwords and invitations"], manager.AlwaysOn.Select(a => a.Label));
    }

    // US1-AS3, US1-AS4, US1-AS5, US2-AS5 and the Independent Tests of US1
    [Theory]
    [InlineData("announcements")]
    [InlineData("events")]
    public async Task TurningPostsOff_StopsThemAtTheOutbox_ForThisPersonOnly_UntilTheyAreOnAgain(string type)
    {
        var s = await SetupAsync();
        var neighbor = await ResidentOfAsync(s.CommunityId);

        await SetAsync(s.Resident, type, s.CommunityId, false);

        Assert.False(IsOn(await ReadAsync(s.Resident), type, s.CommunityId));
        Assert.True(IsOn(await ReadAsync(neighbor.Client), type, s.CommunityId));
        Assert.Equal([neighbor.UserId], await QueuedForAsync(await PublishAsync(s, type)));
        var other = type == "events" ? "announcements" : "events";
        Assert.Equal(new[] { s.ResidentId, neighbor.UserId }.Order(), await QueuedForAsync(await PublishAsync(s, other)));

        await SetAsync(s.Resident, type, s.CommunityId, true);
        Assert.True(IsOn(await ReadAsync(s.Resident), type, s.CommunityId));
        Assert.Equal(new[] { s.ResidentId, neighbor.UserId }.Order(), await QueuedForAsync(await PublishAsync(s, type)));
    }

    // US1-AS4 for Community Managers
    [Fact]
    public async Task AManagerWhoTurnedRepliesOff_GetsNone_AndTheOtherManagerDoes()
    {
        var s = await SetupAsync();
        var (second, _) = await CreateManagerAsync(s.CommunityId);
        var violation = Id(await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId)));
        await SetAsync(s.Manager, "violation_replies", s.CommunityId, false);

        var res = await s.Resident.PostAsync(Mine($"/{violation}/replies"), Form(new() { ["id"] = Guid.NewGuid().ToString(), ["message"] = "Done.", ["fixed"] = "true" }));

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        Assert.Equal([second], await WithDbAsync(db => db.OutboxMessages
            .Where(m => m.Kind == "violation_replied" && (m.RecipientUserId == s.ManagerId || m.RecipientUserId == second)).Select(m => m.RecipientUserId!).ToArrayAsync()));
    }

    // US1-AS4 for Company Administrators
    [Fact]
    public async Task AnAdministratorWhoTurnedAddedCommunitiesOff_GetsNone_AndTheOtherDoes()
    {
        var s = await SetupAsync();
        var (off, email) = await CreateCompanyAdminAsync(s.CompanyId);
        var (on, _) = await CreateCompanyAdminAsync(s.CompanyId);
        await SetAsync(await ClientForAsync(email), "community_added", s.CompanyId, false);

        var res = await s.Manager.PostAsJsonAsync("/api/v1/communities", new { legalName = $"Keystone {Guid.NewGuid():N}", communityName = $"Keystone {Guid.NewGuid():N}", county = "Wake", formationDate = "2004-06-03", managementStartDate = "2026-01-01" });

        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        Assert.Equal([on], await WithDbAsync(db => db.OutboxMessages
            .Where(m => m.Kind == CompanyEmailKinds.CommunityAdded && (m.RecipientUserId == off || m.RecipientUserId == on)).Select(m => m.RecipientUserId!).ToArrayAsync()));
    }

    // US1-AS7: turned off while the email waits
    [Fact]
    public async Task AnEmailThatWaits_IsDropped_WhenItsTypeIsTurnedOff()
    {
        var s = await SetupAsync();
        var neighbor = await ResidentOfAsync(s.CommunityId);
        var post = await PublishAsync(s, "announcements");
        Assert.Equal(2, (await QueuedForAsync(post)).Length);

        await SetAsync(s.Resident, "announcements", s.CommunityId, false);
        (await s.Manager.PostAsync(Posts(s.CommunityId, $"/{post}/emails"), JsonContent.Create(new { }))).EnsureSuccessStatusCode();

        Assert.DoesNotContain(Email.Sent, m => m.Target == EmailOf(s.ResidentId));
        Assert.Single(Email.Sent, m => m.Target == EmailOf(neighbor.UserId));
        Assert.Equal([neighbor.UserId], await QueuedForAsync(post));
    }

    // US1-AS7, after the post was edited while its emails waited
    [Fact]
    public async Task AnEditedPost_KeepsItsEmailsOptional()
    {
        var s = await SetupAsync();
        var post = await PublishAsync(s, "announcements");
        var edited = Announcement("Pool opens Sunday", version: 1);
        edited["emailResidents"] = true;
        (await PutAsync(s.Manager, s.CommunityId, "announcements", post, edited)).EnsureSuccessStatusCode();

        await SetAsync(s.Resident, "announcements", s.CommunityId, false);
        (await s.Manager.PostAsync(Posts(s.CommunityId, $"/{post}/emails"), JsonContent.Create(new { }))).EnsureSuccessStatusCode();

        Assert.DoesNotContain(Email.Sent, m => m.Target == EmailOf(s.ResidentId));
        Assert.Empty(await QueuedForAsync(post));
    }

    // FR-007: an edit at the moment an email is dropped
    [Fact]
    public async Task EditingAPost_WhileOneOfItsEmailsIsDropped_StillSaves()
    {
        var s = await SetupAsync();
        var neighbor = await ResidentOfAsync(s.CommunityId);
        var post = await PublishAsync(s, "announcements");
        var edited = Announcement("Pool opens Sunday", version: 1);
        edited["emailResidents"] = true;

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HOAManagementCompany.Infrastructure.Persistence.ApplicationDbContext>();
        var editing = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.OutboxMessages.Where(m => m.PostId == post && m.RecipientUserId == s.ResidentId).ExecuteDeleteAsync();
            var edit = PutAsync(s.Manager, s.CommunityId, "announcements", post, edited);
            await Task.Delay(1500);   // The edit has read the emails by now, or waits for this one.
            await tx.CommitAsync();
            return edit;
        });

        Assert.Equal(HttpStatusCode.OK, (await editing).StatusCode);
        var left = await WithDbAsync(d => d.OutboxMessages.SingleAsync(m => m.PostId == post));
        Assert.Equal(neighbor.UserId, left.RecipientUserId);
        Assert.Contains("Pool opens Sunday", left.PayloadJson);
    }

    // US1-AS10
    [Fact]
    public async Task SomebodyWithoutOptionalEmails_SeesOnlyWhatIsAlwaysOn()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (_, email) = await CreateStaffAsync(community, CommunityRole.Accountant);

        var settings = await ReadAsync(await ClientForAsync(email));

        Assert.Empty(settings.Groups);
        Assert.Equal(["Sign-in, passwords and invitations"], settings.AlwaysOn.Select(a => a.Label));
    }

    // Edge case: a retired home
    [Fact]
    public async Task ARetiredHome_GetsNoNews_AndKeepsItsPaymentAlerts()
    {
        var s = await SetupAsync();
        await WithDbAsync(async db => { await db.Properties.Where(p => p.Id == s.HomeId).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired)); });

        var group = Assert.Single((await ReadAsync(s.Resident)).Groups);

        Assert.Empty(group.Items);
        Assert.Equal(s.HomeId, Assert.Single(group.Homes).HomeId);
    }

    // FR-001: nothing goes through the outbox without a place in the catalogue.
    [Fact]
    public void EveryKindOfOutboxEmail_IsInTheCatalogueOnce()
    {
        string[] kinds =
        [
            .. new[] { typeof(PostMailKinds), typeof(ArcEmailKinds), typeof(CompanyEmailKinds) }.SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
                .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!),
            .. Enum.GetNames<ViolationEventKind>().Select(k => $"violation_{k.ToLowerInvariant()}"),
            "sms_alert", "email_alert", "variable_notice_sms", "variable_notice_email", AlertService.ReceiptEmailKind, OutboxDispatcher.AccountNotice,
        ];
        var listed = NotificationCatalogue.Types.SelectMany(t => t.Kinds).Concat(NotificationCatalogue.AlwaysOn.SelectMany(a => a.Kinds)).ToArray();
        Assert.Equal(kinds.Order(), listed.Order());
    }

    // ── User story 2 ─────────────────────────────────────────────────────────

    // US2-AS1
    [Fact]
    public async Task AnAlwaysOnType_CantBeTurnedOff_AndStillGoesOut()
    {
        var s = await SetupAsync();

        await RefusedAsync(await PutAsync(s.Resident, "violation_recorded", s.CommunityId, false), HttpStatusCode.Conflict, "NOTIFICATION_ALWAYS_ON");
        await RefusedAsync(await PutAsync(s.Resident, ArcEmailKinds.OwnerDenied, s.CommunityId, false), HttpStatusCode.Conflict, "NOTIFICATION_ALWAYS_ON");

        Assert.Equal(0, await ChoicesAsync(s.ResidentId));
        await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId));
        Assert.Single(Email.Sent, m => m.Target == OwnerEmail(s.HomeId));
    }

    // US2-AS2
    [Fact]
    public async Task APlaceWithoutTheRole_IsRefused_AndNothingIsStored()
    {
        var s = await SetupAsync();
        var elsewhere = await ResidentOfAsync(await CreateCommunityInAsync(s.CompanyId));
        var theirs = (await WithDbAsync(db => db.Properties.Where(p => p.Id == elsewhere.HomeId).Select(p => p.CommunityId).SingleAsync()));

        foreach (var (type, place) in new[]
        {
            ("announcements", theirs), ("announcements", Guid.NewGuid()),           // another community, and none
            ("review_ended", s.CommunityId), ("violation_replies", s.CommunityId),  // the right community, another role
            ("community_added", s.CompanyId), ("payment_failed", elsewhere.HomeId), ("payment_failed", s.CommunityId),
        })
            await RefusedAsync(await PutAsync(s.Resident, type, place, false), HttpStatusCode.Forbidden, "FORBIDDEN");

        Assert.Equal(0, await ChoicesAsync(s.ResidentId));
        var texts = await s.Resident.PutAsJsonAsync($"/api/v1/payments/alert-preferences?homeId={elsewhere.HomeId}", new { smsOptIn = true, alertPhone = "+19195550100" });
        await RefusedAsync(texts, HttpStatusCode.Forbidden, "FORBIDDEN");
        Assert.False((await HomeAsync(elsewhere.Client, elsewhere.HomeId)).TextOn);
    }

    // US2-AS3
    [Fact]
    public async Task AnEndedRole_IsGoneFromThePage_AndItsChangeIsRefused()
    {
        var s = await SetupAsync();
        await WithDbAsync(async db =>
        {
            var ended = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2);
            await db.CommunityMemberships.Where(m => m.UserId == s.ManagerId).ExecuteUpdateAsync(u => u.SetProperty(m => m.EndDate, ended));
            await db.UserProperties.Where(up => up.UserId == s.ResidentId).ExecuteDeleteAsync();
        });

        Assert.Empty((await ReadAsync(s.Manager)).Groups);
        Assert.Empty((await ReadAsync(s.Resident)).Groups);
        await RefusedAsync(await PutAsync(s.Manager, "violation_replies", s.CommunityId, false), HttpStatusCode.Forbidden, "FORBIDDEN");
        await RefusedAsync(await PutAsync(s.Resident, "announcements", s.CommunityId, false), HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    // US2-AS4
    [Fact]
    public async Task WithoutASession_ItIsRefused()
    {
        using var anyone = CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anyone.GetAsync(Settings)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PutAsync(anyone, "announcements", Guid.NewGuid(), false)).StatusCode);
    }

    // US2-AS6, and a request that isn't complete
    [Fact]
    public async Task AnUnknownType_OrAMissingField_IsRefused()
    {
        var s = await SetupAsync();
        await RefusedAsync(await PutAsync(s.Resident, "carrier_pigeon", s.CommunityId, false), HttpStatusCode.NotFound, "NOTIFICATION_UNKNOWN");
        await InvalidAsync(await s.Resident.PutAsJsonAsync(Settings, new { type = "" }), "type", "placeId", "on");
        Assert.Equal(0, await ChoicesAsync(s.ResidentId));
    }

    // US2-AS7
    [Fact]
    public async Task AChange_IsLogged_WithoutAnAddress()
    {
        var s = await SetupAsync();
        await SetAsync(s.Resident, "announcements", s.CommunityId, false);
        await SetAsync(s.Resident, "payment_failed", s.HomeId, true);
        (await s.Resident.PutAsJsonAsync($"/api/v1/payments/alert-preferences?homeId={s.HomeId}", new { smsOptIn = true, emailOptIn = false, alertPhone = "+19195550166" })).EnsureSuccessStatusCode();

        var lines = LogSink.JsonLines.Where(l => l.Contains("NotificationSettingChanged") && l.Contains(s.ResidentId)).Select(l => JsonDocument.Parse(l).RootElement).ToArray();

        Assert.Equal([("announcements", s.CommunityId.ToString(), true, false), ("payment_failed", s.HomeId.ToString(), false, true),
                ("payment_failed_text", s.HomeId.ToString(), false, true), ("payment_failed", s.HomeId.ToString(), true, false)],
            lines.Select(l => (Text(l, "Type")!, Text(l, "PlaceId")!, l.GetProperty("Old").GetBoolean(), l.GetProperty("New").GetBoolean())));
        Assert.All(lines, l => Assert.Equal((s.ResidentId, TimeSpan.Zero), (Text(l, "ActorId"), l.GetProperty("UtcNow").GetDateTimeOffset().Offset)));
        Assert.All(lines, l => Assert.DoesNotContain("@nekohoa.dev", l.GetRawText()));
        Assert.All(lines, l => Assert.DoesNotContain("5550166", l.GetRawText()));
    }

    // ── User story 3 ─────────────────────────────────────────────────────────

    private Task SetOwnerAsync(Guid homeId, bool email, bool text, string? phone) => WithDbAsync(async db =>
    {
        var owner = await db.Owners.SingleAsync(o => o.PropertyId == homeId);
        (owner.AlertEmailOptIn, owner.AlertSmsOptIn, owner.AlertPhone) = (email, text, phone);
        await db.SaveChangesAsync();
    });

    private async Task<string[]> FailAPaymentAsync(Guid homeId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HOAManagementCompany.Infrastructure.Persistence.ApplicationDbContext>();
        var txn = new PaymentTransaction
        {
            Id = Guid.NewGuid(), PropertyId = homeId, OwnerId = await db.Owners.Where(o => o.PropertyId == homeId).Select(o => o.Id).SingleAsync(),
            GrossAmount = 120m, Total = 120m, Status = TransactionStatus.Failed, PaymentMethod = PaymentMethod.Card, IsRecurring = true, FailureCode = "card_declined",
        };
        db.PaymentTransactions.Add(txn);
        await scope.ServiceProvider.GetRequiredService<AlertService>().EnqueueFailureAlertAsync(txn, txn.FailureCode);
        await db.SaveChangesAsync();
        return await db.OutboxMessages.Where(m => m.TransactionId == txn.Id).Select(m => m.Kind).Order().ToArrayAsync();
    }

    private Task<string[]> ConsentsAsync(Guid homeId) => WithDbAsync(db => db.AlertConsents.Where(c => c.Owner.PropertyId == homeId)
        .OrderBy(c => c.OccurredAt).Select(c => c.Channel + " " + c.Action).ToArrayAsync());

    // US3-AS1 and the Independent Test
    [Theory]
    [InlineData(true, false, null)]
    [InlineData(false, true, "+19195550123")]
    [InlineData(true, true, "+19195550123")]
    [InlineData(false, false, null)]
    public async Task ExistingPaymentAlertChoices_AreShown_AndStillFollowed(bool email, bool text, string? phone)
    {
        var s = await SetupAsync();
        await SetOwnerAsync(s.HomeId, email, text, phone);

        var home = await HomeAsync(s.Resident, s.HomeId);

        Assert.Equal((email, text, phone), (home.EmailOn, home.TextOn, home.Phone));
        string[] expected = [.. email ? ["email_alert"] : Array.Empty<string>(), .. text ? ["sms_alert"] : Array.Empty<string>()];
        Assert.Equal(expected, await FailAPaymentAsync(s.HomeId));
        Assert.Empty(await ConsentsAsync(s.HomeId));   // looking changes nothing
    }

    // US3-AS2, US3-AS3
    [Fact]
    public async Task FailedPaymentEmails_FollowTheSwitchOfTheirHome_WithTheConsentRecorded()
    {
        var s = await SetupAsync();
        var second = await CreatePropertyAsync(s.CommunityId);
        await LinkResidentAsync(s.ResidentId, second);
        await SetOwnerAsync(s.HomeId, false, true, "+19195550123");

        await SetAsync(s.Resident, "payment_failed", second, true);
        Assert.Equal((false, true), ((await HomeAsync(s.Resident, s.HomeId)).EmailOn, (await HomeAsync(s.Resident, second)).EmailOn));
        Assert.Equal(["email_alert"], await FailAPaymentAsync(second));
        Assert.Equal(["sms_alert"], await FailAPaymentAsync(s.HomeId));

        await SetAsync(s.Resident, "payment_failed", second, false);
        Assert.Empty(await FailAPaymentAsync(second));
        Assert.Equal(["email opt_in", "email opt_out"], await ConsentsAsync(second));
        var first = await HomeAsync(s.Resident, s.HomeId);
        Assert.Equal((false, true, "+19195550123"), (first.EmailOn, first.TextOn, first.Phone));
        Assert.Empty(await ConsentsAsync(s.HomeId));
    }

    // FR-007 for payment alerts
    [Fact]
    public async Task AFailedPaymentEmailThatWaits_IsDropped_WhenItIsTurnedOff()
    {
        var s = await SetupAsync();
        await SetAsync(s.Resident, "payment_failed", s.HomeId, true);
        Assert.Equal(["email_alert"], await FailAPaymentAsync(s.HomeId));
        await SetAsync(s.Resident, "payment_failed", s.HomeId, false);

        var txn = await WithDbAsync(db => db.PaymentTransactions.Where(t => t.PropertyId == s.HomeId).Select(t => t.Id).SingleAsync());
        using (var scope = Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchForTransactionAsync(txn);

        Assert.DoesNotContain(Email.Sent, m => m.Target == OwnerEmail(s.HomeId));
        Assert.False(await WithDbAsync(db => db.OutboxMessages.AnyAsync(m => m.TransactionId == txn)));
    }

    // US3-AS3, US3-AS4: texts, for a home that isn't the selected one
    [Fact]
    public async Task Texts_AreTurnedOnPerHome_WithANumberAndConsent()
    {
        var s = await SetupAsync();
        var second = await CreatePropertyAsync(s.CommunityId);
        await LinkResidentAsync(s.ResidentId, second);
        var url = $"/api/v1/payments/alert-preferences?homeId={second}";

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await s.Resident.PutAsJsonAsync(url, new { smsOptIn = true })).StatusCode);
        await InvalidAsync(await s.Resident.PutAsJsonAsync(url, new { smsOptIn = true, alertPhone = "919 555 1234" }), "alertPhone");
        Assert.False((await HomeAsync(s.Resident, second)).TextOn);
        foreach (var wrong in new[] { "", "abc" })   // not the selected home instead
            await InvalidAsync(await s.Resident.PutAsJsonAsync($"/api/v1/payments/alert-preferences?homeId={wrong}", new { smsOptIn = true, alertPhone = "+19195550144" }), "homeId");
        Assert.False((await HomeAsync(s.Resident, s.HomeId)).TextOn);

        (await s.Resident.PutAsJsonAsync(url, new { smsOptIn = true, alertPhone = "+19195550144" })).EnsureSuccessStatusCode();

        var home = await HomeAsync(s.Resident, second);
        Assert.Equal((true, "+19195550144", false), (home.TextOn, home.Phone, home.EmailOn));
        Assert.Equal(["sms opt_in"], await ConsentsAsync(second));
        Assert.False((await HomeAsync(s.Resident, s.HomeId)).TextOn);
    }
}
