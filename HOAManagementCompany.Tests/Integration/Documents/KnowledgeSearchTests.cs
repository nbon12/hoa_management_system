using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Documents;

/// <summary>US1-S7…S10 and the search edge cases, against real Postgres full-text search.</summary>
public class KnowledgeSearchTests(TestDatabaseFixture fixture) : DocumentTestBase(fixture)
{
    private async Task<(string UserId, string Email, Guid Community)> ManagerAsync()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (userId, email) = await CreateManagerAsync(community);
        return (userId, email, community);
    }

    private Task<KnowledgeSearchResult> SearchAsync(string userId, string text) =>
        KnowledgeAsync(k => k.SearchAsync(userId, KnowledgeClient.Portal, text));

    [Fact]
    public async Task Stemming_And_CommunityWordGroups_FindOtherForms()
    {
        var (userId, _, community) = await ManagerAsync();
        var fences = await AddDocumentAsync(community, DocumentVisibility.Owner, "All fences are black.");
        var amenity = await AddDocumentAsync(community, DocumentVisibility.Owner, "The amenity center opens at nine.");
        await WithDbAsync(async db =>
        {
            db.KnowledgeAliases.Add(new KnowledgeAlias { Id = Guid.NewGuid(), CommunityId = community, Terms = ["clubhouse", "amenity center"], CreatedAt = Clock.UtcNow });
            await db.SaveChangesAsync();
        });

        Assert.Equal([fences.ReferenceNumber], (await SearchAsync(userId, "fence")).Items.Select(h => h.Number));
        Assert.Equal([amenity.ReferenceNumber], (await SearchAsync(userId, "clubhouse")).Items.Select(h => h.Number));
    }

    /// <summary>036 edge case: a community without a short name goes by its legal name, in every lookup.</summary>
    [Fact]
    public async Task ACommunityWithoutAShortName_GoesByItsLegalName_InSearchCatalogAndRead()
    {
        var (userId, _, community) = await ManagerAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, "The pergola is stained every spring.");
        await WithDbAsync(db => db.Communities.Where(c => c.Id == community)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CommunityName, "").SetProperty(c => c.LegalName, "Juniper Flats Association, Inc.")));

        Assert.Equal("Juniper Flats Association, Inc.", Assert.Single((await SearchAsync(userId, "pergola")).Items).CommunityName);
        Assert.Equal("Juniper Flats Association, Inc.",
            Assert.Single((await KnowledgeAsync(k => k.CatalogAsync(userId, KnowledgeClient.Portal))).Items).CommunityName);
        var read = await KnowledgeAsync(k => k.ReadAsync(userId, KnowledgeClient.Portal, $"D{document.ReferenceNumber}"));
        Assert.Equal("Juniper Flats Association, Inc.", read.Document!.CommunityName);
    }

    [Fact]
    public async Task AnotherCommunitysWordGroup_HasNoEffect()
    {
        var (userId, _, community) = await ManagerAsync();
        var (_, _, other) = await ManagerAsync();
        await AddDocumentAsync(community, DocumentVisibility.Owner, "The zeppelin is stored here.");
        await WithDbAsync(async db =>
        {
            db.KnowledgeAliases.Add(new KnowledgeAlias { Id = Guid.NewGuid(), CommunityId = other, Terms = ["blimp", "zeppelin"], CreatedAt = Clock.UtcNow });
            await db.SaveChangesAsync();
        });

        Assert.Empty((await SearchAsync(userId, "blimp")).Items);
    }

    [Fact]
    public async Task PageWithEveryWord_RanksFirst()
    {
        var (userId, _, community) = await ManagerAsync();
        // On rank alone the partial page wins: its title matches (+0.3) and its short page is all one word.
        // Only the all-words rule can put the full page first.
        var partial = await AddDocumentAsync(community, DocumentVisibility.Owner, "Gutter Gutters", DocumentCategory.Governing,
            "Gutter gutter gutter gutter gutter gutter.");
        var full = await AddDocumentAsync(community, DocumentVisibility.Owner,
            "A long page about many other things, which at its end says the owner paints the gutter every spring season.");

        var hits = (await SearchAsync(userId, "gutter paint")).Items;

        Assert.Equal([full.ReferenceNumber, partial.ReferenceNumber], hits.Select(h => h.Number));
    }

    [Theory]
    [InlineData("the")]
    [InlineData("")]
    [InlineData("  ? ")]
    [InlineData("what is the")]
    public async Task OnlyCommonWords_ReturnNothing_WithoutAnError(string text)
    {
        var (userId, _, community) = await ManagerAsync();
        await AddDocumentAsync(community, DocumentVisibility.Owner, "The the the.");

        var result = await SearchAsync(userId, text);

        Assert.Empty(result.Items);
        Assert.Equal(0, result.Total);
    }

    [Theory]
    [InlineData("gazebo & | ! ( ) <-> :*")]
    [InlineData("'gazebo' \"gazebo\" \\")]
    [InlineData("gazebo'); DROP TABLE \"DocumentPages\";--")]
    [InlineData("!gazebo")]
    public async Task SearchSyntax_IsPlainText(string text)
    {
        var (userId, _, community) = await ManagerAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, "The gazebo.");

        Assert.Equal([document.ReferenceNumber], (await SearchAsync(userId, text)).Items.Select(h => h.Number));
    }

    // Governing documents are cited by section number, and punctuation must not hide a word.
    [Theory]
    [InlineData("section 3.2", "3.2")]
    [InlineData("3.2", "3.2")]
    [InlineData("what does 3.2(b) say", "3.2")]
    [InlineData("spa", "spa")]
    [InlineData("$1,500", "1,500")]
    public async Task NumbersAndJoinedWords_AreFound_AndMarkedAsWritten(string text, string marked)
    {
        var (userId, _, community) = await ManagerAsync();
        await AddDocumentAsync(community, DocumentVisibility.Owner, "Section 4.7 Section 2.3 is about section headings, not the thing asked for.");
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, "Section 3.2(b) The pool/spa deposit is $1,500. See nekohoa.example.");

        var hit = (await SearchAsync(userId, text)).Items[0];

        Assert.Equal(document.ReferenceNumber, hit.Number);
        var snippet = string.Concat(hit.Snippet.Select(p => p.Text));
        Assert.Contains("3.2(b) The pool/spa deposit is $1,500", snippet);
        Assert.Contains(hit.Snippet, p => p.Match && marked.Contains(p.Text.Trim('.', ',')));
    }

    [Theory]
    [InlineData("declaration", "Recorded CC&Rs apply.")]
    [InlineData("covenants", "Recorded CC&Rs apply.")]
    [InlineData("CC&Rs", "The declaration applies.")]
    [InlineData("CCRs", "Recorded CC&Rs apply.")]
    public async Task TheDeclaration_IsFoundByItsOtherNames(string text, string page)
    {
        var (userId, _, community) = await ManagerAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, page);

        Assert.Equal([document.ReferenceNumber], (await SearchAsync(userId, text)).Items.Select(h => h.Number));
    }

    [Fact]
    public async Task Hit_NamesPageAndCommunity_AndMarksTheMatch()
    {
        var (userId, _, community) = await ManagerAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, "Bylaws", DocumentCategory.Governing,
            "Nothing here.", "## Quorum\n\nA **quorum** is ten percent of the votes.");

        var hit = Assert.Single((await SearchAsync(userId, "quorum")).Items);

        Assert.Equal((document.Id, 2, "Bylaws", community), (hit.DocumentId, hit.PageNumber, hit.Title, hit.CommunityId));
        Assert.Contains(hit.Snippet, p => p.Match && p.Text.Equals("quorum", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(hit.Snippet, p => p.Text.Contains('#') || p.Text.Contains('*'));
    }

    [Fact]
    public async Task Read_ReturnsTheAskedPages_AndNamesTheReplacement()
    {
        var (userId, _, community) = await ManagerAsync();
        var old = await AddDocumentAsync(community, DocumentVisibility.Owner, Enumerable.Range(1, 20).Select(n => $"page {n}").ToArray());
        var replacement = await AddDocumentAsync(community, DocumentVisibility.Owner, "new");
        await WithDbAsync(async db =>
        {
            (await db.HoaDocuments.FindAsync(replacement.Id))!.SupersedesDocumentId = old.Id;
            await db.SaveChangesAsync();
        });

        var some = await KnowledgeAsync(k => k.ReadAsync(userId, KnowledgeClient.Mcp, $"[D{old.ReferenceNumber}]", "3-5,9"));
        var start = await KnowledgeAsync(k => k.ReadAsync(userId, KnowledgeClient.Mcp, old.Id.ToString()));

        Assert.Equal(["page 3", "page 4", "page 5", "page 9"], some.Pages.Select(p => p.Markdown));
        Assert.Equal(replacement.ReferenceNumber, some.SupersededByNumber);
        Assert.Equal(DocumentKnowledgeService.MaxPagesPerRead, start.Pages.Count);
        Assert.True(start.MorePages);
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            KnowledgeAsync(k => k.ReadAsync(userId, KnowledgeClient.Mcp, old.Id.ToString(), "x-y")));
        Assert.Equal("INVALID_PAGES", ex.Code);
    }

    // US1-S10, FR-008.
    [Fact]
    public async Task EveryRead_IsLogged_WithIdsAndWithoutContent()
    {
        var (userId, _, community) = await ManagerAsync();
        var document = await AddDocumentAsync(community, DocumentVisibility.Manager, "Quetzalcoatlus title", DocumentCategory.Governing, "The xylograph vault.");

        await KnowledgeAsync(k => k.CatalogAsync(userId, KnowledgeClient.Mcp));
        await KnowledgeAsync(k => k.SearchAsync(userId, KnowledgeClient.Mcp, "xylograph"));
        await KnowledgeAsync(k => k.ReadAsync(userId, KnowledgeClient.Mcp, document.Id.ToString()));

        var lines = LogSink.Events.Where(e => e.MessageTemplate.Text.StartsWith("KnowledgeRead")).Select(e => e.RenderMessage()).ToList();
        foreach (var operation in new[] { "catalog", "search", "read" })
            Assert.Contains(lines, l => l.Contains($"\"{operation}\"") && l.Contains(userId) && l.Contains(community.ToString())
                                        && l.Contains($"\"{document.ReferenceNumber}\""));
        Assert.DoesNotContain(LogSink.Events, e =>
        {
            var text = e.RenderMessage() + string.Concat(e.Properties.Values);
            return text.Contains("xylograph", StringComparison.OrdinalIgnoreCase) || text.Contains("Quetzalcoatlus");
        });
    }

    [Fact]
    public async Task SearchEndpoint_IsPaged_AndNeedsSignIn()
    {
        var (_, email, community) = await ManagerAsync();
        for (var i = 0; i < 3; i++)
            await AddDocumentAsync(community, DocumentVisibility.Owner, $"gazebo {i}");
        using var client = await ClientForAsync(email);

        var body = await JsonAsync(await client.PostAsJsonAsync("/api/v1/documents/search", new { q = "gazebo", limit = 2, offset = 2 }));

        Assert.Equal(3, body.GetProperty("total").GetInt32());
        Assert.Equal(1, body.GetProperty("items").GetArrayLength());
        Assert.Equal("Draft", body.GetProperty("items")[0].GetProperty("reviewStatus").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client.PostAsJsonAsync("/api/v1/documents/search", new { q = "gazebo" })).StatusCode);
    }

    [Fact]
    public async Task LinkEndpoint_SignsAReadableDocument_And404sAHiddenOne()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var open = await AddDocumentAsync(community, DocumentVisibility.Owner, "x");
        var hidden = await AddDocumentAsync(community, DocumentVisibility.Board, "x");
        var (_, email) = await CreateResidentAsync(await CreatePropertyAsync(community));
        using var client = await ClientForAsync(email);

        var ok = await JsonAsync(await client.GetAsync($"/api/v1/documents/D{open.ReferenceNumber}/link"));
        var no = await client.GetAsync($"/api/v1/documents/D{hidden.ReferenceNumber}/link");

        Assert.Contains(open.StorageKey, ok.GetProperty("url").GetString());
        Assert.Equal(HttpStatusCode.NotFound, no.StatusCode);
        Assert.Equal("DOCUMENT_NOT_FOUND", Code(await JsonAsync(no)));
    }
}
