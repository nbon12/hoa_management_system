using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Posts;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Posts;

/// <summary>040 user story 3: emailing residents about a post.</summary>
public class PostMailTests(TestDatabaseFixture fixture) : PostsTestBase(fixture)
{
    private readonly Opinions _opinions = new();

    /// <summary>Stands in for M09's setting.</summary>
    private sealed class Opinions : IPostMailPreferences
    {
        public string? NotThem { get; set; }
        public IQueryable<ApplicationUser> WhoWant(IQueryable<ApplicationUser> residents, Guid communityId, string kind) =>
            residents.Where(u => u.Id != NotThem);
    }

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.RemoveAll<IPostMailPreferences>();
        services.AddSingleton<IPostMailPreferences>(_opinions);
    }

    private static Dictionary<string, object?> WithEmail(Dictionary<string, object?> post)
    {
        post["emailResidents"] = true;
        return post;
    }

    private static async Task<JsonElement> SendAsync(HttpClient editor, Guid communityId, Guid postId)
    {
        var res = await editor.PostAsync(Posts(communityId, $"/{postId}/emails"), JsonContent.Create(new { }));
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"{(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        return await JsonAsync(res);
    }

    private static (int Total, int Sent, int Failed, int Remaining) Progress(JsonElement p) =>
        (p.GetProperty("total").GetInt32(), p.GetProperty("sent").GetInt32(), p.GetProperty("failed").GetInt32(), p.GetProperty("remaining").GetInt32());

    private async Task<HttpResponseMessage> RunJobAsync(string? secret = "test-scheduler-shared-secret-placeholder")
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/community/jobs/send-posts");
        if (secret is not null) req.Headers.Add("X-Scheduler-Secret", secret);
        return await CreateClient().SendAsync(req);
    }

    /// <summary>Other tests share the database, so look only at mail to these people.</summary>
    private string[] SentTo(params string[] userIds) =>
        Email.Sent.Select(m => m.Target).Where(t => userIds.Any(id => EmailOf(id) == t)).Order().ToArray();

    private Task<int> QueuedAsync(Guid postId) => WithDbAsync(db => db.OutboxMessages.CountAsync(m => m.PostId == postId));

    // US3-AS1 (the number), US3-AS2, SC-004
    [Fact]
    public async Task PublishingWithTheEmail_SendsEachResidentOne_AndNobodyElse()
    {
        var s = await SetupAsync($"Willow Bend {Guid.NewGuid():N}");
        var second = await ResidentOfAsync(s.CommunityId);
        await LinkResidentAsync(s.ResidentId, second.HomeId);   // two homes, one email
        var elsewhere = await ResidentOfAsync(await CreateCommunityInAsync(s.CompanyId));
        var retired = await ResidentOfAsync(s.CommunityId);
        await WithDbAsync(async db => await db.Properties.Where(p => p.Id == retired.HomeId).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired)));
        var options = await GetJsonAsync(s.Manager, Posts(s.CommunityId, "/options"));
        Assert.Equal((2, 2), (options.GetProperty("announcementRecipients").GetInt32(), options.GetProperty("eventRecipients").GetInt32()));

        var body = WithEmail(Announcement());
        body["id"] = Guid.NewGuid();
        var added = await AddAsync(s.Manager, s.CommunityId, "announcements", body);
        Assert.Equal(2, added.GetProperty("emailedCount").GetInt32());
        Assert.Empty(SentTo(s.ResidentId, second.UserId));   // the editor isn't kept waiting
        Assert.Equal((2, 2, 0, 0), Progress(await SendAsync(s.Manager, s.CommunityId, Id(added))));

        Assert.Equal(new[] { EmailOf(s.ResidentId), EmailOf(second.UserId) }.Order(), SentTo(s.ResidentId, second.UserId, elsewhere.UserId, retired.UserId, s.ManagerId));
        var mail = Email.Sent.First(m => m.Target == EmailOf(s.ResidentId));
        var community = await WithDbAsync(db => db.Communities.Where(c => c.Id == s.CommunityId).Select(c => c.CommunityName).SingleAsync());
        Assert.Equal($"{community}: Pool opens Saturday", mail.Subject);
        Assert.Contains("The pool opens at 9:00 AM.", mail.Body);
        Assert.Contains("/app/community/announcements", mail.Body);

        // The same request again, a later change, another turn of sending and the job: no second email.
        await AddAsync(s.Manager, s.CommunityId, "announcements", body);
        (await PutAsync(s.Manager, s.CommunityId, "announcements", Id(added), WithEmail(Announcement("Pool opens Sunday", version: 1)))).EnsureSuccessStatusCode();
        await SendAsync(s.Manager, s.CommunityId, Id(added));
        (await RunJobAsync()).EnsureSuccessStatusCode();
        Assert.Equal(2, SentTo(s.ResidentId, second.UserId).Length);
    }

    [Fact]
    public async Task AnEventsEmail_SaysWhenAndWhere_InCommunityTime()
    {
        var s = await SetupAsync();
        var year = Clock.UtcNow.Year + 1;

        var added = await AddAsync(s.Board, s.CommunityId, "events", WithEmail(Event(startsAt: $"{year}-01-14T19:00")));
        await SendAsync(s.Board, s.CommunityId, Id(added));

        var mail = Assert.Single(Email.Sent, m => m.Target == EmailOf(s.ResidentId));
        Assert.Contains($"When: Jan 14, {year}, 7:00 PM EST", mail.Body);
        Assert.Contains("Where: Clubhouse", mail.Body);
        Assert.Contains("We vote on the budget.", mail.Body);
        Assert.Contains("Are you coming? Answer on the calendar: ", mail.Body);
        Assert.Contains("/app/community/calendar", mail.Body);
    }

    [Fact]
    public async Task WithoutTheBoxTicked_NobodyIsEmailed()
    {
        var s = await SetupAsync();

        var added = await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement());

        Assert.Equal(JsonValueKind.Null, added.GetProperty("emailedCount").ValueKind);
        Assert.Equal((0, 0, 0, 0), Progress(await SendAsync(s.Manager, s.CommunityId, Id(added))));
    }

    // US3-AS3
    [Theory]
    [InlineData("announcements")]
    [InlineData("events")]
    public async Task AScheduledPost_IsEmailedOnce_ByTheFirstRunAfterItsTime(string kind)
    {
        var s = await SetupAsync();
        var at = In(TimeSpan.FromHours(3));
        await AddAsync(s.Manager, s.CommunityId, kind, WithEmail(kind == "events" ? Event(publish: "at", publishAt: Local(at)) : Announcement(publish: "at", publishAt: Local(at))));

        Clock.UtcNow = at.AddSeconds(-1);
        (await RunJobAsync()).EnsureSuccessStatusCode();
        Assert.Empty(SentTo(s.ResidentId));

        Clock.UtcNow = at.AddMinutes(1);
        (await RunJobAsync()).EnsureSuccessStatusCode();
        Assert.Single(SentTo(s.ResidentId));

        (await RunJobAsync()).EnsureSuccessStatusCode();
        Assert.Single(SentTo(s.ResidentId));
    }

    // US3-AS4
    [Theory]
    [InlineData("draft")]
    [InlineData("removed")]
    [InlineData("archived")]
    public async Task NobodyIsEmailed_AboutAPostThatNeverCameOut(string why)
    {
        var s = await SetupAsync();
        var at = In(TimeSpan.FromHours(3));
        var post = Id(await AddAsync(s.Manager, s.CommunityId, "announcements",
            WithEmail(why == "draft" ? Announcement(publish: "draft") : Announcement(publish: "at", publishAt: Local(at)))));
        if (why == "removed") (await s.Manager.DeleteAsync(Posts(s.CommunityId, $"/announcements/{post}"))).EnsureSuccessStatusCode();
        if (why == "archived") await SetStatusAsync(s.CommunityId, CommunityStatus.Archived);

        Clock.UtcNow = at.AddHours(1);
        (await RunJobAsync()).EnsureSuccessStatusCode();
        // Bringing the community back doesn't send old news.
        if (why == "archived") await SetStatusAsync(s.CommunityId, CommunityStatus.Active);
        (await RunJobAsync()).EnsureSuccessStatusCode();

        Assert.Empty(SentTo(s.ResidentId));
        Assert.Equal(0, await QueuedAsync(post));
    }

    private Task SetStatusAsync(Guid communityId, CommunityStatus status) => WithDbAsync(async db =>
        await db.Communities.Where(c => c.Id == communityId).ExecuteUpdateAsync(u => u.SetProperty(c => c.Status, status)));

    // US3-AS5
    [Fact]
    public async Task RemovingAPost_StopsTheEmailsThatHaventGoneOut()
    {
        var s = await SetupAsync();
        var post = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement())));
        var sent = await ResidentOfAsync(s.CommunityId);
        await WithDbAsync(async db =>
        {
            db.OutboxMessages.Add(new OutboxMessage { Kind = PostMailKinds.Announcement, RecipientUserId = sent.UserId, PostId = post, PayloadJson = "{}", Status = OutboxStatus.Sent });
            await db.SaveChangesAsync();
        });

        (await s.Manager.DeleteAsync(Posts(s.CommunityId, $"/announcements/{post}"))).EnsureSuccessStatusCode();
        (await RunJobAsync()).EnsureSuccessStatusCode();

        Assert.Empty(SentTo(s.ResidentId));
        Assert.Equal(1, await QueuedAsync(post));   // the record of the one that went out stays
    }

    // US3-AS6
    [Fact]
    public async Task AResidentWhoDoesntWantThem_IsNeitherCountedNorEmailed()
    {
        var s = await SetupAsync();
        var second = await ResidentOfAsync(s.CommunityId);
        _opinions.NotThem = s.ResidentId;

        Assert.Equal(1, (await GetJsonAsync(s.Manager, Posts(s.CommunityId, "/options"))).GetProperty("announcementRecipients").GetInt32());
        var added = await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement()));
        await SendAsync(s.Manager, s.CommunityId, Id(added));

        Assert.Equal([EmailOf(second.UserId)], SentTo(s.ResidentId, second.UserId));
    }

    // US3-AS7, FR-012
    [Fact]
    public async Task AnEleventhEmailedPostInADay_IsRefused_ButNotWithoutTheEmail()
    {
        var s = await SetupAsync();
        for (var i = 0; i < 5; i++)
        {
            await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement($"News {i}")));
            await AddAsync(s.Manager, s.CommunityId, "events", WithEmail(Event($"Event {i}", publish: "at", publishAt: Local(In(TimeSpan.FromHours(4))))));
        }

        var now = await s.Manager.PostAsJsonAsync(Posts(s.CommunityId, "/announcements"), WithEmail(Announcement("Too many")));
        var sameDay = await s.Manager.PostAsJsonAsync(Posts(s.CommunityId, "/announcements"),
            WithEmail(Announcement("Too many", publish: "at", publishAt: Local(In(TimeSpan.FromHours(20))))));
        await RefusedAsync(now, HttpStatusCode.Conflict, "POST_EMAIL_LIMIT");
        await RefusedAsync(sameDay, HttpStatusCode.Conflict, "POST_EMAIL_LIMIT");
        Assert.Equal(10, await CountPostsAsync(s.CommunityId));

        await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement("Without the email"));
        await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement("A draft", publish: "draft")));
        await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement("Another day", publish: "at", publishAt: Local(In(TimeSpan.FromHours(30))))));
        var other = await SetupAsync();
        await AddAsync(other.Manager, other.CommunityId, "announcements", WithEmail(Announcement("Another community")));
    }

    // US3-AS8
    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task TheJob_NeedsTheSchedulersSecret(string? secret)
    {
        var s = await SetupAsync();
        var post = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement())));

        Assert.Equal(HttpStatusCode.Unauthorized, (await RunJobAsync(secret)).StatusCode);

        Assert.Empty(SentTo(s.ResidentId));
        Assert.Equal(1, await QueuedAsync(post));
    }

    // FR-010: if the editor closes the app, the job sends the rest
    [Fact]
    public async Task TheJob_SendsWhatWasLeft_OfAPostPublishedNow()
    {
        var s = await SetupAsync();
        await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement()));

        (await RunJobAsync()).EnsureSuccessStatusCode();

        Assert.Single(SentTo(s.ResidentId));
    }

    // FR-011
    [Fact]
    public async Task OtherMail_DoesntWaitForPostMail_AndDoesntSendIt()
    {
        var s = await SetupAsync();
        await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement()));
        await WithDbAsync(async db =>
        {
            db.OutboxMessages.Add(new OutboxMessage
            {
                Kind = "email_alert", RecipientUserId = s.ManagerId, PayloadJson = JsonSerializer.Serialize(new { Target = EmailOf(s.ManagerId), Subject = "Receipt", Body = "Paid" }),
            });
            await db.SaveChangesAsync();
        });

        using var scope = NewScope();
        await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchPendingAsync();

        Assert.Equal([EmailOf(s.ManagerId)], SentTo(s.ManagerId, s.ResidentId));
    }

    // Edge cases: a failed delivery is reported and doesn't stop the others; the community isn't Active
    [Fact]
    public async Task AFailedDelivery_IsCounted()
    {
        var s = await SetupAsync();
        var added = await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement()));
        Email.RejectSends = true;

        Assert.Equal((1, 0, 1, 0), Progress(await SendAsync(s.Manager, s.CommunityId, Id(added))));
    }

    // An outage loses nobody's email: it is kept, and given up only after five tries
    [Fact]
    public async Task DuringAnOutage_EmailsWait_AndGoOutLater()
    {
        var s = await SetupAsync();
        var second = await ResidentOfAsync(s.CommunityId);
        var post = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement())));
        Email.Unavailable = true;
        Assert.Equal((2, 0, 0, 2), Progress(await SendAsync(s.Manager, s.CommunityId, post)));

        Email.Unavailable = false;
        Assert.Equal((2, 2, 0, 0), Progress(await SendAsync(s.Manager, s.CommunityId, post)));
        Assert.Equal(2, SentTo(s.ResidentId, second.UserId).Length);

        var next = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement())));
        Email.Unavailable = true;
        for (var i = 0; i < 4; i++) Assert.Equal((2, 0, 0, 2), Progress(await SendAsync(s.Manager, s.CommunityId, next)));
        Assert.Equal((2, 0, 1, 1), Progress(await SendAsync(s.Manager, s.CommunityId, next)));
    }

    // Emails that wait tell the time as it is when they go out, and not after the event
    [Fact]
    public async Task AWaitingEmail_FollowsACorrection()
    {
        var s = await SetupAsync();
        var year = Clock.UtcNow.Year + 1;
        var post = Id(await AddAsync(s.Manager, s.CommunityId, "events", WithEmail(Event(startsAt: $"{year}-01-14T19:00"))));
        Email.Unavailable = true;
        await SendAsync(s.Manager, s.CommunityId, post);

        (await PutAsync(s.Manager, s.CommunityId, "events", post, WithEmail(Event("Yearly meeting", $"{year}-01-14T18:00", version: 1)))).EnsureSuccessStatusCode();
        Email.Unavailable = false;
        await SendAsync(s.Manager, s.CommunityId, post);

        var mail = Assert.Single(Email.Sent, m => m.Target == EmailOf(s.ResidentId));
        Assert.Contains("Yearly meeting", mail.Subject);
        Assert.Contains($"When: Jan 14, {year}, 6:00 PM EST", mail.Body);
        Assert.DoesNotContain("7:00 PM", mail.Body);
    }

    [Fact]
    public async Task AWaitingEmail_IsDropped_OnceTheEventHasStarted()
    {
        var s = await SetupAsync();
        var starts = In(TimeSpan.FromHours(2));
        var post = Id(await AddAsync(s.Manager, s.CommunityId, "events", WithEmail(Event(startsAt: Local(starts)))));
        Clock.UtcNow = starts.AddMinutes(1);

        (await RunJobAsync()).EnsureSuccessStatusCode();

        Assert.Empty(SentTo(s.ResidentId));
        Assert.Equal((1, 0, 1, 0), Progress((await GetJsonAsync(s.Manager, Posts(s.CommunityId, $"/events/{post}"))).GetProperty("emails")));
    }

    // US3-AS4: archived after the emails were queued
    [Fact]
    public async Task ArchivingACommunity_StopsEmailsThatAreWaiting()
    {
        var s = await SetupAsync();
        var (_, admin) = await CreateCompanyAdminAsync(s.CompanyId);
        var post = Id(await AddAsync(s.Manager, s.CommunityId, "events", WithEmail(Event())));
        Assert.Equal(1, await QueuedAsync(post));

        var archived = await (await ClientForAsync(admin)).PostAsJsonAsync($"/api/v1/communities/{s.CommunityId}/archive", new { });
        Assert.True(archived.IsSuccessStatusCode, await archived.Content.ReadAsStringAsync());
        (await RunJobAsync()).EnsureSuccessStatusCode();

        Assert.Equal(0, await QueuedAsync(post));
        Assert.DoesNotContain(Email.Sent, m => m.Subject!.Contains("Annual meeting"));
    }

    // It came out while the form was open, and the job hasn't run yet: unticking the email still counts
    [Theory]
    [InlineData("at", false)]
    [InlineData("draft", true)]
    public async Task TheEmail_CanBeCalledOff_UntilItIsQueued(string publish, bool ticked)
    {
        var s = await SetupAsync();
        var at = In(TimeSpan.FromHours(1));
        var post = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement(publish: "at", publishAt: Local(at)))));
        Clock.UtcNow = at.AddMinutes(5);
        var edit = Announcement(body: "Corrected.", publish: publish, publishAt: Local(at), version: 1);
        edit["emailResidents"] = ticked;

        (await PutAsync(s.Manager, s.CommunityId, "announcements", post, edit)).EnsureSuccessStatusCode();
        (await RunJobAsync()).EnsureSuccessStatusCode();

        Assert.Empty(SentTo(s.ResidentId));
        Assert.Equal(["Pool opens Saturday"], await FeedAsync(s.Resident));
    }

    // A retry with the box now ticked isn't the same request
    [Fact]
    public async Task TheSameNewPost_WithTheEmailAdded_IsRefused()
    {
        var s = await SetupAsync();
        var body = Announcement();
        body["id"] = Guid.NewGuid();
        await AddAsync(s.Manager, s.CommunityId, "announcements", body);

        await RefusedAsync(await s.Manager.PostAsJsonAsync(Posts(s.CommunityId, "/announcements"), WithEmail(body)), HttpStatusCode.Conflict, "POST_CHANGED");
    }

    [Fact]
    public async Task ThePostItself_SaysHowTheEmailsWent()
    {
        var s = await SetupAsync();
        var post = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement())));
        Email.RejectSends = true;
        await SendAsync(s.Manager, s.CommunityId, post);

        var emails = (await GetJsonAsync(s.Manager, Posts(s.CommunityId, $"/announcements/{post}"))).GetProperty("emails");

        Assert.Equal((1, 0, 1, 0), Progress(emails));
    }

    [Fact]
    public async Task APostFromBeforeTheCommunityWasLive_IsNeverEmailed()
    {
        var s = await SetupAsync();
        await SetStatusAsync(s.CommunityId, CommunityStatus.Onboarding);

        var added = await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement()));
        await SetStatusAsync(s.CommunityId, CommunityStatus.Active);
        (await RunJobAsync()).EnsureSuccessStatusCode();

        Assert.Equal(0, added.GetProperty("emailedCount").GetInt32());
        Assert.Empty(SentTo(s.ResidentId));
    }

    [Fact]
    public async Task OnlyAnEditorOfTheCommunity_MaySendItsEmails()
    {
        var s = await SetupAsync();
        var other = await SetupAsync();
        var post = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement())));

        await RefusedAsync(await s.Resident.PostAsync(Posts(s.CommunityId, $"/{post}/emails"), JsonContent.Create(new { })), HttpStatusCode.Forbidden, "FORBIDDEN");
        await RefusedAsync(await other.Manager.PostAsync(Posts(other.CommunityId, $"/{post}/emails"), JsonContent.Create(new { })), HttpStatusCode.Forbidden, "FORBIDDEN");

        Assert.Empty(SentTo(s.ResidentId));
    }

    // SC-003
    [Fact]
    public async Task PublishingTo500Residents_AnswersInUnderFiveSeconds()
    {
        var s = await SetupAsync();
        await WithDbAsync(async db =>
        {
            for (var i = 0; i < 499; i++)
            {
                var id = Guid.NewGuid().ToString();
                db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@example.com", Email = $"{id}@example.com" });
                db.UserProperties.Add(new UserProperty { Id = Guid.NewGuid(), UserId = id, PropertyId = s.HomeId });
            }
            await db.SaveChangesAsync();
        });

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var added = await AddAsync(s.Manager, s.CommunityId, "announcements", WithEmail(Announcement(body: new string('a', 5000))));
        watch.Stop();

        Assert.Equal(500, added.GetProperty("emailedCount").GetInt32());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        // Nobody else's test should have to send them.
        await WithDbAsync(async db => await db.OutboxMessages.Where(m => m.PostId == Id(added)).ExecuteDeleteAsync());
    }
}
