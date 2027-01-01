using System.Net;
using System.Net.Http.Json;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Posts;

/// <summary>040 user story 1: write, schedule, publish, change and remove announcements.</summary>
public class AnnouncementPostsTests(TestDatabaseFixture fixture) : PostsTestBase(fixture)
{
    // US1-AS1
    [Theory]
    [InlineData(true, "Community Manager")]
    [InlineData(false, "Board Member")]
    public async Task APublishedAnnouncement_IsSeenByThatCommunitysResidents_AndNobodyElses(bool manager, string role)
    {
        var s = await SetupAsync();
        var neighbor = await ResidentOfAsync(await CreateCommunityInAsync(s.CompanyId));
        var editorRole = manager ? CommunityRole.CommunityManager : CommunityRole.BoardMember;
        var (first, last) = manager ? ("Rosa", "Alvarez") : ("Marcus", "Okafor");
        await WithDbAsync(async db =>
        {
            var editorId = await db.CommunityMemberships.Where(m => m.CommunityId == s.CommunityId && m.Role == editorRole)
                .Select(m => m.UserId).SingleAsync();
            var editor = await db.Users.SingleAsync(u => u.Id == editorId);
            (editor.FirstName, editor.LastName) = (first, last);
            await db.SaveChangesAsync();
        });

        var added = await AddAsync(manager ? s.Manager : s.Board, s.CommunityId, "announcements", Announcement());

        var seen = Assert.Single((await GetJsonAsync(s.Resident, "/api/v1/community/announcements")).GetProperty("items").EnumerateArray());
        Assert.Equal(("Pool opens Saturday", "The pool opens at 9:00 AM.", "Events", role),
            (Text(seen, "title"), Text(seen, "body"), Text(seen, "category"), Text(seen, "authorRole")));
        Assert.Equal(Text(added, "authorName"), Text(seen, "authorName"));
        Assert.NotEqual("", Text(seen, "authorName"));
        Assert.Equal($"{first} {last}", Text(seen, "authorName"));
        Assert.Equal("published", Text(added, "status"));
        Assert.Empty(await FeedAsync(neighbor.Client));
        Assert.Equal(HttpStatusCode.NotFound, (await neighbor.Client.GetAsync($"/api/v1/community/announcements/{Id(added)}")).StatusCode);
    }

    // US1-AS2
    [Fact]
    public async Task AScheduledAnnouncement_AppearsAtItsTime_AndNotBefore()
    {
        var s = await SetupAsync();
        var at = In(TimeSpan.FromDays(1));
        var added = await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement(publish: "at", publishAt: Local(at), pinned: true));
        Assert.Equal(("scheduled", Local(at)), (Text(added, "status"), Text(added, "publishAt")));

