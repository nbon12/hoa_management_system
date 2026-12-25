using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Documents;

/// <summary>036: the responsibility list, from drafting to answers, through the HTTP API and the shared tool.</summary>
public class ResponsibilityTests(TestDatabaseFixture fixture) : DocumentTestBase(fixture)
{
    private const string Upkeep = "3.1 The Association maintains, repairs and replaces the roofs.\n\n3.2 Each owner maintains the windows.";

    private static string Rows(Guid community, string rest = "") => $"/api/v1/communities/{community}/responsibilities{rest}";

    private async Task<(Guid Community, HttpClient Client, string UserId)> BoardAsync(string? name = null)
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync(), name: name);
        var (userId, _) = await CreateStaffAsync(community, CommunityRole.BoardMember);
        return (community, ClientWithToken(MintToken(userId)), userId);
    }

    private static DraftedResponsibility Drafted(string item, string quote, int page = 1, string? association = null) =>
        new(item, ["shingles"], ResponsibleParty.Community, association, ResponsibleParty.Unknown, null, ResponsibleParty.Unknown, null, false, null,
            [new DraftedSource(page, "3.1", quote)]);

    private static object Body(string item, Guid document, int version = 0, int page = 1, string confidence = "Documented", string visibility = "Owner",
        object? maintains = null, object? sources = null) => new
        {
            item, aliases = new[] { "shingles" }, maintains = maintains ?? new { party = "Owner" }, pays = new { party = "City" }, insures = new { party = "Unknown" },
            confidence, visibility, notes = "", version, sources = sources ?? new[] { new { documentId = document, pageNumber = page, section = "3.1" } },
        };

    private static async Task<JsonElement> OkAsync(HttpResponseMessage res, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(res.StatusCode == status, $"{res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return await JsonAsync(res);
    }

    private static async Task<List<string>> ItemsAsync(HttpClient client, Guid community, string status = "Proposed") =>
        (await OkAsync(await client.GetAsync(Rows(community, $"?status={status}")))).GetProperty("items").EnumerateArray()
        .Select(i => i.GetProperty("item").GetString()!).ToList();

    private async Task<IReadOnlyList<KnowledgeResponsibility>> WhoAsync(string userId, string item, string? community = null) =>
        (await KnowledgeAsync(k => k.WhoIsResponsibleAsync(userId, KnowledgeClient.Mcp, item, community))).Items;

    private async Task<string> AnswerAsync(string userId, string item) =>
        KnowledgeText.Responsibility(await KnowledgeAsync(k => k.WhoIsResponsibleAsync(userId, KnowledgeClient.Mcp, item)));

    // ── US1: the AI drafts, a board member decides ──────────────────────────

    // US1-S1, US1-S3 and the US1 Independent Test
    [Fact]
    public async Task Drafting_ProposesRows_ThatAnswerNothingUntilABoardMemberAccepts()
    {
        var (community, client, userId) = await BoardAsync("Juniper Flats");
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, "Nothing of interest here.", Upkeep);
        Converter.Responsibilities = [Drafted("Roofs", "maintains, repairs and replaces the ROOFS", 2, "Juniper Flats")];

        var drafted = await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }));

        Assert.Equal((1, 0, 1, 0), (drafted.GetProperty("added").GetInt32(), drafted.GetProperty("alreadyListed").GetInt32(),
            drafted.GetProperty("pagesRead").GetInt32(), drafted.GetProperty("pagesLeft").GetInt32()));
        // Only the page about upkeep was sent.
        Assert.Equal([2], Converter.ResponsibilityCalls.Single().Pages.Select(p => p.PageNumber));
        var row = (await OkAsync(await client.GetAsync(Rows(community)))).GetProperty("items")[0];
        Assert.Equal(("Proposed", "Documented", true, "Juniper Flats"), (row.GetProperty("status").GetString(), row.GetProperty("confidence").GetString(),
            row.GetProperty("drafted").GetBoolean(), row.GetProperty("maintains").GetProperty("label").GetString()));
        var source = row.GetProperty("sources")[0];
        Assert.Equal((document.ReferenceNumber, 2, "maintains, repairs and replaces the ROOFS"),
            (source.GetProperty("number").GetInt32(), source.GetProperty("pageNumber").GetInt32(), source.GetProperty("excerpt").GetString()));
        Assert.Empty(await WhoAsync(userId, "roof"));

        var accepted = await OkAsync(await client.PostAsJsonAsync(Rows(community, $"/{row.GetProperty("id").GetGuid()}/decision"), new { accept = true, version = 1 }));

        Assert.Equal(("Accepted", "Confirmed", 2), (accepted.GetProperty("status").GetString(), accepted.GetProperty("confidence").GetString(), accepted.GetProperty("version").GetInt32()));
        Assert.False(string.IsNullOrEmpty(accepted.GetProperty("decidedBy").GetString()));
        var boardMember = await WithDbAsync(db => db.Users.Where(u => u.Id == userId).Select(u => (u.FirstName + " " + u.LastName).Trim()).SingleAsync());
        Assert.Equal(boardMember, accepted.GetProperty("decidedBy").GetString());
        Assert.Equal(Clock.UtcNow, accepted.GetProperty("decidedAt").GetDateTimeOffset());
        var answer = Assert.Single(await WhoAsync(userId, "who repairs the shingles?"));
        Assert.Equal(("Roofs", "Juniper Flats", ResponsibilityConfidence.Confirmed), (answer.Item, answer.Maintains, answer.Confidence));
        Assert.Equal([new KnowledgeCitation(document.ReferenceNumber, 2, "3.1")], answer.Sources);
    }

    // US1-S2: "the Association" that the text doesn't settle is left open, never guessed; made-up support is dropped.
    [Fact]
    public async Task WhatTheAiCantBackUp_IsDroppedOrLeftOpen()
    {
        var (community, client, userId) = await BoardAsync("Juniper Flats");
        var document = await AddDocumentAsync(community, DocumentVisibility.Board, Upkeep);
        Converter.Responsibilities =
        [
            Drafted("Roofs", "the association shall insure everything", association: "Some other association"),
            Drafted("Made up", "roofs", page: 9),
        ];

        await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }));

        var row = Assert.Single(await WithDbAsync(db => db.ResponsibilityItems.Include(r => r.Sources).Where(r => r.CommunityId == community).ToListAsync()));
        Assert.Equal("Roofs", row.Item);
        Assert.Equal((ResponsibleParty.Community, (Guid?)null), (row.Maintains, row.MaintainsCommunityId));
        Assert.Null(Assert.Single(row.Sources).Excerpt);
        // As private as the document it came from.
        Assert.Equal(DocumentVisibility.Board, row.Visibility);
        await OkAsync(await client.PostAsJsonAsync(Rows(community, $"/{row.Id}/decision"), new { accept = true, version = 1 }));
        Assert.Contains("don't say which", await AnswerAsync(userId, "roofs"));
    }

    // US1-S2: the AI can only leave "the Association" open if it sees the page that does, whichever part it reads.
    [Theory]
    [InlineData("1.3 \"Association\" means the Master Association or a Neighborhood Association, as the context requires.")]
    [InlineData("**Association** shall mean the corporation named above.")]
    [InlineData("Juniper Master, Inc. (the “Association”) was formed in 1990.")]
    public async Task ThePageThatDefinesTheAssociation_GoesWithEveryPart(string definition)
    {
        var (community, client, _) = await BoardAsync("Juniper Flats");
        var upkeep = "The Association maintains the paths. " + new string('x', 30_000);
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, definition, "The Association met on Tuesday.", upkeep, upkeep);

        var drafted = await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }));

        Assert.Equal(["1,3", "1,4"], Converter.ResponsibilityCalls.Select(c => string.Join(',', c.Pages.Select(p => p.PageNumber))).Order());
        Assert.Equal((3, 0), (drafted.GetProperty("pagesRead").GetInt32(), drafted.GetProperty("pagesLeft").GetInt32()));
    }

    // US1-S4
    [Fact]
    public async Task ARejectedRow_IsKept_AndNotProposedAgain()
    {
        var (community, client, userId) = await BoardAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        var row = await AddRowAsync(community, "Roofs & Siding", document, status: ResponsibilityStatus.Proposed);
        await OkAsync(await client.PostAsJsonAsync(Rows(community, $"/{row.Id}/decision"), new { accept = false, version = 1 }));
        Converter.Responsibilities = [Drafted("roofs and siding", "roofs")];

        var drafted = await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }));

        Assert.Equal((0, 1), (drafted.GetProperty("added").GetInt32(), drafted.GetProperty("alreadyListed").GetInt32()));
        Assert.Contains("Roofs & Siding", Converter.ResponsibilityCalls.Single().AlreadyListed);
        Assert.Empty(await ItemsAsync(client, community));
        Assert.Equal(["Roofs & Siding"], await ItemsAsync(client, community, "Rejected"));
        Assert.Empty(await WhoAsync(userId, "roofs"));
    }

    // US1-S5
    [Theory]
    [InlineData(CommunityRole.CommunityManager)]
    [InlineData(null)]
    public async Task OnlyABoardMember_CanDecide_OrChangeARowInUse(CommunityRole? role)
    {
        var company = await CreateCompanyAsync();
        var community = await CreateCommunityInAsync(company);
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        var proposed = await AddRowAsync(community, "Roofs", document, status: ResponsibilityStatus.Proposed);
        var inUse = await AddRowAsync(community, "Windows", document);
        var userId = role is null ? (await CreateCompanyAdminAsync(company)).UserId : (await CreateManagerAsync(community)).UserId;
        using var client = ClientWithToken(MintToken(userId));

        var decision = await client.PostAsJsonAsync(Rows(community, $"/{proposed.Id}/decision"), new { accept = true, version = 1 });
        var rejection = await client.PostAsJsonAsync(Rows(community, $"/{proposed.Id}/decision"), new { accept = false, version = 1 });
        var change = await client.PutAsJsonAsync(Rows(community, $"/{inUse.Id}"), Body("Windows", document.Id, version: 1));

        Assert.Equal(HttpStatusCode.Forbidden, decision.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, rejection.StatusCode);
        Assert.Equal(ResponsibilityStatus.Proposed, await WithDbAsync(db => db.ResponsibilityItems.Where(r => r.Id == proposed.Id).Select(r => r.Status).SingleAsync()));
        Assert.Equal("BOARD_MEMBER_REQUIRED", Code(await OkAsync(change, HttpStatusCode.Forbidden)));
        Assert.False((await OkAsync(await client.GetAsync(Rows(community)))).GetProperty("canDecide").GetBoolean());
        // They can still prepare a row for the board.
        var edited = await OkAsync(await client.PutAsJsonAsync(Rows(community, $"/{proposed.Id}"), Body("Roof covering", document.Id, version: 1)));
        Assert.Equal(("Roof covering", "Proposed"), (edited.GetProperty("item").GetString(), edited.GetProperty("status").GetString()));
        Assert.Equal(ResponsibilityStatus.Proposed, await WithDbAsync(db => db.ResponsibilityItems.Where(r => r.Id == proposed.Id).Select(r => r.Status).SingleAsync()));
    }

    // US1-S6
    [Fact]
    public async Task ARowNeedsASource_UnlessItIsCommonPractice()
    {
        var (community, client, _) = await BoardAsync();
        var row = await AddRowAsync(community, "Holiday lights", null, status: ResponsibilityStatus.Proposed);

        var refused = await client.PostAsJsonAsync(Rows(community, $"/{row.Id}/decision"), new { accept = true, version = 1 });
        Assert.Equal("SOURCE_REQUIRED", Code(await OkAsync(refused, HttpStatusCode.UnprocessableEntity)));

        await OkAsync(await client.PutAsJsonAsync(Rows(community, $"/{row.Id}"), Body("Holiday lights", Guid.Empty, 1, confidence: "Operational", sources: Array.Empty<object>())));
        var accepted = await OkAsync(await client.PostAsJsonAsync(Rows(community, $"/{row.Id}/decision"), new { accept = true, version = 2 }));
        Assert.Equal("Operational", accepted.GetProperty("confidence").GetString());
    }

    // US1-S7
    [Fact]
    public async Task TwoPeopleOnOneRow_TheSecondIsToldToLookAgain()
    {
        var (community, client, _) = await BoardAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        var row = await AddRowAsync(community, "Roofs", document, status: ResponsibilityStatus.Proposed);
        await OkAsync(await client.PutAsJsonAsync(Rows(community, $"/{row.Id}"), Body("Roofs and gutters", document.Id, version: 1)));

        var late = await client.PostAsJsonAsync(Rows(community, $"/{row.Id}/decision"), new { accept = true, version = 1 });

        Assert.Equal("ROW_CHANGED", Code(await OkAsync(late, HttpStatusCode.Conflict)));
        Assert.Equal(["Roofs and gutters"], await ItemsAsync(client, community));

        // Saving over the other person's change is refused the same way, and nothing changes.
        var lateSave = await client.PutAsJsonAsync(Rows(community, $"/{row.Id}"), Body("Roofs only", document.Id, version: 1));

        Assert.Equal("ROW_CHANGED", Code(await OkAsync(lateSave, HttpStatusCode.Conflict)));
        var stored = await WithDbAsync(db => db.ResponsibilityItems.AsNoTracking().Where(r => r.Id == row.Id).Select(r => new { r.Item, r.Version, r.Status }).SingleAsync());
        Assert.Equal(("Roofs and gutters", 2, ResponsibilityStatus.Proposed), (stored.Item, stored.Version, stored.Status));
        Assert.Equal(["Roofs and gutters"], await ItemsAsync(client, community));
    }

    // US1-S8
    [Fact]
    public async Task DraftingIsRefused_WithoutTheAi_BeforeConversion_AndTwiceInARow()
    {
        var (community, client, _) = await BoardAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        var body = new { documentId = document.Id };

        Converter.IsAvailable = false;
        Assert.Equal("DRAFTING_UNAVAILABLE", Code(await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), body), HttpStatusCode.ServiceUnavailable)));
        Assert.False((await OkAsync(await client.GetAsync(Rows(community)))).GetProperty("draftingAvailable").GetBoolean());
        Converter.IsAvailable = true;

        await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id == document.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.ConversionStatus, DocumentConversionStatus.Pending)));
        Assert.Equal("NOT_CONVERTED", Code(await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), body), HttpStatusCode.Conflict)));
        await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id == document.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.ConversionStatus, DocumentConversionStatus.Converted)));

        // A request the AI never answered doesn't use up the turn, and the log says nothing about the text.
        Converter.DraftFailure = new HttpRequestException("SENTINEL page text");
        Assert.Equal("DRAFTING_FAILED", Code(await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), body), HttpStatusCode.BadGateway)));
        Assert.DoesNotContain(LogSink.Events, e => (e.RenderMessage() + e.Exception).Contains("SENTINEL"));
        Converter.DraftFailure = null;

        await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), body));
        Assert.Equal("DRAFTED_RECENTLY", Code(await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), body), HttpStatusCode.Conflict)));
        Assert.Equal(2, Converter.ResponsibilityCalls.Count);
        Clock.UtcNow = Clock.UtcNow.AddMinutes(11);
        await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), body));
    }

    // US1-S9
    [Fact]
    public async Task AnUnusableRow_IsRefusedFieldByField()
    {
        var (community, client, _) = await BoardAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        var hidden = await AddDocumentAsync(community, DocumentVisibility.Manager, Upkeep);
        var elsewhere = await CreateCommunityInAsync(await CreateCompanyAsync());
        await AddRowAsync(community, "Windows", document);

        async Task<string?> FieldAsync(object body) =>
            (await OkAsync(await client.PostAsJsonAsync(Rows(community), body), HttpStatusCode.UnprocessableEntity)).GetProperty("errors")[0].GetProperty("field").GetString();

        Assert.Equal("item", await FieldAsync(Body(" ", document.Id)));
        Assert.Equal("item", await FieldAsync(Body("WINDOWS", document.Id)));
        Assert.Equal("sources", await FieldAsync(Body("Roofs", document.Id, page: 2)));
        Assert.Equal("sources", await FieldAsync(Body("Roofs", hidden.Id)));
        Assert.Equal("visibility", await FieldAsync(Body("Roofs", document.Id, visibility: "Manager")));
        Assert.Equal("maintains", await FieldAsync(Body("Roofs", document.Id, maintains: new { party = "Community", communityId = elsewhere })));
        Assert.Equal("confidence", await FieldAsync(Body("Roofs", document.Id, confidence: "7")));

        var created = await OkAsync(await client.PostAsJsonAsync(Rows(community), Body("Roofs", document.Id, confidence: "Confirmed")), HttpStatusCode.Created);
        // Adding a row doesn't confirm it, whatever it claims.
        Assert.Equal(("Proposed", "Documented", false), (created.GetProperty("status").GetString(), created.GetProperty("confidence").GetString(), created.GetProperty("drafted").GetBoolean()));
    }

    // US1-S9: a row can still be corrected after its community has left the master that the row names.
    [Fact]
    public async Task ARowThatNamesAFormerMaster_CanStillBeChanged()
    {
        var company = await CreateCompanyAsync();
        var former = await CreateCommunityInAsync(company, name: "Juniper Master");
        var community = await CreateCommunityInAsync(company, name: "Juniper Flats");
        // Someone who can still read the former master's documents, which the row cites.
        using var client = ClientWithToken(MintToken((await CreateCompanyAdminAsync(company)).UserId));
        var document = await AddDocumentAsync(former, DocumentVisibility.Owner, Upkeep, Upkeep);
        var row = await AddRowAsync(community, "Roofs", document, status: ResponsibilityStatus.Proposed, change: r => r.MaintainsCommunityId = former);
        var master = new { party = "Community", communityId = former };

        var changed = await OkAsync(await client.PutAsJsonAsync(Rows(community, $"/{row.Id}"), Body("Roofs and gutters", document.Id, row.Version, maintains: master)));
        var refused = (await OkAsync(await client.PostAsJsonAsync(Rows(community), Body("Pool", document.Id, maintains: master)), HttpStatusCode.UnprocessableEntity))
            .GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString());
        var another = await OkAsync(await client.PutAsJsonAsync(Rows(community, $"/{row.Id}"), Body("Roofs", document.Id, row.Version + 1, page: 2, maintains: master)), HttpStatusCode.UnprocessableEntity);

        Assert.Equal(("Roofs and gutters", former), (changed.GetProperty("item").GetString(), changed.GetProperty("maintains").GetProperty("communityId").GetGuid()));
        Assert.Equal(document.Id, Assert.Single(changed.GetProperty("sources").EnumerateArray()).GetProperty("documentId").GetGuid());
        Assert.Equal(["maintains", "sources"], refused);
        Assert.Equal("sources", another.GetProperty("errors")[0].GetProperty("field").GetString());
    }

    // US1-S9: a document from before conversions has no page count, but its pages are real.
    [Fact]
    public async Task ADocumentThatWasNeverConverted_CanBeCited()
    {
        var (community, client, _) = await BoardAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner);
        await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id == document.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.PageCount, (int?)null)));

        var added = await OkAsync(await client.PostAsJsonAsync(Rows(community), Body("Roofs", document.Id, page: 14)), HttpStatusCode.Created);

        Assert.Equal(14, added.GetProperty("sources")[0].GetProperty("pageNumber").GetInt32());
        Assert.Equal("sources", (await OkAsync(await client.PostAsJsonAsync(Rows(community), Body("Pool", document.Id, page: 0)), HttpStatusCode.UnprocessableEntity))
            .GetProperty("errors")[0].GetProperty("field").GetString());
    }

    // US1-S10: an editor who can't see a source neither sees it nor removes it.
    [Fact]
    public async Task ASourceTheEditorCantSee_IsHiddenAndKept()
    {
        var (community, client, _) = await BoardAsync();
        var open = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        var hidden = await AddDocumentAsync(community, DocumentVisibility.Manager, Upkeep);
        var row = await AddRowAsync(community, "Roofs", hidden, status: ResponsibilityStatus.Proposed);

        var edited = await OkAsync(await client.PutAsJsonAsync(Rows(community, $"/{row.Id}"), Body("Roofs", open.Id, version: 1)));

        Assert.Equal([open.ReferenceNumber], edited.GetProperty("sources").EnumerateArray().Select(s => s.GetProperty("number").GetInt32()));
        Assert.Equal(2, await WithDbAsync(db => db.ResponsibilitySources.CountAsync(s => s.ItemId == row.Id)));
    }

    // US1-S11
    [Theory]
    [InlineData("resident")]
    [InlineData("accountant")]
    [InlineData("elsewhere")]
    public async Task PeopleWhoDontManageDocuments_GetNothingFromThePage(string caller)
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var row = await AddRowAsync(community, "Roofs", null, status: ResponsibilityStatus.Proposed);
        var userId = caller switch
        {
            "resident" => (await CreateResidentAsync(await CreatePropertyAsync(community))).UserId,
            "accountant" => (await CreateStaffAsync(community, CommunityRole.Accountant)).UserId,
            _ => (await CreateStaffAsync(await CreateCommunityInAsync(await CreateCompanyAsync()), CommunityRole.BoardMember)).UserId,
        };
        using var client = ClientWithToken(MintToken(userId));

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Rows(community))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Rows(community, "/documents"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Rows(community), Body("X", Guid.Empty))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(Rows(community, $"/{row.Id}"), Body("X", Guid.Empty, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Rows(community, $"/{row.Id}/decision"), new { accept = true, version = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = Guid.NewGuid() })).StatusCode);
        Assert.Empty(Converter.ResponsibilityCalls);
    }

    // ── US2: the answer ─────────────────────────────────────────────────────

    // US2-S1, S2 (each role × each visibility through MCP is McpToolTests.EachRolesAi_…)
    [Fact]
    public async Task AnOwner_SeesOwnerRows_WithoutTheSourcesTheyCantOpen()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var open = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        var closed = await AddDocumentAsync(community, DocumentVisibility.Board, Upkeep);
        await AddRowAsync(community, "Gazebo roof", open, change: r => r.Sources.Add(new ResponsibilitySource { Id = Guid.NewGuid(), DocumentId = closed.Id, PageNumber = 1 }));
        await AddRowAsync(community, "Gazebo contract work", closed, DocumentVisibility.Board);
        await AddRowAsync(community, "Gazebo proposal", open, status: ResponsibilityStatus.Proposed);
        await AddRowAsync(community, "Gazebo idea", open, status: ResponsibilityStatus.Rejected);
        var (userId, _) = await CreateResidentAsync(await CreatePropertyAsync(community));

        var row = Assert.Single(await WhoAsync(userId, "gazebo"));

        Assert.Equal("Gazebo roof", row.Item);
        Assert.Equal([open.ReferenceNumber], row.Sources.Select(s => s.Number));
        var text = await AnswerAsync(userId, "gazebo");
        Assert.Contains($"[D{open.ReferenceNumber} p.1] §3.1", text);
        Assert.DoesNotContain($"D{closed.ReferenceNumber}", text);
    }

    // US2-S3: one step up to the master's Owner rows, as for its documents.
    [Fact]
    public async Task ASubAssociationsOwner_GetsTheMastersOwnerRows_AndEachRowNamesItsAssociation()
    {
        var company = await CreateCompanyAsync();
        var master = await CreateCommunityInAsync(company, name: "Juniper Master");
        var sub = await CreateCommunityInAsync(company, name: "Juniper Flats");
        await WithDbAsync(db => db.Communities.Where(c => c.Id == sub).ExecuteUpdateAsync(s => s.SetProperty(c => c.ParentCommunityId, master)));
        await AddRowAsync(master, "Trail lights", await AddDocumentAsync(master, DocumentVisibility.Owner, Upkeep));
        await AddRowAsync(master, "Trail lights contract", null, DocumentVisibility.Board);
        await AddRowAsync(sub, "Path lights", await AddDocumentAsync(sub, DocumentVisibility.Owner, Upkeep));
        var (userId, _) = await CreateResidentAsync(await CreatePropertyAsync(sub));

        var rows = await WhoAsync(userId, "lights");

        Assert.Equal([("Path lights", "Juniper Flats"), ("Trail lights", "Juniper Master")], rows.Select(r => (r.Item, r.CommunityName)).Order());
        Assert.Contains("Trail lights (Juniper Master)", await AnswerAsync(userId, "lights"));
        var one = await WhoAsync(userId, "lights", "Juniper Master");
        Assert.Equal(["Trail lights"], one.Select(r => r.Item));
        await Assert.ThrowsAsync<DomainException>(() => WhoAsync(userId, "lights", "Somewhere else"));
    }

    // US2-S4
    [Theory]
    [InlineData("helipad")]
    [InlineData("the of")]
    [InlineData("'); DROP TABLE")]
    public async Task NothingListed_SaysSo_AndPointsToTheDocuments(string item)
    {
        var (community, _, userId) = await BoardAsync();
        await AddRowAsync(community, "Roofs", null);

        var text = await AnswerAsync(userId, item);

        Assert.Contains("nothing on that", text);
        Assert.Contains("Search the governing documents", text);
    }

    // US2-S4: one community's silence isn't the whole list's.
    [Fact]
    public async Task NothingInTheNamedCommunity_SendsTheAiToTheOthers()
    {
        var (community, _, userId) = await BoardAsync("Juniper Flats");
        await AddRowAsync(community, "Roofs", null);

        var text = KnowledgeText.Responsibility(await KnowledgeAsync(k => k.WhoIsResponsibleAsync(userId, KnowledgeClient.Mcp, "pool", "Juniper Flats")), narrowed: true);

        Assert.Contains("look it up again without community", text);
        Assert.DoesNotContain("tell the person that the list doesn't cover it", text);

        // The tool the AI calls works out "narrowed" from the community it named.
        using var scope = NewScope();
        var toolbox = scope.ServiceProvider.GetRequiredService<KnowledgeToolbox>();
        var viaTool = await toolbox.WhoIsResponsibleAsync(userId, KnowledgeClient.Mcp, "pool", "Juniper Flats", CancellationToken.None);
        Assert.Contains("look it up again without community", viaTool);
        Assert.DoesNotContain("tell the person that the list doesn't cover it", viaTool);
    }

    // US2-S5: other names, built-in synonyms and the community's own word groups all lead to the row; the best match is first.
    [Fact]
    public async Task ARowIsFound_ByItsOtherNamesAndSynonyms()
    {
        var (community, _, userId) = await BoardAsync();
        await AddRowAsync(community, "Roof covering", null, change: r => r.Aliases = ["gutters"]);
        await AddRowAsync(community, "Pool house roof", null);
        await AddRowAsync(community, "Fences/walls", null);
        await WithDbAsync(async db =>
        {
            db.KnowledgeAliases.Add(new KnowledgeAlias { Id = Guid.NewGuid(), CommunityId = community, Terms = ["pool", "natatorium"], CreatedAt = Clock.UtcNow });
            await db.SaveChangesAsync();
        });

        Assert.Equal(["Roof covering"], (await WhoAsync(userId, "gutter")).Select(r => r.Item));
        Assert.Equal(["Pool house roof"], (await WhoAsync(userId, "natatorium")).Select(r => r.Item));
        Assert.Equal("Pool house roof", (await WhoAsync(userId, "roof of the pool"))[0].Item);
        Assert.Equal(2, (await WhoAsync(userId, "shingles")).Count);
        Assert.Equal(["Fences/walls"], (await WhoAsync(userId, "fence")).Select(r => r.Item));
    }

    // US2-S6
    [Fact]
    public async Task ALookup_IsLoggedByIds_NeverByWhatWasAsked()
    {
        var (community, _, userId) = await BoardAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        await AddRowAsync(community, "Zeppelin mast", document);

        await WhoAsync(userId, "zeppelin");

        var lines = LogSink.Events.Select(e => e.RenderMessage()).ToList();
        Assert.Contains(lines, l => l.Contains("KnowledgeRead") && l.Contains("responsibility") && l.Contains(userId) && l.Contains(community.ToString())
            && l.Contains(document.ReferenceNumber.ToString()));
        Assert.DoesNotContain(lines, l => l.Contains("zeppelin", StringComparison.OrdinalIgnoreCase));
    }

    // Edge cases: the AI is told what a row can't settle.
    [Fact]
    public async Task ADisagreement_AndARowWithoutPages_AreSaidPlainly()
    {
        var (community, _, userId) = await BoardAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        await AddRowAsync(community, "Gate motor", document, change: r => (r.Confidence, r.Notes) = (ResponsibilityConfidence.Conflict, "The rules say the owner."));
        await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id == document.Id).ExecuteDeleteAsync());

        var text = await AnswerAsync(userId, "gate");

        Assert.Contains("the documents disagree. Cite both sides", text);
        Assert.Contains("Notes: The rules say the owner.", text);
        Assert.Contains("Sources: none that this person can open. Say so", text);
    }

    [Fact]
    public async Task ALongDocument_IsReadUpToTheLimit_AndTheRestIsCounted()
    {
        var (community, client, _) = await BoardAsync();
        var page = "The Association shall maintain the paths. " + new string('x', 100_000);
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, page, page, "Nothing here.", page);

        var drafted = await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }));

        Assert.Equal((2, 1), (drafted.GetProperty("pagesRead").GetInt32(), drafted.GetProperty("pagesLeft").GetInt32()));
        Assert.Equal([1, 2], Converter.ResponsibilityCalls.SelectMany(c => c.Pages).Select(p => p.PageNumber));
    }

    // A long document goes out in parts: what one part finds is kept when another fails, and one thing found twice is one row.
    [Fact]
    public async Task ALongDocument_IsReadInParts_AndAPartThatFailsDoesntLoseTheRest()
    {
        var (community, client, _) = await BoardAsync("Juniper Flats");
        string Page(string text) => text + new string('x', 30_000);
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Page("The Association maintains the roofs. "),
            Page("Each owner maintains the roofs. "), Page("The Association maintains the pool. "));
        Converter.Responsibilities =
        [
            Drafted("Roofs", "Association maintains the roofs", 1, "Juniper Flats"),
            Drafted("Roofs", "owner maintains the roofs", 2) with { Maintains = ResponsibleParty.Owner },
            Drafted("Pool", "maintains the pool", 3),
        ];
        Converter.FailingPage = 3;

        var drafted = await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }));

        Assert.Equal(3, Converter.ResponsibilityCalls.Count);
        Assert.Equal((1, 0, 2, 1), (drafted.GetProperty("added").GetInt32(), drafted.GetProperty("alreadyListed").GetInt32(),
            drafted.GetProperty("pagesRead").GetInt32(), drafted.GetProperty("pagesLeft").GetInt32()));
        var row = (await OkAsync(await client.GetAsync(Rows(community)))).GetProperty("items").EnumerateArray().Single();
        Assert.Equal(("Roofs", "Conflict"), (row.GetProperty("item").GetString(), row.GetProperty("confidence").GetString()));
        Assert.Equal([1, 2], row.GetProperty("sources").EnumerateArray().Select(s => s.GetProperty("pageNumber").GetInt32()));
        Assert.Contains("Parts of the document differ", row.GetProperty("notes").GetString());
    }

    // What one part leaves open, another fills in, and neither's exceptions are lost.
    [Fact]
    public async Task PartsThatCompleteEachOther_AreOneRow_AndNoDisagreement()
    {
        var (community, client, _) = await BoardAsync("Juniper Flats");
        string Page(string text) => text + new string('x', 30_000);
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Page("The Association maintains the roofs. "),
            Page("Each owner insures the roofs. "), Page("Skylights are each owner's cost to maintain. "));
        var open = Drafted("Roofs", "roofs");
        Converter.Responsibilities =
        [
            open with { Notes = "The section doesn't say which association." },
            open with { Aliases = ["skylights"], Maintains = ResponsibleParty.Unknown, Insures = ResponsibleParty.Owner, Sources = [new DraftedSource(2, "7.1", "insures the roofs")] },
            Drafted("Roofs", "Skylights", 3, "Juniper Flats") with { Notes = "Except skylights." },
        ];

        await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }));

        var row = await WithDbAsync(db => db.ResponsibilityItems.AsNoTracking().Include(r => r.Sources).SingleAsync(r => r.CommunityId == community));
        Assert.Equal((ResponsibleParty.Community, community, ResponsibleParty.Unknown, ResponsibleParty.Owner),
            (row.Maintains, row.MaintainsCommunityId, row.Pays, row.Insures));
        Assert.Equal(ResponsibilityConfidence.Documented, row.Confidence);
        Assert.Equal("The section doesn't say which association. Except skylights.", row.Notes);
        Assert.Equal(["shingles", "skylights"], row.Aliases);
        Assert.Equal([1, 2, 3], row.Sources.Select(s => s.PageNumber).Order());
    }

    // US1-S14: rows on the list aren't changed or proposed again, but the person hears which ones the document disagrees with.
    [Fact]
    public async Task ADocumentThatContradictsTheList_NamesThoseRows()
    {
        var (community, client, _) = await BoardAsync("Juniper Flats");
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep, Upkeep);
        await AddRowAsync(community, "Roofs", document, change: r => (r.Maintains, r.MaintainsCommunityId) = (ResponsibleParty.Owner, null));
        await AddRowAsync(community, "Pool", document, change: r => (r.Maintains, r.MaintainsCommunityId, r.Pays) = (ResponsibleParty.Community, community, ResponsibleParty.Unknown));
        await AddRowAsync(community, "Gate", document, change: r => (r.Maintains, r.MaintainsCommunityId) = (ResponsibleParty.Community, community));
        await AddRowAsync(community, "Fences", document, status: ResponsibilityStatus.Rejected, change: r => (r.Maintains, r.MaintainsCommunityId) = (ResponsibleParty.Owner, null));
        Converter.Responsibilities =
        [
            Drafted("Roofs", "roofs", 1, "Juniper Flats"), Drafted("Roofs", "roofs", 2, "Juniper Flats"),
            Drafted("Pool", "roofs", 2, "Juniper Flats") with { Pays = ResponsibleParty.Owner },
            Drafted("Gate", "roofs"), Drafted("Fences", "roofs", 1, "Juniper Flats"),
        ];

        var drafted = await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }));

        Assert.Equal((0, 4), (drafted.GetProperty("added").GetInt32(), drafted.GetProperty("alreadyListed").GetInt32()));
        Assert.Equal(["Pool: 2", "Roofs: 1,2"], drafted.GetProperty("differing").EnumerateArray()
            .Select(d => $"{d.GetProperty("item").GetString()}: {string.Join(',', d.GetProperty("pages").EnumerateArray().Select(p => p.GetInt32()))}"));
        Assert.Equal(ResponsibleParty.Owner, await WithDbAsync(db => db.ResponsibilityItems.Where(r => r.CommunityId == community && r.Item == "Roofs").Select(r => r.Maintains).SingleAsync()));
    }

    // US1-S13: what counts is who can open the document when the rows are saved, not when the AI started.
    [Theory]
    [InlineData("restricted", HttpStatusCode.OK, null)]
    [InlineData("closed", HttpStatusCode.Conflict, "BOARD_CANT_CHECK")]
    [InlineData("deleted", HttpStatusCode.NotFound, "DOCUMENT_NOT_FOUND")]
    public async Task ADocumentThatChangesWhileTheAiReads_IsNotOpenedUpByItsRows(string change, HttpStatusCode status, string? code)
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        using var client = ClientWithToken(MintToken((await CreateManagerAsync(community)).UserId));
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        Converter.Responsibilities = [Drafted("Roofs", "roofs")];
        Converter.DuringResponsibilities = () => WithDbAsync(db => change == "deleted"
            ? db.HoaDocuments.Where(d => d.Id == document.Id).ExecuteDeleteAsync()
            : db.HoaDocuments.Where(d => d.Id == document.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.Visibility,
                change == "closed" ? DocumentVisibility.Manager : DocumentVisibility.Board)));

        var answer = await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }), status);

        var rows = await WithDbAsync(db => db.ResponsibilityItems.Where(r => r.CommunityId == community).Select(r => r.Visibility).ToListAsync());
        if (code is null)
            Assert.Equal([DocumentVisibility.Board], rows);
        else
        {
            Assert.Equal(code, Code(answer));
            Assert.Empty(rows);
        }
    }

    // US1-S8: an answer that was cut off is paid for, so trying again waits like after a success.
    [Fact]
    public async Task AnAnswerThatWasCutOff_UsesUpTheTurn()
    {
        var (community, client, _) = await BoardAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        Converter.DraftFailure = new InvalidOperationException("max_tokens");

        Assert.Equal("DRAFTING_FAILED", Code(await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }), HttpStatusCode.BadGateway)));
        Assert.Equal("DRAFTED_RECENTLY", Code(await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }), HttpStatusCode.Conflict)));

        Assert.Single(Converter.ResponsibilityCalls);
    }

    // ── One name, one row ───────────────────────────────────────────────────

    // US1-S9
    [Fact]
    public async Task ARejectedRow_CantComeBack_WhenItsNameIsInUse()
    {
        var (community, client, _) = await BoardAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        var rejected = await AddRowAsync(community, "Roofs", document, status: ResponsibilityStatus.Rejected);
        await AddRowAsync(community, "ROOFS", document);

        var refused = await client.PostAsJsonAsync(Rows(community, $"/{rejected.Id}/decision"), new { accept = true, version = 1 });

        Assert.Equal("ROW_EXISTS", Code(await OkAsync(refused, HttpStatusCode.Conflict)));
        Assert.Equal(["ROOFS"], await ItemsAsync(client, community, "Accepted"));
    }

    [Fact]
    public async Task TheSameNameAtTheSameTime_IsAddedOnce()
    {
        var (community, client, _) = await BoardAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => client.PostAsJsonAsync(Rows(community), Body("Roofs", document.Id))));

        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Created);
        Assert.Equal(4, answers.Count(a => a.StatusCode == HttpStatusCode.UnprocessableEntity));
        Assert.Equal(["Roofs"], await ItemsAsync(client, community));
    }

    [Fact]
    public async Task ARowAddedWhileTheAiReads_IsNotAddedAgain()
    {
        var (community, client, _) = await BoardAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        Converter.Responsibilities = [Drafted("Roofs", "roofs")];
        Converter.DuringResponsibilities = () => AddRowAsync(community, "Roofs", document);

        var drafted = await OkAsync(await client.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = document.Id }));

        Assert.Equal((0, 1), (drafted.GetProperty("added").GetInt32(), drafted.GetProperty("alreadyListed").GetInt32()));
        Assert.Empty(await ItemsAsync(client, community));
    }

    // ── What the board can open ─────────────────────────────────────────────

    // US1-S13: the board has to check every row, so none may rest on a document it can't open.
    [Fact]
    public async Task ADocumentOnlyManagersCanOpen_GivesNoRows()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var open = await AddDocumentAsync(community, DocumentVisibility.Owner, Upkeep);
        var closed = await AddDocumentAsync(community, DocumentVisibility.Manager, Upkeep);
        using var manager = ClientWithToken(MintToken((await CreateManagerAsync(community)).UserId));

        var drafted = await manager.PostAsJsonAsync(Rows(community, "/drafts"), new { documentId = closed.Id });
        var added = await OkAsync(await manager.PostAsJsonAsync(Rows(community), Body("Roofs", open.Id, visibility: "Manager")), HttpStatusCode.UnprocessableEntity);
        var list = await OkAsync(await manager.GetAsync(Rows(community)));

        Assert.Equal("BOARD_CANT_CHECK", Code(await OkAsync(drafted, HttpStatusCode.Conflict)));
        Assert.Empty(Converter.ResponsibilityCalls);
        Assert.Equal("visibility", added.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(["Owner", "Board"], list.GetProperty("allowedVisibilities").EnumerateArray().Select(v => v.GetString()));
    }

    // US1-S6
    [Fact]
    public async Task ASourceTheBoardMemberCantOpen_DoesntCount()
    {
        var (community, client, _) = await BoardAsync();
        var hidden = await AddDocumentAsync(community, DocumentVisibility.Manager, Upkeep);
        var row = await AddRowAsync(community, "Roofs", hidden, status: ResponsibilityStatus.Proposed);

        var refused = await client.PostAsJsonAsync(Rows(community, $"/{row.Id}/decision"), new { accept = true, version = 1 });

        Assert.Equal("SOURCE_REQUIRED", Code(await OkAsync(refused, HttpStatusCode.UnprocessableEntity)));
        Assert.Equal(["Roofs"], await ItemsAsync(client, community));
    }

    // US1-S12
    [Fact]
    public async Task ASubAssociationsBoard_CanCiteTheMastersOpenDocuments()
    {
        var company = await CreateCompanyAsync();
        var master = await CreateCommunityInAsync(company, name: "Juniper Master");
        var sub = await CreateCommunityInAsync(company, name: "Juniper Flats");
        await WithDbAsync(db => db.Communities.Where(c => c.Id == sub).ExecuteUpdateAsync(s => s.SetProperty(c => c.ParentCommunityId, master)));
        var declaration = await AddDocumentAsync(master, DocumentVisibility.Owner, Upkeep);
        await AddDocumentAsync(master, DocumentVisibility.Board, Upkeep);
        var own = await AddDocumentAsync(sub, DocumentVisibility.Board, Upkeep);
        var (userId, _) = await CreateStaffAsync(sub, CommunityRole.BoardMember);
        using var client = ClientWithToken(MintToken(userId));

        var documents = await OkAsync(await client.GetAsync(Rows(sub, "/documents")));

        Assert.Equal(2, documents.GetProperty("total").GetInt32());
        Assert.Equal([(own.ReferenceNumber, null), (declaration.ReferenceNumber, "Juniper Master")],
            documents.GetProperty("items").EnumerateArray().Select(d => (d.GetProperty("number").GetInt32(), d.GetProperty("association").GetString())));
        var row = await OkAsync(await client.PostAsJsonAsync(Rows(sub), Body("Roofs", declaration.Id)), HttpStatusCode.Created);
        await OkAsync(await client.PostAsJsonAsync(Rows(sub, $"/{row.GetProperty("id").GetGuid()}/decision"), new { accept = true, version = 1 }));
        // US2-S3: naming the community narrows the rows, and each keeps the master's page it cites.
        Assert.Equal([declaration.ReferenceNumber], Assert.Single(await WhoAsync(userId, "roofs", "Juniper Flats")).Sources.Select(s => s.Number));
    }

    // US2-S7
    [Fact]
    public async Task MoreRowsThanFit_AreCounted()
    {
        var (community, _, userId) = await BoardAsync();
        for (var i = 1; i <= 8; i++)
            await AddRowAsync(community, $"Gate {i}", null);
        await AddRowAsync(community, "Pool", null);

        var text = await AnswerAsync(userId, "gate");

        Assert.Equal(6, (await WhoAsync(userId, "gate")).Count);
        Assert.Contains("2 more rows match. Name a community", text);
        Assert.DoesNotContain("more rows match", await AnswerAsync(userId, "pool"));
    }

    // FR-003: a community with no short name goes by its legal name, not by "the documents don't say which".
    [Fact]
    public async Task ACommunityWithoutAShortName_GoesByItsLegalName()
    {
        var (community, client, userId) = await BoardAsync();
        await WithDbAsync(db => db.Communities.Where(c => c.Id == community)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CommunityName, "").SetProperty(c => c.LegalName, "Juniper Flats Association, Inc.")));
        await AddRowAsync(community, "Roofs", null);

        var listed = (await OkAsync(await client.GetAsync(Rows(community, "?status=Accepted")))).GetProperty("items")[0];
        var answer = Assert.Single(await WhoAsync(userId, "roofs"));

        Assert.Equal("Juniper Flats Association, Inc.", listed.GetProperty("maintains").GetProperty("label").GetString());
        Assert.Equal(("Juniper Flats Association, Inc.", "Juniper Flats Association, Inc."), (answer.CommunityName, answer.Maintains));
    }
}
