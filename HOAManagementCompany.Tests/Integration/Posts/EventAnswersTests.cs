using System.Net;
using System.Net.Http.Json;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Posts;

/// <summary>040 user story 4: who is coming to an event.</summary>
public class EventAnswersTests(TestDatabaseFixture fixture) : PostsTestBase(fixture)
{
    private static Task<HttpResponseMessage> AnswerAsync(HttpClient resident, Guid eventId, bool attending) =>
        resident.PostAsJsonAsync($"/api/v1/community/events/{eventId}/rsvp", new { attending });

    private static async Task GoAsync(HttpClient resident, Guid eventId, bool attending = true) =>
        Assert.Equal(HttpStatusCode.NoContent, (await AnswerAsync(resident, eventId, attending)).StatusCode);

    private static async Task<(int Count, string Mine)> SeenAsync(HttpClient resident)
    {
        var e = Assert.Single((await GetJsonAsync(resident, "/api/v1/community/events")).GetProperty("items").EnumerateArray());
        return (e.GetProperty("rsvpCount").GetInt32(), e.GetProperty("attending").ToString());
    }

    private static async Task<(string?, string?)[]> GoingAsync(HttpClient editor, Guid communityId, Guid eventId, string query = "") =>
        (await GetJsonAsync(editor, Posts(communityId, $"/events/{eventId}/going{query}"))).GetProperty("items").EnumerateArray()
        .Select(p => (Text(p, "name"), Text(p, "address"))).ToArray();

    private Task NameAsync(string userId, string first, string last) => WithDbAsync(async db =>
        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(u => u.SetProperty(x => x.FirstName, first).SetProperty(x => x.LastName, last)));

    private async Task SendAllAsync(HttpClient editor, Guid communityId, Guid eventId) =>
        (await editor.PostAsJsonAsync(Posts(communityId, $"/{eventId}/emails"), new { })).EnsureSuccessStatusCode();

    private string[] Mailed(params string[] userIds) => Email.Sent.Select(m => m.Target).Where(t => userIds.Any(id => EmailOf(id) == t)).Order().ToArray();