        Clock.UtcNow = at.AddSeconds(-1);
        Assert.Empty(await FeedAsync(s.Resident));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await GetJsonAsync(s.Resident, "/api/v1/dashboard")).GetProperty("pinnedAnnouncement").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Resident.GetAsync($"/api/v1/community/announcements/{Id(added)}")).StatusCode);

        Clock.UtcNow = at;
        Assert.Equal(["Pool opens Saturday"], await FeedAsync(s.Resident));
        Assert.Equal("Pool opens Saturday", Text((await GetJsonAsync(s.Resident, "/api/v1/dashboard")).GetProperty("pinnedAnnouncement"), "title"));
        Assert.Equal("Pool opens Saturday", Text(await GetJsonAsync(s.Resident, $"/api/v1/community/announcements/{Id(added)}"), "title"));
    }

    // US1-AS3
    [Fact]
    public async Task ADraft_IsNeverSeen_UntilItIsPublished()
    {
        var s = await SetupAsync();
        var draft = await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement(body: "", publish: "draft"));
        Clock.UtcNow = Clock.UtcNow.AddDays(400);
        Assert.Equal("draft", Text(draft, "status"));
        Assert.Empty(await FeedAsync(s.Resident));
        Assert.Equal(HttpStatusCode.NotFound, (await s.Resident.GetAsync($"/api/v1/community/announcements/{Id(draft)}")).StatusCode);

        var res = await PutAsync(s.Board, s.CommunityId, "announcements", Id(draft), Announcement(version: Version(draft)));

        res.EnsureSuccessStatusCode();
        Assert.Equal(["Pool opens Saturday"], await FeedAsync(s.Resident));
    }

    public enum Outsider { Resident, Accountant, CompanyAdministrator, EditorElsewhere }

    // US1-AS4, SC-002
    [Theory]
    [InlineData(Outsider.Resident)]
    [InlineData(Outsider.Accountant)]
    [InlineData(Outsider.CompanyAdministrator)]
    [InlineData(Outsider.EditorElsewhere)]
    public async Task OnlyEditorsOfTheCommunity_MayListReadWriteOrRemove(Outsider who)
    {
        var s = await SetupAsync();
        var announcement = await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement(publish: "draft"));
        var calendarEvent = await AddAsync(s.Manager, s.CommunityId, "events", Event(publish: "draft"));
        var client = who switch
        {
            Outsider.Resident => s.Resident,
            Outsider.Accountant => await ClientForAsync((await CreateStaffAsync(s.CommunityId, CommunityRole.Accountant)).Email),
            Outsider.CompanyAdministrator => await ClientForAsync((await CreateCompanyAdminAsync(s.CompanyId)).Email),
            _ => await ClientForAsync((await CreateManagerAsync(await CreateCommunityInAsync(s.CompanyId))).Email),
        };

        foreach (var path in new[] { "", "/options", $"/announcements/{Id(announcement)}", $"/events/{Id(calendarEvent)}" })
            await RefusedAsync(await client.GetAsync(Posts(s.CommunityId, path)), HttpStatusCode.Forbidden, "FORBIDDEN");
        foreach (var (kind, id, body) in new[] { ("announcements", Id(announcement), Announcement("Hacked", version: 1)), ("events", Id(calendarEvent), Event("Hacked", version: 1)) })
        {
            await RefusedAsync(await client.PostAsJsonAsync(Posts(s.CommunityId, $"/{kind}"), body), HttpStatusCode.Forbidden, "FORBIDDEN");
            await RefusedAsync(await PutAsync(client, s.CommunityId, kind, id, body), HttpStatusCode.Forbidden, "FORBIDDEN");
            await RefusedAsync(await client.DeleteAsync(Posts(s.CommunityId, $"/{kind}/{id}")), HttpStatusCode.Forbidden, "FORBIDDEN");
        }

        Assert.Equal(["Annual meeting", "Pool opens Saturday"], (await TitlesAsync(s.Manager, Posts(s.CommunityId, "?sort=title&dir=asc"))));
    }

    // US1-AS4, second half
    [Theory]
    [InlineData("announcements")]
    [InlineData("events")]
    public async Task AnotherCommunitysPost_UnderMyOwnAddress_IsRefusedTheSameWay(string kind)
    {
        var s = await SetupAsync();
        var other = await SetupAsync();
        var body = kind == "events" ? Event(version: 1) : Announcement(version: 1);
        var theirs = Id(await AddAsync(other.Manager, other.CommunityId, kind, body));

        await RefusedAsync(await s.Manager.GetAsync(Posts(s.CommunityId, $"/{kind}/{theirs}")), HttpStatusCode.Forbidden, "FORBIDDEN");
        await RefusedAsync(await PutAsync(s.Manager, s.CommunityId, kind, theirs, body), HttpStatusCode.Forbidden, "FORBIDDEN");
        await RefusedAsync(await s.Manager.DeleteAsync(Posts(s.CommunityId, $"/{kind}/{theirs}")), HttpStatusCode.Forbidden, "FORBIDDEN");
        body["id"] = theirs;
        await RefusedAsync(await s.Manager.PostAsJsonAsync(Posts(s.CommunityId, $"/{kind}"), body), HttpStatusCode.Forbidden, "FORBIDDEN");

        Assert.Equal("published", Text(await GetJsonAsync(other.Manager, Posts(other.CommunityId, $"/{kind}/{theirs}")), "status"));
        Assert.Equal(0, await CountPostsAsync(s.CommunityId));
    }

    // US1-AS5, FR-005
    [Fact]
    public async Task ChangingAPublishedAnnouncement_ShowsAtOnce_AndKeepsItsTimeAndAuthor()
    {
        var s = await SetupAsync();
        var added = await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement());
        var before = Assert.Single((await GetJsonAsync(s.Resident, "/api/v1/community/announcements")).GetProperty("items").EnumerateArray());
        Clock.UtcNow = Clock.UtcNow.AddHours(3);

        // "draft" and a later time are ignored: a published post can't be taken back to either.
        var res = await PutAsync(s.Board, s.CommunityId, "announcements", Id(added),
            Announcement(body: "It opens at 10:00 AM.", publish: "draft", publishAt: Local(In(TimeSpan.FromDays(3))), pinned: true, category: "Maintenance", version: 1));

        res.EnsureSuccessStatusCode();
        var after = Assert.Single((await GetJsonAsync(s.Resident, "/api/v1/community/announcements")).GetProperty("items").EnumerateArray());
        Assert.Equal(("It opens at 10:00 AM.", "Maintenance", true), (Text(after, "body"), Text(after, "category"), after.GetProperty("pinned").GetBoolean()));
        foreach (var kept in new[] { "title", "publishedAt", "authorName", "authorRole" })
            Assert.Equal(Text(before, kept), Text(after, kept));
    }

    // US1-AS6
    [Fact]
    public async Task PinnedAnnouncementsComeFirst_ThenTheNewest()
    {
        var s = await SetupAsync();
        foreach (var (title, pinned) in new[] { ("Old", false), ("Pinned first", true), ("Pinned second", true), ("Newest", false) })
        {
            await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement(title, pinned: pinned));
            Clock.UtcNow = Clock.UtcNow.AddHours(1);
        }

        Assert.Equal(["Pinned second", "Pinned first", "Newest", "Old"], await FeedAsync(s.Resident));
        Assert.Equal("Pinned second", Text((await GetJsonAsync(s.Resident, "/api/v1/dashboard")).GetProperty("pinnedAnnouncement"), "title"));
    }

    // US1-AS7, FR-006
    [Theory]
    [InlineData("announcements")]
    [InlineData("events")]
    public async Task SavingAnOlderCopy_IsRefused_AndKeepsTheOtherChange(string kind)
    {
        var s = await SetupAsync();
        Dictionary<string, object?> Body(string title) => kind == "events" ? Event(title, version: 1) : Announcement(title, version: 1);
        var id = Id(await AddAsync(s.Manager, s.CommunityId, kind, Body("First")));
        (await PutAsync(s.Board, s.CommunityId, kind, id, Body("Theirs"))).EnsureSuccessStatusCode();

        await RefusedAsync(await PutAsync(s.Manager, s.CommunityId, kind, id, Body("Mine")), HttpStatusCode.Conflict, "POST_CHANGED");

        var stored = await GetJsonAsync(s.Manager, Posts(s.CommunityId, $"/{kind}/{id}"));
        Assert.Equal(("Theirs", 2), (Text(stored, "title"), Version(stored)));
        var noVersion = Body("Mine");
        noVersion["version"] = null;
        await InvalidAsync(await PutAsync(s.Manager, s.CommunityId, kind, id, noVersion), "version");
    }

    // US1-AS7: two saves of the same copy at the same moment
    [Fact]
    public async Task TwoSavesAtOnce_KeepExactlyOne()
    {
        var s = await SetupAsync();
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement()));

        var results = await Task.WhenAll(
            PutAsync(s.Manager, s.CommunityId, "announcements", id, Announcement("Mine", version: 1)),
            PutAsync(s.Board, s.CommunityId, "announcements", id, Announcement("Theirs", version: 1)));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], results.Select(r => r.StatusCode).Order());
    }

    // US1-AS8, FR-007
    [Theory]
    [InlineData("announcements")]
    [InlineData("events")]
    public async Task ARemovedPost_IsGoneForEveryone_AndKeptForTheRecord(string kind)
    {
        var s = await SetupAsync();
        var id = Id(await AddAsync(s.Board, s.CommunityId, kind, kind == "events" ? Event() : Announcement(pinned: true)));

        var res = await s.Manager.DeleteAsync(Posts(s.CommunityId, $"/{kind}/{id}"));

        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Empty(kind == "events" ? await CalendarAsync(s.Resident) : await FeedAsync(s.Resident));
        Assert.Empty(await TitlesAsync(s.Manager, Posts(s.CommunityId)));
        var dashboard = await GetJsonAsync(s.Resident, "/api/v1/dashboard");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, dashboard.GetProperty("pinnedAnnouncement").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, dashboard.GetProperty("nextEvent").ValueKind);
        if (kind == "announcements")
            Assert.Equal(HttpStatusCode.NotFound, (await s.Resident.GetAsync($"/api/v1/community/announcements/{id}")).StatusCode);
        await RefusedAsync(await s.Manager.DeleteAsync(Posts(s.CommunityId, $"/{kind}/{id}")), HttpStatusCode.Forbidden, "FORBIDDEN");
        var (at, by) = await WithDbAsync(async db => kind == "events"
            ? await db.CalendarEvents.Where(e => e.Id == id).Select(e => new ValueTuple<DateTimeOffset?, string?>(e.RemovedAt, e.RemovedByUserId)).SingleAsync()
            : await db.Announcements.Where(e => e.Id == id).Select(e => new ValueTuple<DateTimeOffset?, string?>(e.RemovedAt, e.RemovedByUserId)).SingleAsync());
        Assert.Equal((Clock.UtcNow, s.ManagerId), (at, by));
    }

    // US1-AS9: each rule on its own is in PostRulesTests
    [Fact]
    public async Task EachProblemIsNamedAtItsField_AndNothingIsSaved()
    {
        var s = await SetupAsync();
        var url = Posts(s.CommunityId, "/announcements");

        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Announcement(" ", "", category: "Gossip")), "title", "body", "category");
        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Announcement(new string('a', 151), new string('a', 5001))), "title", "body");
        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Announcement(publish: "at")), "publishAt");
        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Announcement(publish: "at", publishAt: Local(In(TimeSpan.FromMinutes(-5))))), "publishAt");
        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Announcement(publish: "at", publishAt: Local(In(TimeSpan.FromDays(367))))), "publishAt");
        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Announcement(publish: "soon")), "publish");
        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Announcement("", "", "draft")), "title");

        Assert.Equal(0, await CountPostsAsync(s.CommunityId));
    }

    // US1-AS10
    [Fact]
    public async Task TheList_ShowsBothKinds_WithStatusDatesAndCounts()
    {
        var s = await SetupAsync();
        var (starts, later) = (In(TimeSpan.FromDays(20)), In(TimeSpan.FromDays(2)));
        await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement("Pool opens", pinned: true));
        await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement("Gate code", publish: "at", publishAt: Local(later)));
        await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement("Landscaping", publish: "draft"));
        await AddAsync(s.Manager, s.CommunityId, "events", Event("Annual meeting", Local(starts)));
        await AddAsync(s.Manager, s.CommunityId, "events", Event("Cleanup day", Local(starts.AddDays(1)), "at", Local(later), rsvp: false));

        var page = await GetJsonAsync(s.Manager, Posts(s.CommunityId));

        var rows = page.GetProperty("items").EnumerateArray().Select(r => (Text(r, "title"), Text(r, "kind"), Text(r, "status"),
            r.GetProperty("date").GetDateTimeOffset(), r.GetProperty("pinned").GetBoolean(), r.GetProperty("going").ToString())).ToArray();
        Assert.Equal(
        [
            ("Cleanup day", "event", "scheduled", starts.AddDays(1), false, ""),
            ("Annual meeting", "event", "published", starts, false, "0"),
            ("Gate code", "announcement", "scheduled", later, false, ""),
        ], rows[..3]);
        Assert.Equal([("Landscaping", "draft", false), ("Pool opens", "published", true)], rows[3..].Select(r => (r.Item1, r.Item3, r.Item5)).Order());
        var counts = page.GetProperty("counts");
        Assert.Equal((5, 2, 2, 1), (counts.GetProperty("all").GetInt32(), counts.GetProperty("published").GetInt32(),
            counts.GetProperty("scheduled").GetInt32(), counts.GetProperty("draft").GetInt32()));
        Assert.Equal("America/New_York", Text(page, "timeZoneId"));
        Assert.Equal("America/New_York", Text(await GetJsonAsync(s.Manager, Posts(s.CommunityId, "/options")), "timeZoneId"));
    }

    // US1-AS10
    [Theory]
    [InlineData("?filter=published&sort=title&dir=asc", new[] { "Annual meeting", "Pool 2", "Pool 10" })]
    [InlineData("?filter=scheduled", new[] { "Gate code" })]
    [InlineData("?filter=draft", new[] { "Landscaping" })]
    [InlineData("?search=POOL&sort=title&dir=desc", new[] { "Pool 10", "Pool 2" })]
    [InlineData("?sort=title&dir=asc&limit=2&offset=1", new[] { "Gate code", "Landscaping" })]
    [InlineData("?filter=published&sort=date&dir=asc", new[] { "Pool 2", "Pool 10", "Annual meeting" })]
    public async Task TheList_FiltersSearchesSortsAndPages(string query, string[] expected)
    {
        var s = await SetupAsync();
        await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement("Pool 2"));
        Clock.UtcNow = Clock.UtcNow.AddMinutes(1);
        await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement("Pool 10"));
        await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement("Gate code", publish: "at", publishAt: Local(In(TimeSpan.FromDays(2)))));
        await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement("Landscaping", publish: "draft"));
        await AddAsync(s.Manager, s.CommunityId, "events", Event());

        Assert.Equal(expected, await TitlesAsync(s.Manager, Posts(s.CommunityId, query)));
        Assert.Equal(5, (await GetJsonAsync(s.Manager, Posts(s.CommunityId, query))).GetProperty("counts").GetProperty("all").GetInt32());
    }

    [Fact]
    public async Task TheList_Shows25AtATime()
    {
        var s = await SetupAsync();
        await WithDbAsync(async db =>
        {
            db.Announcements.AddRange(Enumerable.Range(1, 30).Select(n => new Domain.Entities.Announcement
                { Id = Guid.NewGuid(), CommunityId = s.CommunityId, Title = $"Post {n}", PublishedAt = Clock.UtcNow }));
            await db.SaveChangesAsync();
        });

        var page = await GetJsonAsync(s.Manager, Posts(s.CommunityId, "?sort=title&dir=asc"));

        Assert.Equal((25, 30), (page.GetProperty("items").GetArrayLength(), page.GetProperty("total").GetInt32()));
        Assert.Equal(["Post 1", "Post 2", "Post 3"], page.GetProperty("items").EnumerateArray().Take(3).Select(r => Text(r, "title")));
    }

    [Theory]
    [InlineData("?filter=removed", "filter")]
    [InlineData("?sort=kind", "sort")]
    [InlineData("?dir=up", "dir")]
    [InlineData("?search=LONG", "search")]
    public async Task AnUnknownListOption_IsRefused(string query, string field)
    {
        var s = await SetupAsync();
        await InvalidAsync(await s.Manager.GetAsync(Posts(s.CommunityId, query.Replace("LONG", new string('a', 101)))), field);
    }

    // FR-009 rests on it: a request the network repeated adds one post, and another text under its id is refused
    [Theory]
    [InlineData("announcements")]
    [InlineData("events")]
    public async Task TheSameNewPostSentTwice_IsAddedOnce(string kind)
    {
        var s = await SetupAsync();
        var body = kind == "events" ? Event() : Announcement();
        body["id"] = Guid.NewGuid();

        var first = await AddAsync(s.Manager, s.CommunityId, kind, body);
        Clock.UtcNow = Clock.UtcNow.AddSeconds(5);
        var second = await AddAsync(s.Manager, s.CommunityId, kind, body);

        Assert.Equal(first.ToString(), second.ToString());
        Assert.Equal(1, await CountPostsAsync(s.CommunityId));
        body["title"] = "Something else";
        await RefusedAsync(await s.Manager.PostAsJsonAsync(Posts(s.CommunityId, $"/{kind}"), body), HttpStatusCode.Conflict, "POST_CHANGED");
    }

    [Fact]
    public async Task APublishedPost_NeedsNoPublishingChoice()
    {
        var s = await SetupAsync();
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement()));

        var res = await PutAsync(s.Manager, s.CommunityId, "announcements", id,
            new { title = "Pool opens Sunday", body = "At noon.", category = "Events", version = 1 });

        res.EnsureSuccessStatusCode();
        Assert.Equal(["Pool opens Sunday"], await FeedAsync(s.Resident));
    }

    [Fact]
    public async Task SavingWithoutAChange_KeepsTheVersion()
    {
        var s = await SetupAsync();
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "announcements", Announcement()));

        var res = await PutAsync(s.Manager, s.CommunityId, "announcements", id, Announcement(version: 1));

        Assert.Equal(1, Version(await JsonAsync(res)));
    }
}
