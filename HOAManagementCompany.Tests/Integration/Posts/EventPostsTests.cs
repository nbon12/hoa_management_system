using System.Net;
using System.Net.Http.Json;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Posts;

/// <summary>040 user story 2: events on the residents' calendar.</summary>
public class EventPostsTests(TestDatabaseFixture fixture) : PostsTestBase(fixture)
{
    // US2-AS1
    [Fact]
    public async Task APublishedEvent_IsOnItsCommunitysCalendar_AtTheTimeTyped_InThatCommunitysZone()
    {
        var s = await SetupAsync();
        var neighbor = await ResidentOfAsync(await CreateCommunityInAsync(s.CompanyId));
        await WithDbAsync(async db => await db.CommunityArcSettings.Where(x => x.CommunityId == s.CommunityId)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.TimeZoneId, "America/Los_Angeles")));
        var year = Clock.UtcNow.Year + 1;

        var added = await AddAsync(s.Board, s.CommunityId, "events", Event(startsAt: $"{year}-01-31T23:30"));

        Assert.Equal(($"{year}-01-31T23:30", "America/Los_Angeles"), (Text(added, "startsAt"), Text(added, "timeZoneId")));
        var seen = Assert.Single((await GetJsonAsync(s.Resident, "/api/v1/community/events")).GetProperty("items").EnumerateArray());
        Assert.Equal(new DateTimeOffset(year, 2, 1, 7, 30, 0, TimeSpan.Zero), seen.GetProperty("eventDate").GetDateTimeOffset());
        Assert.Equal(("Annual meeting", "Clubhouse", "We vote on the budget.", "Board", "America/Los_Angeles"),
            (Text(seen, "title"), Text(seen, "location"), Text(seen, "description"), Text(seen, "category"), Text(seen, "timeZoneId")));
        Assert.Empty(await CalendarAsync(neighbor.Client));
    }

    // US2-AS2
    [Fact]
    public async Task ADraftOrScheduledEvent_IsNotThere_AndCantBeAnswered_UntilItsTime()
    {
        var s = await SetupAsync();
        var at = In(TimeSpan.FromDays(1));
        var starts = Local(In(TimeSpan.FromDays(3)));
        var draft = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event("Draft", starts, "draft")));
        var scheduled = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event("Scheduled", starts, "at", Local(at))));

        Clock.UtcNow = at.AddSeconds(-1);
        Assert.Empty(await CalendarAsync(s.Resident));
        Assert.Equal(0, (await GetJsonAsync(s.Resident, "/api/v1/dashboard")).GetProperty("thisWeekEvents").GetArrayLength());
        foreach (var id in new[] { draft, scheduled })
            await RefusedAsync(await s.Resident.PostAsJsonAsync($"/api/v1/community/events/{id}/rsvp", new { attending = true }), HttpStatusCode.NotFound, "NOT_FOUND");

        Clock.UtcNow = at;
        Assert.Equal(["Scheduled"], await CalendarAsync(s.Resident));
        Assert.Equal("Scheduled", Text(Assert.Single((await GetJsonAsync(s.Resident, "/api/v1/dashboard")).GetProperty("thisWeekEvents").EnumerateArray()), "title"));
        Assert.Equal(HttpStatusCode.NoContent, (await s.Resident.PostAsJsonAsync($"/api/v1/community/events/{scheduled}/rsvp", new { attending = true })).StatusCode);
    }

    // US2-AS2: the dashboard names an event as "next" only when it starts after this week.
    [Fact]
    public async Task ADraftOrScheduledEvent_IsNotTheDashboardsNextEvent_UntilItsTime()
    {
        var s = await SetupAsync();
        var at = In(TimeSpan.FromDays(1));
        await AddAsync(s.Manager, s.CommunityId, "events", Event("Draft", Local(In(TimeSpan.FromDays(14))), "draft"));
        await AddAsync(s.Manager, s.CommunityId, "events", Event("Scheduled", Local(In(TimeSpan.FromDays(15))), "at", Local(at)));

        Clock.UtcNow = at.AddSeconds(-1);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await GetJsonAsync(s.Resident, "/api/v1/dashboard")).GetProperty("nextEvent").ValueKind);

        Clock.UtcNow = at;
        Assert.Equal("Scheduled", Text((await GetJsonAsync(s.Resident, "/api/v1/dashboard")).GetProperty("nextEvent"), "title"));
    }

    // US2-AS3
    [Fact]
    public async Task AnEventThatIsOver_OrPublishedTooLate_IsRefusedAtThatField()
    {
        var s = await SetupAsync();
        var url = Posts(s.CommunityId, "/events");

        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Event(startsAt: Local(In(TimeSpan.FromHours(-1))))), "startsAt");
        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Event(startsAt: Local(In(TimeSpan.FromHours(-1))), publish: "draft")), "startsAt");
        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Event(startsAt: "next week")), "startsAt");
        var day = In(TimeSpan.FromDays(5));
        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Event(startsAt: Local(day), publish: "at", publishAt: Local(day))), "publishAt");
        await InvalidAsync(await s.Manager.PostAsJsonAsync(url, Event(location: "")), "location");

        Assert.Equal(0, await CountPostsAsync(s.CommunityId));
    }

    // US2-AS3, second half
    [Fact]
    public async Task AnEventThatIsOver_CanStillBeCorrected_ButNotMovedWithinThePast()
    {
        var s = await SetupAsync();
        var starts = In(TimeSpan.FromDays(1));
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event("Anual meeting", Local(starts))));
        Clock.UtcNow = starts.AddDays(1);

        var fixedTitle = await PutAsync(s.Manager, s.CommunityId, "events", id, Event("Annual meeting", Local(starts), version: 1));
        var moved = await PutAsync(s.Manager, s.CommunityId, "events", id, Event("Annual meeting", Local(starts.AddHours(1)), version: 2));

        fixedTitle.EnsureSuccessStatusCode();
        await InvalidAsync(moved, "startsAt");
        Assert.Equal(["Annual meeting"], await CalendarAsync(s.Resident));
    }

    // US2-AS3: events from before this feature have seconds in their start, which the form doesn't show
    [Fact]
    public async Task AnOldEventsStart_IsKeptExactly_WhenOnlyItsTitleChanges()
    {
        var s = await SetupAsync();
        var (id, starts) = (Guid.NewGuid(), In(TimeSpan.FromDays(-7)).AddSeconds(42));
        await WithDbAsync(async db =>
        {
            db.CalendarEvents.Add(new Domain.Entities.CalendarEvent
                { Id = id, CommunityId = s.CommunityId, Title = "Landscaping", EventDate = starts, Location = "Park", PublishedAt = starts.AddDays(-1) });
            await db.SaveChangesAsync();
        });
        var opened = await GetJsonAsync(s.Manager, Posts(s.CommunityId, $"/events/{id}"));

        (await PutAsync(s.Manager, s.CommunityId, "events", id, Event("Landscaping day", Text(opened, "startsAt"), version: 1))).EnsureSuccessStatusCode();

        Assert.Equal(starts, await WithDbAsync(db => db.CalendarEvents.Where(e => e.Id == id).Select(e => e.EventDate).SingleAsync()));
    }

    // Edge case "the community's time zone changes": nothing moves by accident
    [Fact]
    public async Task TimesTypedInTheOldTimeZone_AreRefused_AndNothingMoves()
    {
        var s = await SetupAsync();
        var body = Event(version: 1);
        body["timeZoneId"] = "America/New_York";
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "events", body));
        var scheduled = Announcement(publish: "at", publishAt: Local(In(TimeSpan.FromDays(2))));
        scheduled["timeZoneId"] = "America/New_York";
        var before = (await GetJsonAsync(s.Resident, "/api/v1/community/events")).GetProperty("items")[0].GetProperty("eventDate").GetDateTimeOffset();
        await WithDbAsync(async db => await db.CommunityArcSettings.Where(x => x.CommunityId == s.CommunityId)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.TimeZoneId, "America/Chicago")));

        await RefusedAsync(await PutAsync(s.Manager, s.CommunityId, "events", id, body), HttpStatusCode.Conflict, "TIME_ZONE_CHANGED");
        await RefusedAsync(await s.Manager.PostAsJsonAsync(Posts(s.CommunityId, "/announcements"), scheduled), HttpStatusCode.Conflict, "TIME_ZONE_CHANGED");
        scheduled["publish"] = "now";   // no time in it
        await AddAsync(s.Manager, s.CommunityId, "announcements", scheduled);

        var after = (await GetJsonAsync(s.Resident, "/api/v1/community/events")).GetProperty("items")[0];
        Assert.Equal((before, "America/Chicago"), (after.GetProperty("eventDate").GetDateTimeOffset(), Text(after, "timeZoneId")));
    }

    [Fact]
    public async Task EveryFieldOfAnEvent_CanBeChanged()
    {
        var s = await SetupAsync();
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event()));
        var starts = Local(In(TimeSpan.FromDays(30)));

        (await PutAsync(s.Board, s.CommunityId, "events", id, Event("Meeting", starts, rsvp: false, location: "Pool", description: "", version: 1))).EnsureSuccessStatusCode();

        var stored = await GetJsonAsync(s.Manager, Posts(s.CommunityId, $"/events/{id}"));
        Assert.Equal(("Meeting", starts, "Pool", "", false, 2), (Text(stored, "title"), Text(stored, "startsAt"), Text(stored, "location"),
            Text(stored, "description"), stored.GetProperty("rsvpEnabled").GetBoolean(), Version(stored)));
    }

    // Days on the dashboard start at midnight in the community, not in UTC
    [Fact]
    public async Task TonightsEvent_StaysOnTheDashboard_AfterMidnightUtc()
    {
        var s = await SetupAsync();
        var (year, month) = (Clock.UtcNow.Year + 1, 1);
        await AddAsync(s.Manager, s.CommunityId, "events", Event(startsAt: $"{year}-01-14T18:30"));

        Clock.UtcNow = new DateTimeOffset(year, month, 15, 0, 15, 0, TimeSpan.Zero);   // 7:15 PM on the 14th in New York

        var tonight = Assert.Single((await GetJsonAsync(s.Resident, "/api/v1/dashboard")).GetProperty("thisWeekEvents").EnumerateArray());
        Assert.Equal("America/New_York", Text(tonight, "timeZoneId"));
    }
}
