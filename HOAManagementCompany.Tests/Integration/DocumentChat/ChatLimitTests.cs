using System.Net;
using System.Net.Http.Json;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.DocumentChat;

/// <summary>US2: what the chat may cost, and US3: who may use it.</summary>
public class ChatLimitTests(TestDatabaseFixture fixture) : ChatTestBase(fixture)
{
    // US2-S1 and the US2 Independent Test
    [Fact]
    public async Task ThePersonsDay_EndsAtTheLimit_AndStartsAgainAtMidnight()
    {
        Limits = o => o.QuestionsPerPersonPerDay = 2;
        Clock.UtcNow = new DateTimeOffset(Clock.UtcNow.UtcDateTime.Date.AddHours(20), TimeSpan.Zero);
        var (community, board, _) = await BoardMemberAsync();
        Assert.Equal(1, (await ToldAsync(await AskAsync(board, community)))[^1].Data.GetProperty("leftToday").GetInt32());
        Assert.Equal(0, (await ToldAsync(await AskAsync(board, community)))[^1].Data.GetProperty("leftToday").GetInt32());

        await AssertRefusedAsync(await AskAsync(board, community), HttpStatusCode.TooManyRequests, "PERSON_LIMIT");

        Assert.Equal(2, Claude.Requests.Count);
        var state = await JsonAsync(await board.GetAsync(Chat(community)));
        Assert.Equal("PersonLimit", state.GetProperty("blocked").GetString());
        Assert.Equal(Clock.UtcNow.AddHours(4), state.GetProperty("resetsAt").GetDateTimeOffset());

        Clock.UtcNow = Clock.UtcNow.AddHours(4);
        await ToldAsync(await AskAsync(board, community));
    }

    // US2-S2
    [Fact]
    public async Task TheCommunitysMonth_EndsForEveryoneThere_AndNobodyElse()
    {
        Limits = o => o.QuestionsPerCommunityPerMonth = 1;
        var (community, board, _) = await BoardMemberAsync();
        var (other, otherBoard, _) = await BoardMemberAsync();
        var (manager, _) = await CreateManagerAsync(community);
        await ToldAsync(await AskAsync(board, community));

        var refused = await AskAsync(PortalFor(manager), community);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        var body = await JsonAsync(refused);
        Assert.Equal("COMMUNITY_LIMIT", Code(body));
        Assert.Contains("Your community has used its questions for this month", body.GetProperty("message").GetString());
        await ToldAsync(await AskAsync(otherBoard, other));
        Assert.Equal(2, Claude.Requests.Count);

        var state = await JsonAsync(await board.GetAsync(Chat(community)));
        var month = new DateTimeOffset(Clock.UtcNow.Year, Clock.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(month.AddMonths(1), state.GetProperty("resetsAt").GetDateTimeOffset());
        Clock.UtcNow = month.AddMonths(1);
        await ToldAsync(await AskAsync(board, community));
    }

    // US2-S3, SC-002
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SimultaneousQuestions_CannotShareTheLastOne(bool samePerson)
    {
        Limits = o => { o.QuestionsPerPersonPerDay = samePerson ? 1 : 100; o.QuestionsPerCommunityPerMonth = samePerson ? 100 : 1; };
        var (community, board, _) = await BoardMemberAsync();
        var (second, _, _) = await BoardMemberAsync();
        var (userId, _) = await CreateStaffAsync(community, CommunityRole.BoardMember);
        // One person in two communities, or two people in one.
        if (samePerson)
            await AddMembershipAsync(userId, second);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => samePerson
            ? AskAsync(PortalFor(userId), i % 2 == 0 ? community : second)
            : AskAsync(i % 2 == 0 ? board : PortalFor(userId), community)));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(5, results.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        Assert.Single(Claude.Requests);
    }

    private Task AddMembershipAsync(string userId, Guid community) => WithDbAsync(async db =>
    {
        db.CommunityMemberships.Add(new Domain.Entities.CommunityMembership
        {
            Id = Guid.NewGuid(), UserId = userId, CommunityId = community, Role = CommunityRole.BoardMember, Status = MembershipStatus.Active,
        });
        await db.SaveChangesAsync();
    });

