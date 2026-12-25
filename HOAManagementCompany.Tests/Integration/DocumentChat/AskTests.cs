using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.DocumentChat;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.AiConnections;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.DocumentChat;

/// <summary>US1: asking a question and getting an answer that can be checked.</summary>
public partial class AskTests(TestDatabaseFixture fixture) : ChatTestBase(fixture)
{
    [GeneratedRegex(@"\[D(\d+)")]
    private static partial Regex Citation();

    // US1-S1 and the US1 Independent Test (server side)
    [Fact]
    public async Task AQuestion_ShowsTheLookups_ThenStreamsTheAnswer()
    {
        var (community, board, document) = await BoardMemberAsync();
        var answer = $"The gazebo closes at dusk [D{document.ReferenceNumber} p.1].";
        Claude.Uses(("search", new { query = "gazebo hours" })).Uses(("read_document", new { documentId = $"D{document.ReferenceNumber}" })).Says(answer);

        var told = await ToldAsync(await AskAsync(board, community));

        Assert.Equal(["lookup", "lookup", "text", "text", "done"], told.Select(t => t.Event));
        Assert.Equal(("search", "gazebo hours"), (told[0].Data.GetProperty("tool").GetString(), told[0].Data.GetProperty("detail").GetString()));
        Assert.Equal(("read_document", $"D{document.ReferenceNumber}"), (told[1].Data.GetProperty("tool").GetString(), told[1].Data.GetProperty("detail").GetString()));
        Assert.Equal(answer, TextOf(told));
        Assert.Equal(29, told[^1].Data.GetProperty("leftToday").GetInt32());
        Assert.False(told[^1].Data.GetProperty("cutShort").GetBoolean());
        Assert.Contains("The gazebo closes at dusk.", ToolResults(Claude.Requests[2]));
    }

    // FR-001: what the AI is offered, and in an order that can be cached.
    [Fact]
    public async Task TheAi_GetsTheSameToolsAndRulesAsAConnectedAi()
    {
        var (community, userId, document) = await ResidentWithDocumentAsync();
        await OpenToOwnersAsync(community);
        await ToldAsync(await AskAsync(PortalFor(userId), community));
        await using var mcp = await McpAsync((await ConnectAsync(userId)).Access);

        var request = Assert.Single(Claude.Requests);
        var offered = request.GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);
        var connected = await mcp.ListToolsAsync();

