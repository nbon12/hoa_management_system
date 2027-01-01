using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Violations;

/// <summary>041 user story 3: write, change the date, close and reopen, with a history that names who did it.</summary>
public class ViolationFollowThroughTests(TestDatabaseFixture fixture) : ViolationsTestBase(fixture)
{
    private readonly BeforeTakingTheLock _lock = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.ConfigureDbContext<ApplicationDbContext>(o => o.AddInterceptors(_lock));
    }

    private static Task<HttpResponseMessage> ActAsync(HttpClient client, Guid communityId, Guid id, string action, object body) =>
        client.PostAsJsonAsync(Staff(communityId, $"/{id}/{action}"), body);

    private static async Task<JsonElement> DoneAsync(HttpClient client, Guid communityId, Guid id, string action, object body)
    {
        var res = await ActAsync(client, communityId, id, action, body);
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"{(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        return await JsonAsync(res);
    }

    private static string?[] Kinds(JsonElement violation) => [.. Entries(violation).Select(e => Text(e, "kind"))];

    private async Task<(Setup S, Guid Id)> RecordedAsync()
    {
        var s = await SetupAsync();
        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId, fixBy: Day(14)));
        Email.Sent.Clear();
        return (s, Id(v));
    }

    // US3-AS1
    [Fact]
    public async Task AMessage_IsInTheHistory_AndEmailedToTheOwnerOnce()
    {
        var (s, id) = await RecordedAsync();
        await WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Id == s.ManagerId).ExecuteUpdateAsync(u => u.SetProperty(x => x.FirstName, "Rosa").SetProperty(x => x.LastName, "Valdez"));
        });
        var message = new { id = Guid.NewGuid(), message = "Any news on the contractor?" };

        var v = await DoneAsync(s.Manager, s.CommunityId, id, "messages", message);
        var again = await DoneAsync(s.Manager, s.CommunityId, id, "messages", message);

        Assert.Equal(["message", "recorded"], Kinds(again));
        Assert.Equal(("Any news on the contractor?", "sent"), (Text(Entries(v)[0], "text"), Text(Entries(v)[0], "email")));
        Assert.NotEqual("", Text(Entries(v)[0], "authorName"));
        Assert.Equal("Rosa Valdez", Text(Entries(v)[0], "authorName"));
        var mail = Assert.Single(Email.Sent);
        Assert.Equal(OwnerEmail(s.HomeId), mail.Target);
        Assert.Contains("Any news on the contractor?", mail.Body);
        await InvalidAsync(await ActAsync(s.Manager, s.CommunityId, id, "messages", new { id = Guid.NewGuid(), message = " " }), "message");
        await InvalidAsync(await ActAsync(s.Manager, s.CommunityId, id, "messages", new { message = "Hi" }), "id");
    }

    // US3-AS2
    [Fact]
    public async Task AnotherDate_ShowsTheOldAndTheNewOne()
    {
        var (s, id) = await RecordedAsync();

        var v = await DoneAsync(s.Manager, s.CommunityId, id, "fix-by", new { fixBy = Day(21), note = "Another week.", version = 1 });

        var entry = Entries(v)[0];
        Assert.Equal((Day(21), "fixByChanged", Day(14), Day(21), "Another week."),
            (Text(v, "fixBy"), Text(entry, "kind"), Text(entry, "previousFixBy"), Text(entry, "fixBy"), Text(entry, "text")));
        var mail = Assert.Single(Email.Sent);
        foreach (var day in new[] { Day(14), Day(21) }) Assert.Contains(DateOnly.Parse(day).ToString("MMMM d, yyyy"), mail.Body);
        foreach (var bad in new[] { Day(-1), Day(367), Day(21), "soon" })
            await InvalidAsync(await ActAsync(s.Manager, s.CommunityId, id, "fix-by", new { fixBy = bad, version = 2 }), "fixBy");
        await InvalidAsync(await ActAsync(s.Manager, s.CommunityId, id, "fix-by", new { fixBy = Day(30), note = new string('a', 2001) }), "note", "version");
        Assert.Single(Email.Sent);
    }

    // US3-AS3
    [Theory]
    [InlineData("Thank you for fixing it.")]
    [InlineData(null)]
    public async Task Closing_SetsTodaysDate_AndEmailsTheNote(string? note)
    {
        var (s, id) = await RecordedAsync();

        var v = await DoneAsync(s.Manager, s.CommunityId, id, "close", new { note, version = 1 });

        Assert.Equal(("closed", Day(0), "closed", note), (Text(v, "status"), Text(v, "closedOn"), Text(Entries(v)[0], "kind"), Text(Entries(v)[0], "text")));
        var mail = Assert.Single(Email.Sent);
        Assert.Contains("closed the violation", mail.Body);
        Assert.Contains(note ?? "nothing more to do", mail.Body);
    }

    // US3-AS4
    [Fact]
    public async Task AClosedViolation_CanOnlyBeReopened_WithAReasonAndADate()
    {
        var (s, id) = await RecordedAsync();
        await DoneAsync(s.Manager, s.CommunityId, id, "close", new { version = 1 });
        Email.Sent.Clear();

        await RefusedAsync(await ActAsync(s.Manager, s.CommunityId, id, "messages", new { id = Guid.NewGuid(), message = "Hi" }), HttpStatusCode.Conflict, "VIOLATION_CLOSED");
        await RefusedAsync(await ActAsync(s.Manager, s.CommunityId, id, "fix-by", new { fixBy = Day(20), version = 2 }), HttpStatusCode.Conflict, "VIOLATION_CLOSED");
        await RefusedAsync(await ActAsync(s.Manager, s.CommunityId, id, "close", new { version = 2 }), HttpStatusCode.Conflict, "VIOLATION_CLOSED");
        await InvalidAsync(await ActAsync(s.Manager, s.CommunityId, id, "reopen", new { version = 2 }), "reason", "fixBy");
        Assert.Empty(Email.Sent);

        var v = await DoneAsync(s.Manager, s.CommunityId, id, "reopen", new { reason = "It fell down again.", fixBy = Day(30), version = 2 });

        Assert.Equal(("open", Day(30), JsonValueKind.Null), (Text(v, "status"), Text(v, "fixBy"), v.GetProperty("closedOn").ValueKind));
        var mail = Assert.Single(Email.Sent);
        Assert.Contains("It fell down again.", mail.Body);
        Assert.Contains(DateOnly.Parse(Day(30)).ToString("MMMM d, yyyy"), mail.Body);
        await RefusedAsync(await ActAsync(s.Manager, s.CommunityId, id, "reopen", new { reason = "Again", fixBy = Day(31), version = 3 }), HttpStatusCode.Conflict, "VIOLATION_CHANGED");
    }

    // US3-AS5, SC-003
    [Fact]
    public async Task TheHistory_NamesTheAuthorAndTimeOfEveryStatusChange_AfterTheyLeaveToo()
    {
        var s = await SetupAsync();
        async Task<(HttpClient Client, string UserId)> ManagerAsync(string name)
        {
            var (userId, email) = await CreateManagerAsync(s.CommunityId);
            await WithDbAsync(async db => { await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(u => u.SetProperty(x => x.FirstName, name).SetProperty(x => x.LastName, "Valdez")); });
            return (await ClientForAsync(email), userId);
        }
        var (ana, bo, cy) = (await ManagerAsync("Ana"), await ManagerAsync("Bo"), await ManagerAsync("Cy"));
        var at = Clock.UtcNow;

        var id = Id(await RecordAsync(ana.Client, s.CommunityId, Violation(s.HomeId)));
        Clock.UtcNow = at.AddMinutes(1);
        await DoneAsync(bo.Client, s.CommunityId, id, "close", new { version = 1 });
        Clock.UtcNow = at.AddMinutes(2);
        await DoneAsync(cy.Client, s.CommunityId, id, "reopen", new { reason = "Still down", fixBy = Day(9), version = 2 });
        await WithDbAsync(async db =>
        {
            await db.CommunityMemberships.Where(m => m.UserId == bo.UserId).ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, MembershipStatus.Inactive));
            await db.Users.Where(u => u.Id == bo.UserId).ExecuteUpdateAsync(u => u.SetProperty(x => x.FirstName, "Someone else"));
        });

        foreach (var (client, path) in new[] { (s.Board, Staff(s.CommunityId, $"/{id}")), (s.Resident, Mine($"/{id}")) })
            Assert.Equal([("reopened", "Cy Valdez", at.AddMinutes(2)), ("closed", "Bo Valdez", at.AddMinutes(1)), ("recorded", "Ana Valdez", at)],
                Entries(await GetJsonAsync(client, path)).Select(e => (Text(e, "kind"), Text(e, "authorName"), e.GetProperty("at").GetDateTimeOffset())));
        Assert.Equal([ana.UserId, bo.UserId, cy.UserId],
            await WithDbAsync(db => db.ViolationEvents.Where(e => e.ViolationId == id).OrderBy(e => e.Number).Select(e => e.AuthorUserId).ToListAsync()));
    }

    // US3-AS6
    [Theory]
    [InlineData("close")]
    [InlineData("fix-by")]
    [InlineData("reopen")]
    public async Task WhatChangedAfterIOpenedIt_StopsMyChange(string action)
    {
        var (s, id) = await RecordedAsync();
        var opened = 1;
        if (action == "reopen")
        {
            await DoneAsync(s.Manager, s.CommunityId, id, "close", new { version = 1 });
            await DoneAsync(s.Manager, s.CommunityId, id, "reopen", new { reason = "Oops", fixBy = Day(20), version = 2 });
            await DoneAsync(s.Manager, s.CommunityId, id, "close", new { version = 3 });
            opened = 2;
        }
        else
            (await s.Resident.PostAsync(Mine($"/{id}/replies"), Form(new() { ["id"] = Guid.NewGuid().ToString(), ["message"] = "Wait" }))).EnsureSuccessStatusCode();
        var before = await GetJsonAsync(s.Manager, Staff(s.CommunityId, $"/{id}"));

        await RefusedAsync(await ActAsync(s.Manager, s.CommunityId, id, action, new { fixBy = Day(25), reason = "R", version = opened }), HttpStatusCode.Conflict, "VIOLATION_CHANGED");

        Assert.Equal(before.GetRawText(), (await GetJsonAsync(s.Manager, Staff(s.CommunityId, $"/{id}"))).GetRawText());
    }

    // US3-AS7
    [Fact]
    public async Task TwoManagersClosingAtOnce_CloseItOnce()
    {
        var (s, id) = await RecordedAsync();
        var second = await ClientForAsync((await CreateManagerAsync(s.CommunityId)).Email);

        _lock.WaitForBoth();
        var answers = await Task.WhenAll(ActAsync(s.Manager, s.CommunityId, id, "close", new { version = 1 }), ActAsync(second, s.CommunityId, id, "close", new { version = 1 }));

        Assert.True(_lock.BothArrived);
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        Assert.Equal(["closed", "recorded"], Kinds(await GetJsonAsync(s.Board, Staff(s.CommunityId, $"/{id}"))));
        Assert.Single(Email.Sent);
    }

    // US3-AS8
    [Fact]
    public async Task AnEmailThatFailed_IsShownAtItsEntry()
    {
        var (s, id) = await RecordedAsync();
        Email.RejectSends = true;
        var v = await DoneAsync(s.Manager, s.CommunityId, id, "messages", new { id = Guid.NewGuid(), message = "Any news?" });
        Assert.Equal(["failed", "sent"], Entries(v).Select(e => Text(e, "email")));
    }

    public enum Caller { BoardMember, Accountant, CompanyAdministrator, Resident, ManagerElsewhere, ManagerWhoseRoleEnds }

    // US1-AS7, US1-AS8, FR-001. The last one loses the role between asking and the lock.
    [Theory]
    [InlineData(Caller.BoardMember)]
    [InlineData(Caller.Accountant)]
    [InlineData(Caller.CompanyAdministrator)]
    [InlineData(Caller.Resident)]
    [InlineData(Caller.ManagerElsewhere)]
    [InlineData(Caller.ManagerWhoseRoleEnds)]
    public async Task OnlyAManagerOfTheCommunity_ChangesAnything(Caller who)
    {
        var (s, id) = await RecordedAsync();
        var client = who switch
        {
            Caller.BoardMember => s.Board,
            Caller.Accountant => await ClientForAsync((await CreateStaffAsync(s.CommunityId, CommunityRole.Accountant)).Email),
            Caller.CompanyAdministrator => await ClientForAsync((await CreateCompanyAdminAsync(s.CompanyId)).Email),
            Caller.Resident => s.Resident,
            Caller.ManagerElsewhere => (await SetupAsync()).Manager,
            _ => s.Manager,
        };
        foreach (var action in new[] { "messages", "fix-by", "close", "reopen" })
        {
            if (who == Caller.ManagerWhoseRoleEnds)
            {
                await SetRoleAsync(s, MembershipStatus.Active);
                _lock.Once = () => SetRoleAsync(s, MembershipStatus.Inactive);
            }
            await RefusedAsync(await ActAsync(client, s.CommunityId, id, action, new { id = Guid.NewGuid(), message = "M", reason = "R", fixBy = Day(20), version = 1 }),
                HttpStatusCode.Forbidden, "FORBIDDEN");
        }
        Assert.Equal(["recorded"], Kinds(await GetJsonAsync(s.Board, Staff(s.CommunityId, $"/{id}"))));
        Assert.Empty(Email.Sent);
    }

    private Task SetRoleAsync(Setup s, MembershipStatus status) => WithDbAsync(async db =>
    {
        await db.CommunityMemberships.Where(m => m.UserId == s.ManagerId).ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, status));
    });

    // US1-AS8: another community's violation under my own address.
    [Fact]
    public async Task AnotherCommunitysViolation_CantBeChangedFromMine()
    {
        var (s, id) = await RecordedAsync();
        var other = await SetupAsync();
        await RefusedAsync(await ActAsync(other.Manager, other.CommunityId, id, "close", new { version = 1 }), HttpStatusCode.Forbidden, "FORBIDDEN");
        Assert.Equal("open", Text(await GetJsonAsync(s.Manager, Staff(s.CommunityId, $"/{id}")), "status"));
    }

    // Edge case: a violation from before 041 has no history and no rule, and works like any other.
    [Fact]
    public async Task AnOldViolation_CanBeFollowedThrough()
    {
        var s = await SetupAsync();
        var old = Guid.NewGuid();
        await WithDbAsync(async db =>
        {
            db.Violations.Add(new Violation { Id = old, CommunityId = s.CommunityId, PropertyId = s.HomeId, Title = "Old one" });
            await db.SaveChangesAsync();
        });
        await DoneAsync(s.Manager, s.CommunityId, old, "fix-by", new { fixBy = Day(10), version = 0 });
        var v = await DoneAsync(s.Manager, s.CommunityId, old, "close", new { version = 1 });
        Assert.Equal(["closed", "fixByChanged"], Kinds(v));
        Assert.Equal(2, Email.Sent.Count);
    }

    // FR-003: two writers can't take the same step, whatever the code does.
    [Fact]
    public async Task TheDatabase_RefusesASecondEntryForOneStep()
    {
        var (s, id) = await RecordedAsync();
        await Assert.ThrowsAsync<DbUpdateException>(() => WithDbAsync(async db =>
        {
            db.ViolationEvents.Add(new ViolationEvent { Id = Guid.NewGuid(), ViolationId = id, Number = 1, Kind = ViolationEventKind.Closed, AuthorUserId = s.ManagerId });
            await db.SaveChangesAsync();
        }));
    }
}