    // US2-S4
    [Fact]
    public async Task AQuestionTheAiNeverStarted_DoesNotCount_ButOneItStartedDoes()
    {
        Limits = o => o.QuestionsPerPersonPerDay = 1;
        var (community, board, _) = await BoardMemberAsync();
        Claude.Fails().Uses(("search", new { query = "gazebo" })).Fails();

        Assert.Equal("problem", (await ToldAsync(await AskAsync(board, community)))[^1].Event);
        Assert.Equal("problem", (await ToldAsync(await AskAsync(board, community)))[^1].Event);
        await AssertRefusedAsync(await AskAsync(board, community), HttpStatusCode.TooManyRequests, "PERSON_LIMIT");

        Assert.Equal([DocumentChatOutcome.Failed, DocumentChatOutcome.Interrupted], (await UsagesAsync(community)).Select(u => u.Outcome).OrderByDescending(o => o));
    }

    // US2-S5
    [Fact]
    public async Task AnAnsweredQuestion_LeavesOneRecordOfItsCost()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (userId, _) = await CreateStaffAsync(community, CommunityRole.Accountant);
        Claude.Uses(("catalog", new { }), ("search", new { query = "x" })).Says("Nothing.");

        await ToldAsync(await AskAsync(PortalFor(userId), community));