        Assert.Equal(connected.Select(t => t.Name).Order(), offered.Keys.Order());
        foreach (var tool in connected)
        {
            var mine = offered[tool.Name];
            Assert.Equal(tool.Description, mine.GetProperty("description").GetString());
            var theirs = tool.JsonSchema.GetProperty("properties").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetProperty("description").GetString());
            Assert.Equal(theirs, mine.GetProperty("input_schema").GetProperty("properties").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetProperty("description").GetString()));
        }
        var system = Assert.Single(request.GetProperty("system").EnumerateArray());
        Assert.StartsWith(mcp.ServerInstructions!, system.GetProperty("text").GetString());
        Assert.Equal("ephemeral", system.GetProperty("cache_control").GetProperty("type").GetString());
        // Nothing about the person or their documents is in the shared, cached part.
        Assert.DoesNotContain($"D{document.ReferenceNumber}]", system.GetRawText());
        Assert.Contains($"[D{document.ReferenceNumber}]", Claude.LastMessages);
        Assert.Equal("auto", request.GetProperty("tool_choice").GetProperty("type").GetString());
    }

    public static TheoryData<McpToolTests.Caller, string> Matrix() => McpToolTests.Matrix();

    // US1-S3, SC-001
    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task EachRole_GetsExactlyItsOwnDocuments_FromEveryTool(McpToolTests.Caller caller, string tool)
    {
        var company = await CreateCompanyAsync();
        var community = await CreateCommunityInAsync(company);
        await OpenToOwnersAsync(community);
        var elsewhere = await CreateCommunityInAsync(await CreateCompanyAsync());
        var numbers = new Dictionary<DocumentVisibility, int>();
        foreach (var visibility in Enum.GetValues<DocumentVisibility>())
        {
            var document = await AddDocumentAsync(community, visibility, "The gazebo is here.");
            numbers[visibility] = document.ReferenceNumber;
            await AddRowAsync(community, $"Gazebo {visibility}", document, visibility);
        }
        var other = await AddDocumentAsync(elsewhere, DocumentVisibility.Owner, "The gazebo is elsewhere.");
        var outside = other.ReferenceNumber;
        await AddRowAsync(elsewhere, "Gazebo elsewhere", other);
        var userId = caller switch
        {
            McpToolTests.Caller.Resident => (await CreateResidentAsync(await CreatePropertyAsync(community))).UserId,
            McpToolTests.Caller.Accountant => (await CreateStaffAsync(community, CommunityRole.Accountant)).UserId,
            McpToolTests.Caller.BoardMember => (await CreateStaffAsync(community, CommunityRole.BoardMember)).UserId,
            McpToolTests.Caller.CommunityManager => (await CreateManagerAsync(community)).UserId,
            _ => (await CreateCompanyAdminAsync(company)).UserId,
        };
        DocumentVisibility[] expected = caller switch
        {
            McpToolTests.Caller.Resident or McpToolTests.Caller.Accountant => [DocumentVisibility.Owner],
            McpToolTests.Caller.BoardMember => [DocumentVisibility.Owner, DocumentVisibility.Board],
            _ => [DocumentVisibility.Owner, DocumentVisibility.Board, DocumentVisibility.Manager],
        };
        if (tool == "read_document")
            Claude.Uses(numbers.Values.Append(outside).Select(n => (tool, (object)new { documentId = $"D{n}" })).ToArray());
        else
            Claude.Uses((tool, tool switch
            {
                "search" => new { query = "gazebo", limit = 25 },
                "who_is_responsible" => new { item = "gazebo" },
                _ => new { },
            }));

        await ToldAsync(await AskAsync(PortalFor(userId), community));

        // Everything the AI was ever sent: the tool results and the list it starts with.
        var results = Citation().Matches(ToolResults(Claude.Requests[^1])).Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
        var everything = Citation().Matches(Claude.LastMessages).Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
        Assert.Equal(expected.Select(v => numbers[v]).Order(), results.Order());
        Assert.Equal(expected.Select(v => numbers[v]).Order(), everything.Order());
        Assert.DoesNotContain("elsewhere", Claude.LastMessages);
    }

    // US1-S3: hidden and missing look the same to the AI.
    [Fact]
    public async Task AHiddenDocument_AnswersLikeAMissingOne()
    {
        var (community, userId, _) = await ResidentWithDocumentAsync();
        await OpenToOwnersAsync(community);
        var hidden = await AddDocumentAsync(community, DocumentVisibility.Board, "Secret.");
        Claude.Uses(("read_document", new { documentId = $"D{hidden.ReferenceNumber}" }), ("read_document", new { documentId = "D2000000000" }));

        await ToldAsync(await AskAsync(PortalFor(userId), community));

        var results = ToolResults(Claude.Requests[^1]).Split('\n');
        Assert.Equal(2, results.Length);
        Assert.Equal(results[0], results[1]);
        Assert.Contains("no document with that number", results[0]);
    }

    // Edge case: access that ends mid-conversation.
    [Fact]
    public async Task AccessThatEnds_IsGoneAtTheNextLookup()
    {
        var (community, _, _) = await BoardMemberAsync();
        var (userId, _) = await CreateStaffAsync(community, CommunityRole.BoardMember);
        await CreateResidentLinkAsync(userId, community);
        await OpenToOwnersAsync(community);
        var contract = await AddDocumentAsync(community, DocumentVisibility.Board, "The pergola contract.");
        await WithDbAsync(db => db.CommunityMemberships.Where(m => m.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.EndDate, Today.AddDays(-1))));
        Claude.Uses(("search", new { query = "pergola" }));

        await ToldAsync(await AskAsync(PortalFor(userId), community, "And the pergola?", new { question = "Which contracts are there?", answer = $"One [D{contract.ReferenceNumber} p.1]." }));

        Assert.StartsWith("No page matches", ToolResults(Claude.Requests[^1]));
    }

    private async Task CreateResidentLinkAsync(string userId, Guid community) => await LinkResidentAsync(userId, await CreatePropertyAsync(community));

    // US1-S4
    [Fact]
    public async Task AFollowUp_CarriesTheConversation_AndANewOneDoesNot()
    {
        var (community, board, _) = await BoardMemberAsync();

        await ToldAsync(await AskAsync(board, community, "And in winter?", new { question = "When does the gazebo close?", answer = "At dusk [D1 p.1]." }));
        await ToldAsync(await AskAsync(board, community, "Who mows the lawn?"));

        var messages = Claude.Requests[0].GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["user", "assistant", "user"], messages.Select(m => m.GetProperty("role").GetString()));
        Assert.Contains("When does the gazebo close?", messages[0].GetRawText());
        Assert.Contains("At dusk [D1 p.1].", messages[1].GetRawText());
        Assert.Contains("And in winter?", messages[2].GetRawText());
        Assert.Single(Claude.Requests[1].GetProperty("messages").EnumerateArray());
        Assert.DoesNotContain("winter", Claude.LastMessages);
    }

    // The API ties the AI's reasoning to the exact messages before it.
    [Fact]
    public async Task WithinOneQuestion_MessagesOnlyGrow_AndReasoningIsSentBackUnchanged()
    {
        var (community, board, _) = await BoardMemberAsync();
        Claude.Uses(("search", new { query = "gazebo" })).Uses(("catalog", new { }));

        await ToldAsync(await AskAsync(board, community));

        var sent = Claude.Requests.Select(r => r.GetProperty("messages").EnumerateArray().Select(m => m.GetRawText()).ToList()).ToList();
        Assert.Equal([1, 3, 5], sent.Select(m => m.Count));
        Assert.Equal(sent[0], sent[1][..1]);
        Assert.Equal(sent[1], sent[2][..3]);
        Assert.Contains("\"signature\":\"signed\"", sent[1][1]);
        Assert.Contains("toolu_1", sent[1][2]);
    }

    // Edge case: a very long conversation
    [Fact]
    public async Task ALongConversation_LosesItsOldestTurns_AndSaysSo()
    {
        Limits = o => o.MaxHistoryCharacters = 100;
        var (community, board, _) = await BoardMemberAsync();

        var told = await ToldAsync(await AskAsync(board, community, "Third?",
            new { question = "First?", answer = new string('a', 90) }, new { question = "Second?", answer = "Two." }));

        Assert.True(told[^1].Data.GetProperty("historyShortened").GetBoolean());
        Assert.DoesNotContain("First?", Claude.LastMessages);
        Assert.Contains("Second?", Claude.LastMessages);
    }

    // US1-S5
    [Theory]
    [InlineData("fails", "CHAT_FAILED")]
    [InlineData("declines", "CHAT_DECLINED")]
    [InlineData("hangs", "CHAT_TIMEOUT")]
    public async Task WhenTheAiCannotAnswer_ThePageIsToldPlainly(string how, string code)
    {
        Limits = o => o.TimeLimitSeconds = 2;
        var (community, board, _) = await BoardMemberAsync();
        _ = how switch { "fails" => Claude.Fails(), "declines" => Claude.Says("", "refusal"), _ => Claude.Hangs() };

        var last = (await ToldAsync(await AskAsync(board, community)))[^1];

        Assert.Equal("problem", last.Event);
        Assert.Equal(code, last.Data.GetProperty("code").GetString());
        Assert.NotEmpty(last.Data.GetProperty("message").GetString()!);
        Assert.Equal("done", (await ToldAsync(await AskAsync(board, community)))[^1].Event);
    }

    // US1-S6
    [Fact]
    public async Task StoppingAnAnswer_StopsTheAiCall()
    {
        var (community, board, _) = await BoardMemberAsync();
        Claude.Hangs();
        using var stop = new CancellationTokenSource();
        using var request = new HttpRequestMessage(HttpMethod.Post, Chat(community)) { Content = System.Net.Http.Json.JsonContent.Create(new { question = "When?" }) };
        using var res = await board.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        await using var body = await res.Content.ReadAsStreamAsync();
        Assert.NotEqual(0, await body.ReadAsync(new byte[1024]));

        res.Dispose();

        await Claude.Dropped.Task.WaitAsync(TimeSpan.FromSeconds(20));
        for (var i = 0; i < 100 && (await UsagesAsync(community))[0].Outcome == DocumentChatOutcome.Started; i++)
            await Task.Delay(50);
        var usage = Assert.Single(await UsagesAsync(community));
        Assert.Equal(DocumentChatOutcome.Stopped, usage.Outcome);
        // What the AI had reported by then is recorded, because it is billed.
        Assert.Equal((100L, 1L, 50L, 10L), (usage.InputTokens, usage.OutputTokens, usage.CacheReadTokens, usage.CacheWriteTokens));
    }

    // US2-S4: the page asks what is left as soon as it hears that a question failed, and it must not count.
    [Fact]
    public async Task AFailedQuestion_IsRecordedBeforeThePageHearsOfIt()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (userId, _) = await CreateStaffAsync(community, CommunityRole.BoardMember);
        var usage = new DocumentChatUsage { Id = Guid.NewGuid(), CommunityId = community, UserId = userId, AskedAt = Clock.UtcNow, Outcome = DocumentChatOutcome.Started, Model = "x" };
        await WithDbAsync(async db => { db.DocumentChatUsages.Add(usage); await db.SaveChangesAsync(); });
        Claude.Fails();
        using var scope = NewScope();

        await using var events = scope.ServiceProvider.GetRequiredService<DocumentChatService>()
            .AnswerAsync(usage, 1, "Juniper Flats", "When?", [], default).GetAsyncEnumerator();
        Assert.True(await events.MoveNextAsync());

        Assert.IsType<ChatProblem>(events.Current);
        Assert.Equal(DocumentChatOutcome.Failed, (await UsagesAsync(community)).Single().Outcome);
    }

    // FR-003: Cloudflare drops a response that stays silent.
    [Fact]
    public async Task WhileTheAiThinks_TheConnectionIsKeptOpen()
    {
        Limits = o => { o.TimeLimitSeconds = 4; o.KeepAliveSeconds = 1; };
        var (community, board, _) = await BoardMemberAsync();
        Claude.Hangs();

        var body = await (await AskAsync(board, community)).Content.ReadAsStringAsync();

        Assert.Contains("\n\n: waiting\n\n", body);
        Assert.Contains("CHAT_TIMEOUT", body);
    }

    // US1-S7, FR-006
    [Fact]
    public async Task NothingSaid_IsLoggedTracedOrStored()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (userId, _) = await CreateStaffAsync(community, CommunityRole.BoardMember);
        await AddDocumentAsync(community, DocumentVisibility.Owner, "Quillwort beds are watered at dawn.");
        Claude.Uses(("search", new { query = "quillwort" })).Says("Vermilion answer.").Fails();

        await ToldAsync(await AskAsync(PortalFor(userId), community, "Marmalade question?", new { question = "Periwinkle earlier?", answer = "Saffron reply." }));
        await ToldAsync(await AskAsync(PortalFor(userId), community, "Marmalade question?"));

        var lines = LogSink.Events.Select(e => e.RenderMessage() + string.Concat(e.Properties.Values.Select(v => v.ToString())) + e.Exception).ToList();
        Assert.Contains(lines, l => l.Contains("KnowledgeRead") && l.Contains(userId) && l.Contains("Chat"));
        Assert.Contains(lines, l => l.Contains("DocumentChatQuestion") && l.Contains(userId));
        Assert.Contains(lines, l => l.Contains("DocumentChatFailed"));
        var rows = JsonSerializer.Serialize((await UsagesAsync(community)).Select(u => new { u.Model, u.UserId, Outcome = u.Outcome.ToString() }));
        foreach (var word in new[] { "quillwort", "vermilion", "marmalade", "periwinkle", "saffron" })
        {
            Assert.DoesNotContain(lines, l => l.Contains(word, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(ExportedSpans, s => s.TagObjects.Any(t => t.Value?.ToString()?.Contains(word, StringComparison.OrdinalIgnoreCase) == true
                                                                          && t.Key is not ("db.statement" or "db.query.text")));
            Assert.DoesNotContain(word, rows, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("  ", "QUESTION_REQUIRED")]
    [InlineData(null, "QUESTION_TOO_LONG")]
    public async Task AnEmptyOrHugeQuestion_IsRefusedBeforeItCounts(string? question, string code)
    {
        var (community, board, _) = await BoardMemberAsync();

        await AssertRefusedAsync(await AskAsync(board, community, question ?? new string('x', 2001)), HttpStatusCode.UnprocessableEntity, code);

        Assert.Empty(await UsagesAsync(community));
    }

    // A tool call the AI got wrong is answered, not thrown.
    [Fact]
    public async Task ABadToolCall_TellsTheAiWhatToSend()
    {
        var (community, board, _) = await BoardMemberAsync();
        Claude.Uses(("search", new { }), ("search", new { query = "gazebo", category = "Recipes" }), ("shred", new { }));

        Assert.Equal("done", (await ToldAsync(await AskAsync(board, community)))[^1].Event);

        var results = ToolResults(Claude.Requests[^1]).Split('\n');
        Assert.Contains("\"query\" is required", results[0]);
        Assert.Contains("Governing, ", results[1]);
        Assert.Contains("no tool named shred", results[2]);
    }
}