    // US4-AS1, US4-AS2
    [Fact]
    public async Task ResidentsAnswer_AndEditorsSeeWhoIsGoing_ByNameAndHome()
    {
        var s = await SetupAsync();
        var theo = await ResidentOfAsync(s.CommunityId, "14 Lantern Way");
        var ana = await ResidentOfAsync(s.CommunityId, "3 Harbor Court");
        await NameAsync(theo.UserId, "Theo", "Lindqvist");
        await NameAsync(ana.UserId, "Ana", "Ruiz");
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event()));
        Assert.Equal((0, ""), await SeenAsync(theo.Client));

        await GoAsync(theo.Client, id);
        await GoAsync(ana.Client, id);
        await GoAsync(s.Resident, id, attending: false);

        Assert.Equal((2, "True"), await SeenAsync(theo.Client));
        Assert.Equal((2, "False"), await SeenAsync(s.Resident));
        Assert.Equal([("Ana Ruiz", "3 Harbor Court"), ("Theo Lindqvist", "14 Lantern Way")], await GoingAsync(s.Board, s.CommunityId, id));
        Assert.Equal([("Theo Lindqvist", "14 Lantern Way")], await GoingAsync(s.Board, s.CommunityId, id, "?limit=1&offset=1"));
        Assert.Equal(2, (await GetJsonAsync(s.Manager, Posts(s.CommunityId, $"/events/{id}"))).GetProperty("going").GetInt32());
        Assert.Equal(2, (await GetJsonAsync(s.Manager, Posts(s.CommunityId))).GetProperty("items")[0].GetProperty("going").GetInt32());

        await GoAsync(theo.Client, id, attending: false);   // changed their mind
        Assert.Equal((1, "False"), await SeenAsync(theo.Client));
        Assert.Equal([("Ana Ruiz", "3 Harbor Court")], await GoingAsync(s.Manager, s.CommunityId, id));
    }

    // US4-AS3
    [Fact]
    public async Task AnswersAtTheSameMoment_CountEachPersonOnce()
    {
        var s = await SetupAsync();
        var second = await ResidentOfAsync(s.CommunityId);
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event()));

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).SelectMany(_ => new[] { AnswerAsync(s.Resident, id, true), AnswerAsync(second.Client, id, true) }));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.NoContent, a.StatusCode));
        Assert.Equal((2, "True"), await SeenAsync(s.Resident));
        Assert.Equal(2, await WithDbAsync(db => db.EventRsvps.CountAsync(r => r.EventId == id)));
    }

    // US4-AS4
    [Fact]
    public async Task AnEventThatDoesntAsk_OrHasStarted_TakesNoAnswer()
    {
        var s = await SetupAsync();
        var quiet = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event(rsvp: false)));
        await RefusedAsync(await AnswerAsync(s.Resident, quiet, true), HttpStatusCode.Conflict, "RSVP_CLOSED");

        var starts = In(TimeSpan.FromDays(1));
        var soon = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event(startsAt: Local(starts))));
        await GoAsync(s.Resident, soon);
        Clock.UtcNow = starts;
        await RefusedAsync(await AnswerAsync(s.Resident, soon, false), HttpStatusCode.Conflict, "RSVP_CLOSED");

        Assert.Equal(1, await WithDbAsync(db => db.EventRsvps.CountAsync(r => (r.EventId == soon || r.EventId == quiet) && r.Attending)));
    }

    // US4-AS5, FR-013
    [Theory]
    [InlineData("startsAt")]
    [InlineData("location")]
    public async Task MovingAnEvent_EmailsThePeopleWhoAreGoing_Once(string what)
    {
        var s = await SetupAsync();
        var not = await ResidentOfAsync(s.CommunityId);
        var silent = await ResidentOfAsync(s.CommunityId);
        var starts = Local(In(TimeSpan.FromDays(14)));
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event(startsAt: starts)));
        await GoAsync(s.Resident, id);
        await GoAsync(not.Client, id, attending: false);
        var year = Clock.UtcNow.Year + 1;
        var change = what == "startsAt" ? Event(startsAt: $"{year}-01-21T19:00", version: 1) : Event(startsAt: starts, location: "Pool house", version: 1);

        var saved = await JsonAsync(await PutAsync(s.Manager, s.CommunityId, "events", id, change));
        Assert.Equal(1, saved.GetProperty("notified").GetInt32());
        Assert.Equal(1, saved.GetProperty("going").GetInt32());
        await SendAllAsync(s.Manager, s.CommunityId, id);
        await SendAllAsync(s.Manager, s.CommunityId, id);

        Assert.Equal([EmailOf(s.ResidentId)], Mailed(s.ResidentId, not.UserId, silent.UserId, s.ManagerId));
        var mail = Assert.Single(Email.Sent, m => m.Target == EmailOf(s.ResidentId));
        Assert.Contains("Annual meeting has changed", mail.Subject);
        Assert.Contains(what == "startsAt" ? $"When: Jan 21, {year}, 7:00 PM EST (changed)" : "Where: Pool house (changed)", mail.Body);
        Assert.Equal(1, mail.Body.Split("(changed)").Length - 1);
    }

    // US4-AS5, second half
    [Fact]
    public async Task ChangingOnlyTheDetails_EmailsNobody()
    {
        var s = await SetupAsync();
        var starts = Local(In(TimeSpan.FromDays(14)));
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event(startsAt: starts)));
        await GoAsync(s.Resident, id);

        var saved = await JsonAsync(await PutAsync(s.Manager, s.CommunityId, "events", id, Event(startsAt: starts, description: "New agenda.", rsvp: false, version: 1)));
        await SendAllAsync(s.Manager, s.CommunityId, id);

        Assert.Equal(0, saved.GetProperty("notified").GetInt32());
        Assert.Empty(Mailed(s.ResidentId));
        // Edge case: asking stopped, and the answers are kept.
        Assert.Equal(1, (await GetJsonAsync(s.Manager, Posts(s.CommunityId))).GetProperty("items")[0].GetProperty("going").GetInt32());
    }

    // US4-AS6
    [Fact]
    public async Task RemovingAnEvent_TellsThePeopleWhoAreGoing()
    {
        var s = await SetupAsync();
        var silent = await ResidentOfAsync(s.CommunityId);
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event()));
        await GoAsync(s.Resident, id);

        var removed = await s.Board.DeleteAsync(Posts(s.CommunityId, $"/events/{id}"));
        Assert.Equal(1, (await JsonAsync(removed)).GetProperty("notified").GetInt32());
        await SendAllAsync(s.Board, s.CommunityId, id);

        Assert.Empty(await CalendarAsync(s.Resident));
        Assert.Equal([EmailOf(s.ResidentId)], Mailed(s.ResidentId, silent.UserId));
        var mail = Assert.Single(Email.Sent, m => m.Target == EmailOf(s.ResidentId));
        Assert.Contains("Annual meeting won't take place", mail.Subject);
        Assert.Contains("at Clubhouse", mail.Body);
    }

    [Fact]
    public async Task RemovingAnEventThatIsOver_EmailsNobody()
    {
        var s = await SetupAsync();
        var starts = In(TimeSpan.FromDays(1));
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event(startsAt: Local(starts))));
        await GoAsync(s.Resident, id);
        Clock.UtcNow = starts.AddHours(5);

        Assert.Equal(0, (await JsonAsync(await s.Manager.DeleteAsync(Posts(s.CommunityId, $"/events/{id}")))).GetProperty("notified").GetInt32());
    }

    // US4-AS7
    [Fact]
    public async Task SomeoneWhoIsNoLongerAResident_IsntCountedNamedOrEmailed()
    {
        var s = await SetupAsync();
        var moved = await ResidentOfAsync(s.CommunityId);
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event()));
        await GoAsync(s.Resident, id);
        await GoAsync(moved.Client, id);
        await WithDbAsync(async db => await db.UserProperties.Where(up => up.UserId == moved.UserId).ExecuteDeleteAsync());

        Assert.Equal((1, "True"), await SeenAsync(s.Resident));
        Assert.Single(await GoingAsync(s.Manager, s.CommunityId, id));
        Assert.Equal(1, (await JsonAsync(await s.Manager.DeleteAsync(Posts(s.CommunityId, $"/events/{id}")))).GetProperty("notified").GetInt32());
        await SendAllAsync(s.Manager, s.CommunityId, id);
        Assert.Equal([EmailOf(s.ResidentId)], Mailed(s.ResidentId, moved.UserId));
    }

    // US4-AS8, and another community's event
    [Fact]
    public async Task OnlyEditorsOfTheCommunity_SeeNames()
    {
        var s = await SetupAsync();
        var other = await SetupAsync();
        var id = Id(await AddAsync(s.Manager, s.CommunityId, "events", Event()));
        await GoAsync(s.Resident, id);

        await RefusedAsync(await s.Resident.GetAsync(Posts(s.CommunityId, $"/events/{id}/going")), HttpStatusCode.Forbidden, "FORBIDDEN");
        await RefusedAsync(await other.Manager.GetAsync(Posts(s.CommunityId, $"/events/{id}/going")), HttpStatusCode.Forbidden, "FORBIDDEN");
        await RefusedAsync(await other.Manager.GetAsync(Posts(other.CommunityId, $"/events/{id}/going")), HttpStatusCode.Forbidden, "FORBIDDEN");
        await RefusedAsync(await AnswerAsync(other.Resident, id, true), HttpStatusCode.NotFound, "NOT_FOUND");
        Assert.Equal((1, "True"), await SeenAsync(s.Resident));
    }
}