        var usage = Assert.Single(await UsagesAsync(community));
        Assert.Equal((userId, Clock.UtcNow, DocumentChatOutcome.Answered, "claude-opus-5-5", 2), (usage.UserId, usage.AskedAt, usage.Outcome, usage.Model, usage.Lookups));
        // Two AI calls of 100 in, 20 out, 50 read from and 10 written to the cache.
        Assert.Equal((200L, 40L, 100L, 20L), (usage.InputTokens, usage.OutputTokens, usage.CacheReadTokens, usage.CacheWriteTokens));
    }

    // US2-S5: a model that declines partway hands over. Only the second one's lookup runs and goes back, and both are counted.
    [Fact]
    public async Task WhenAnotherModelTakesOver_TheAnswerGoesOn_AndBothAreCounted()
    {
        var (community, board, _) = await BoardMemberAsync();
        Claude.HandsOver("claude-opus-4-8", "search", new { query = "x" }).Fails();

        await ToldAsync(await AskAsync(board, community));

        var echoed = Claude.Requests[1].GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["text", "fallback", "thinking", "tool_use"], echoed[^2].GetProperty("content").EnumerateArray().Select(b => b.GetProperty("type").GetString()));
        Assert.Equal("toolu_kept", Assert.Single(echoed[^1].GetProperty("content").EnumerateArray()).GetProperty("tool_use_id").GetString());
        var usage = Assert.Single(await UsagesAsync(community));
        Assert.Equal(("claude-opus-4-8", 1), (usage.Model, usage.Lookups));
        Assert.Equal((210L, 27L, 50L, 10L), (usage.InputTokens, usage.OutputTokens, usage.CacheReadTokens, usage.CacheWriteTokens));
    }

    // US2-S6
    [Fact]
    public async Task AtTheLookupLimit_TheAiMustAnswer()
    {
        Limits = o => o.MaxLookups = 2;
        var (community, board, _) = await BoardMemberAsync();
        Claude.Uses(("search", new { query = "one" })).Uses(("search", new { query = "gazebo" }), ("search", new { query = "gazebo" })).Says("Here is what I found.");

        var told = await ToldAsync(await AskAsync(board, community));

        Assert.Equal(2, told.Count(t => t.Event == "lookup"));
        Assert.Equal("Here is what I found.", TextOf(told));
        Assert.Equal(["auto", "auto", "none"], Claude.Requests.Select(r => r.GetProperty("tool_choice").GetProperty("type").GetString()));
        Assert.Contains("No lookups are left", ToolResults(Claude.Requests[^1]));
        Assert.Equal(2, Assert.Single(await UsagesAsync(community)).Lookups);
    }

    // US2-S7
    [Theory]
    [InlineData(false, "sk-ant-test")]
    [InlineData(true, "unset")]
    [InlineData(true, null)]
    public async Task SwitchedOffOrWithoutAKey_ItSaysSo_AndRefuses(bool enabled, string? key)
    {
        Limits = o => o.Enabled = enabled;
        ApiKey = key;
        var (community, board, _) = await BoardMemberAsync();

        var state = await JsonAsync(await board.GetAsync(Chat(community)));

        Assert.False(state.GetProperty("available").GetBoolean());
        Assert.Equal("Unavailable", state.GetProperty("blocked").GetString());
        await AssertRefusedAsync(await AskAsync(board, community), HttpStatusCode.ServiceUnavailable, "CHAT_UNAVAILABLE");
        Assert.Empty(Claude.Requests);
    }

    // US3-S1, S2, S3 and the US3 Independent Test
    [Fact]
    public async Task Owners_AreLeftOut_UntilTheirOwnBoardLetsThemIn()
    {
        var (community, board, _) = await BoardMemberAsync();
        var (elsewhere, _, _) = await BoardMemberAsync();
        var owner = PortalFor((await CreateResidentAsync(await CreatePropertyAsync(community))).UserId);
        var otherOwner = PortalFor((await CreateResidentAsync(await CreatePropertyAsync(elsewhere))).UserId);

        var before = await JsonAsync(await owner.GetAsync(Chat(community)));
        Assert.Equal("OwnersNotIncluded", before.GetProperty("blocked").GetString());
        Assert.False(before.GetProperty("canManage").GetBoolean());
        await AssertRefusedAsync(await AskAsync(owner, community), HttpStatusCode.Forbidden, "OWNERS_NOT_INCLUDED");

        var changed = await JsonAsync(await board.PutAsJsonAsync($"{Chat(community)}/owners", new { enabled = true }));
        Assert.True(changed.GetProperty("ownersCanAsk").GetBoolean());

        await ToldAsync(await AskAsync(owner, community));
        await AssertRefusedAsync(await AskAsync(otherOwner, elsewhere), HttpStatusCode.Forbidden, "OWNERS_NOT_INCLUDED");
        await AssertRefusedAsync(await AskAsync(otherOwner, community), HttpStatusCode.Forbidden, "FORBIDDEN");
        var state = await JsonAsync(await board.GetAsync(Chat(community)));
        Assert.Equal((1, 500), (state.GetProperty("usedThisMonth").GetInt32(), state.GetProperty("monthlyLimit").GetInt32()));
        // What the community spends isn't shown to owners.
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await JsonAsync(await owner.GetAsync(Chat(community)))).GetProperty("usedThisMonth").ValueKind);

        await board.PutAsJsonAsync($"{Chat(community)}/owners", new { enabled = false });
        await AssertRefusedAsync(await AskAsync(owner, community), HttpStatusCode.Forbidden, "OWNERS_NOT_INCLUDED");
    }

    // US3-S4
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AccountantsAndOwners_CannotChangeTheSetting(bool accountant)
    {
        var (community, board, _) = await BoardMemberAsync();
        var userId = accountant ? (await CreateStaffAsync(community, CommunityRole.Accountant)).UserId
            : (await CreateResidentAsync(await CreatePropertyAsync(community))).UserId;

        await AssertRefusedAsync(await PortalFor(userId).PutAsJsonAsync($"{Chat(community)}/owners", new { enabled = true }), HttpStatusCode.Forbidden, "FORBIDDEN");

        Assert.False((await JsonAsync(await board.GetAsync(Chat(community)))).GetProperty("ownersCanAsk").GetBoolean());
    }

    // FR-002: an archived community's documents can't be read, so it says so instead of failing.
    [Fact]
    public async Task AnArchivedCommunity_SaysSo_ToItsStaffAndOwners()
    {
        var (community, board, _) = await BoardMemberAsync();
        await OpenToOwnersAsync(community);
        var owner = PortalFor((await CreateResidentAsync(await CreatePropertyAsync(community))).UserId);
        var (_, stranger, _) = await BoardMemberAsync();
        await WithDbAsync(db => db.Communities.Where(c => c.Id == community).ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CommunityStatus.Archived)));

        foreach (var client in new[] { board, owner })
        {
            await AssertRefusedAsync(await client.GetAsync(Chat(community)), HttpStatusCode.Conflict, "COMMUNITY_ARCHIVED");
            await AssertRefusedAsync(await AskAsync(client, community), HttpStatusCode.Conflict, "COMMUNITY_ARCHIVED");
        }
        await AssertRefusedAsync(await stranger.GetAsync(Chat(community)), HttpStatusCode.Forbidden, "FORBIDDEN");
        Assert.Empty(Claude.Requests);
    }

    // FR-002: nobody else, and a community they have nothing to do with looks like a missing one.
    [Fact]
    public async Task AStranger_LearnsNothing()
    {
        var (community, _, _) = await BoardMemberAsync();
        var (_, stranger, _) = await BoardMemberAsync();

        foreach (var id in new[] { community, Guid.NewGuid() })
        {
            await AssertRefusedAsync(await stranger.GetAsync(Chat(id)), HttpStatusCode.Forbidden, "FORBIDDEN");
            await AssertRefusedAsync(await AskAsync(stranger, id), HttpStatusCode.Forbidden, "FORBIDDEN");
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await AskAsync(Client, community)).StatusCode);
        Assert.Empty(Claude.Requests);
    }
}
