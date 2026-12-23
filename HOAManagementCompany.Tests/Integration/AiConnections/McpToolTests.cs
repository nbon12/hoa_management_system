using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.AiConnections;

/// <summary>US2: what a connected AI can read, through the real MCP client and transport.</summary>
public partial class McpToolTests(TestDatabaseFixture fixture) : AiConnectionTestBase(fixture)
{
    public enum Caller { Resident, Accountant, BoardMember, CommunityManager, CompanyAdministrator }

    public static TheoryData<Caller, string> Matrix()
    {
        var data = new TheoryData<Caller, string>();
        foreach (var caller in Enum.GetValues<Caller>())
            foreach (var tool in new[] { "catalog", "search", "read_document", "who_is_responsible" })
                data.Add(caller, tool);
        return data;
    }

    [GeneratedRegex(@"\[D(\d+)")]
    private static partial Regex Citation();

    // US2-S1, SC-002, and the US2 Independent Test
    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task EachRolesAi_GetsExactlyThatRolesDocuments_FromEveryTool(Caller caller, string tool)
    {
        var company = await CreateCompanyAsync();
        var community = await CreateCommunityInAsync(company);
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
            Caller.Resident => (await CreateResidentAsync(await CreatePropertyAsync(community))).UserId,
            Caller.Accountant => (await CreateStaffAsync(community, CommunityRole.Accountant)).UserId,
            Caller.BoardMember => (await CreateStaffAsync(community, CommunityRole.BoardMember)).UserId,
            Caller.CommunityManager => (await CreateManagerAsync(community)).UserId,
            _ => (await CreateCompanyAdminAsync(company)).UserId,
        };
        DocumentVisibility[] expected = caller switch
        {
            Caller.Resident or Caller.Accountant => [DocumentVisibility.Owner],
            Caller.BoardMember => [DocumentVisibility.Owner, DocumentVisibility.Board],
            _ => [DocumentVisibility.Owner, DocumentVisibility.Board, DocumentVisibility.Manager],
        };
        await using var mcp = await McpAsync((await ConnectAsync(userId)).Access);

        var seen = new HashSet<int>();
        if (tool == "read_document")
        {
            foreach (var number in numbers.Values.Append(outside))
            {
                var (text, isError) = await CallAsync(mcp, tool, ("documentId", $"D{number}"));
                if (!isError)
                    seen.Add(number);
                else
                    Assert.DoesNotContain("gazebo", text);
            }
        }
        else
        {
            var (text, isError) = tool switch
            {
                "search" => await CallAsync(mcp, tool, ("query", "gazebo"), ("limit", 25)),
                "who_is_responsible" => await CallAsync(mcp, tool, ("item", "gazebo")),
                _ => await CallAsync(mcp, tool),
            };
            Assert.False(isError);
            seen.UnionWith(Citation().Matches(text).Select(m => int.Parse(m.Groups[1].Value)));
        }

        Assert.Equal(expected.Select(v => numbers[v]).Order(), seen.Order());
    }

    // US2-S1: hidden and missing look the same to the AI.
    [Fact]
    public async Task AHiddenDocument_AnswersLikeAMissingOne()
    {
        var (community, userId, _) = await ResidentWithDocumentAsync();
        var hidden = await AddDocumentAsync(community, DocumentVisibility.Board, "Secret.");
        await using var mcp = await McpAsync((await ConnectAsync(userId)).Access);

        var forHidden = await CallAsync(mcp, "read_document", ("documentId", $"D{hidden.ReferenceNumber}"));
        var forMissing = await CallAsync(mcp, "read_document", ("documentId", "D2000000000"));

        Assert.True(forHidden.IsError);
        Assert.Equal(forMissing, forHidden);
    }

    // US2-S2
    [Fact]
    public async Task TheServer_OffersFourReadOnlyTools_AndTheAnsweringRules()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        await using var mcp = await McpAsync((await ConnectAsync(userId)).Access);

        var tools = await mcp.ListToolsAsync();

        Assert.Equal(["catalog", "read_document", "search", "who_is_responsible"], tools.Select(t => t.Name).Order());
        Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations!.ReadOnlyHint));
        // The person comes from the token, never from an argument.
        Assert.All(tools, t => Assert.DoesNotContain("\"user\"", t.JsonSchema.GetRawText()));
        Assert.Contains("[D12 p.3]", mcp.ServerInstructions);
        Assert.Contains("which association a fact comes from", mcp.ServerInstructions);
    }

    // US2-S3, S4
    [Fact]
    public async Task SearchAndRead_CarryCitationsCommunityAndDraftState()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync(), name: "Juniper Flats");
        var (userId, _) = await CreateResidentAsync(await CreatePropertyAsync(community));
        var pages = Enumerable.Range(1, 6).Select(n => n == 4 ? "The gazebo closes at dusk." : $"Filler {n}.").ToArray();
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, "Park rules", DocumentCategory.Rules, pages);
        await using var mcp = await McpAsync((await ConnectAsync(userId)).Access);

        var (hits, _) = await CallAsync(mcp, "search", ("query", "gazebo"));
        var (text, _) = await CallAsync(mcp, "read_document", ("documentId", $"D{document.ReferenceNumber}"), ("pages", "3-5"));

        Assert.Contains($"[D{document.ReferenceNumber} p.4] (Juniper Flats) Park rules (Draft)\n  gazebo closes at dusk", hits);
        Assert.StartsWith($"[D{document.ReferenceNumber}] Park rules\nCommunity: Juniper Flats | Category: Rules | Authority: {document.Authority} | Effective: 2024-01-01 | 6 pages | Draft", text);
        Assert.Equal(["3", "4", "5"], Regex.Matches(text, @"<!-- page (\d+) -->").Select(m => m.Groups[1].Value));
        Assert.Contains("<!-- page 4 -->\nThe gazebo closes at dusk.", text);
    }

    // US2-S4: half a document must not pass for the whole one.
    [Fact]
    public async Task APartlyConvertedDocument_SaysWhichPagesAreMissing()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (userId, _) = await CreateResidentAsync(await CreatePropertyAsync(community));
        var document = await AddDocumentAsync(community, DocumentVisibility.Owner, Enumerable.Range(1, 8).Select(n => $"Rule {n}.").ToArray());
        await WithDbAsync(db => db.DocumentPages.Where(p => p.DocumentId == document.Id && (p.PageNumber == 3 || p.PageNumber > 5)).ExecuteDeleteAsync());
        await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id == document.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.ConversionStatus, DocumentConversionStatus.Converting)));
        await using var mcp = await McpAsync((await ConnectAsync(userId)).Access);

        var (all, _) = await CallAsync(mcp, "read_document", ("documentId", $"D{document.ReferenceNumber}"));
        var (readable, _) = await CallAsync(mcp, "read_document", ("documentId", $"D{document.ReferenceNumber}"), ("pages", "1-2"));

        Assert.Contains("Rule 5.", all);
        Assert.Contains("Pages without text yet: 3,6-8. This is only part of the document", all);
        Assert.DoesNotContain("Pages without text yet", readable);
        var (missing, _) = await CallAsync(mcp, "read_document", ("documentId", $"D{document.ReferenceNumber}"), ("pages", "6-8"));
        Assert.Contains("Pages without text yet: 6-8.", missing);
        Assert.DoesNotContain("text isn't available", missing);
        Assert.Contains("| 8 pages | text for 4 of 8 pages | Draft", (await CallAsync(mcp, "catalog")).Item1);
    }

    // US2-S4: what counts is the text that is there, not how far a conversion has come.
    [Fact]
    public async Task ADocumentBeingConverted_IsDescribedByTheTextItHas()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (userId, _) = await CreateResidentAsync(await CreatePropertyAsync(community));
        var again = await AddDocumentAsync(community, DocumentVisibility.Owner, "Old text.");
        var fresh = await AddDocumentAsync(community, DocumentVisibility.Owner, Enumerable.Range(1, 40).Select(n => $"Rule {n}.").ToArray());
        await WithDbAsync(db => db.DocumentPages.Where(p => p.DocumentId == fresh.Id).ExecuteDeleteAsync());
        await WithDbAsync(db => db.HoaDocuments.Where(d => d.CommunityId == community)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.ConversionStatus, DocumentConversionStatus.Pending)));
        await using var mcp = await McpAsync((await ConnectAsync(userId)).Access);

        var catalog = (await CallAsync(mcp, "catalog")).Item1.Split('\n');
        var (empty, _) = await CallAsync(mcp, "read_document", ("documentId", $"D{fresh.ReferenceNumber}"));
        await WithDbAsync(async db =>
        {
            db.DocumentPages.AddRange(Enumerable.Range(1, 3).Select(n => new DocumentPage { Id = Guid.NewGuid(), DocumentId = fresh.Id, CommunityId = community, PageNumber = n, Markdown = $"Rule {n}." }));
            await db.SaveChangesAsync();
        });
        var (some, _) = await CallAsync(mcp, "read_document", ("documentId", $"D{fresh.ReferenceNumber}"));

        Assert.DoesNotContain("not available", catalog.Single(l => l.Contains($"[D{again.ReferenceNumber}]")));
        Assert.EndsWith("text not available yet", catalog.Single(l => l.Contains($"[D{fresh.ReferenceNumber}]")));
        Assert.Contains("This document's text isn't available yet", empty);
        Assert.DoesNotContain("More pages follow", empty);
        Assert.Contains($"Pages without text yet: 4-{DocumentKnowledgeService.MaxPagesPerRead}.", some);
        Assert.Contains($"More pages follow page {DocumentKnowledgeService.MaxPagesPerRead}.", some);
    }

    // US2-S5
    [Theory]
    [InlineData("search", "category", "Recipes", "Governing, ")]
    [InlineData("read_document", "pages", "three", "3-5,9")]
    [InlineData("search", "community", "Atlantis", "ommunit")]
    public async Task BadInput_TellsTheAiWhatToSend(string tool, string argument, string value, string hint)
    {
        var (_, userId, document) = await ResidentWithDocumentAsync();
        await using var mcp = await McpAsync((await ConnectAsync(userId)).Access);

        var (text, isError) = await CallAsync(mcp, tool, ("query", "gazebo"), ("documentId", $"D{document.ReferenceNumber}"), (argument, value));

        Assert.True(isError);
        Assert.Contains(hint, text);
    }

    // US2-S6
    [Fact]
    public async Task EndedMembership_TakesBoardDocumentsAway_WithoutReconnecting()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        await AddDocumentAsync(community, DocumentVisibility.Board, "The gazebo contract.");
        var (userId, _) = await CreateStaffAsync(community, CommunityRole.BoardMember);
        await using var mcp = await McpAsync((await ConnectAsync(userId)).Access);
        Assert.Contains("[D", (await CallAsync(mcp, "search", ("query", "gazebo"))).Text);

        var yesterday = Today.AddDays(-1);
        await WithDbAsync(db => db.CommunityMemberships.Where(m => m.UserId == userId).ExecuteUpdateAsync(s => s.SetProperty(m => m.EndDate, yesterday)));

        Assert.DoesNotContain("[D", (await CallAsync(mcp, "search", ("query", "gazebo"))).Text);
    }

    // US2-S7, FR-010
    [Fact]
    public async Task Calls_AreLoggedAsReadsFromMcp_WithoutContentOrSecrets()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (userId, _) = await CreateResidentAsync(await CreatePropertyAsync(community));
        await AddDocumentAsync(community, DocumentVisibility.Owner, "Zanzibarite gazebos close at dusk.");
        var (code, clientId) = await ApproveAsync(userId);
        var tokens = await TokensAsync(await ExchangeAsync(code, clientId), clientId);
        await using (var mcp = await McpAsync(tokens.Access))
            await CallAsync(mcp, "search", ("query", "zanzibarite"));

        var lines = LogSink.Events.Select(e => e.RenderMessage() + string.Concat(e.Properties.Values.Select(v => v.ToString())) + e.Exception).ToList();

        Assert.Contains(lines, l => l.Contains("KnowledgeRead") && l.Contains(userId) && l.Contains("Mcp"));
        Assert.Contains(lines, l => l.Contains("AiConnection") && l.Contains(userId) && l.Contains("connected") && l.Contains("assistant.example"));
        foreach (var secret in new[] { "zanzibarite", code, tokens.Access, tokens.Refresh })
        {
            Assert.DoesNotContain(lines, l => l.Contains(secret, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(ExportedSpans, s => s.TagObjects.Any(t => t.Value?.ToString()?.Contains(secret, StringComparison.OrdinalIgnoreCase) == true
                                                                          && t.Key is not ("db.statement" or "db.query.text")));
        }
    }
}

/// <summary>US2-S8, with a limit small enough to reach.</summary>
public class McpRateLimitTests(TestDatabaseFixture fixture) : AiConnectionTestBase(fixture)
{
    // Read while Program.cs builds, before the in-memory test configuration applies.
    private static readonly Lazy<bool> SmallLimit = new(() =>
    {
        Environment.SetEnvironmentVariable("RateLimiting__McpPermitsPerMinute", "3");
        return true;
    });

    protected override string DatabaseConnectionString()
    {
        _ = SmallLimit.Value;
        return base.DatabaseConnectionString();
    }

    [Fact]
    public async Task TooManyCalls_AreRefusedForThatPersonOnly()
    {
        try
        {
            var (_, busy, _) = await ResidentWithDocumentAsync();
            var (_, other, _) = await ResidentWithDocumentAsync();
            var busyToken = (await ConnectAsync(busy)).Access;
            var otherToken = (await ConnectAsync(other)).Access;

            for (var i = 0; i < 3; i++)
                Assert.Equal(HttpStatusCode.OK, (await PingMcpAsync(busyToken)).StatusCode);

            Assert.Equal(HttpStatusCode.TooManyRequests, (await PingMcpAsync(busyToken)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await PingMcpAsync(otherToken)).StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("RateLimiting__McpPermitsPerMinute", null);
        }
    }
}

/// <summary>A stranger who uses up the shared limit for unknown callers can't stop connected apps (034 review).</summary>
public class OAuthRateLimitTests(TestDatabaseFixture fixture) : AiConnectionTestBase(fixture)
{
    private static readonly Lazy<bool> SmallLimit = new(() =>
    {
        Environment.SetEnvironmentVariable("RateLimiting__OAuthPermitsPerMinute", "2");
        return true;
    });

    protected override string DatabaseConnectionString()
    {
        _ = SmallLimit.Value;
        return base.DatabaseConnectionString();
    }

    [Fact]
    public async Task ManyRegistrations_AreRefused_WhileConnectedAppsKeepRefreshing()
    {
        try
        {
            var (_, userId, _) = await ResidentWithDocumentAsync();
            var tokens = await ConnectAsync(userId);

            HttpStatusCode last = default;
            for (var i = 0; i < 3; i++)
                last = (await Client.PostAsJsonAsync("/oauth/register", new { redirect_uris = new[] { "https://a.example/cb" } })).StatusCode;

            Assert.Equal(HttpStatusCode.TooManyRequests, last);
            for (var i = 0; i < 5; i++)
                Assert.Equal(HttpStatusCode.BadRequest, (await RefreshAsync($"made-up-{i}", tokens.ClientId)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(tokens.Refresh, tokens.ClientId)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync("/.well-known/oauth-authorization-server")).StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("RateLimiting__OAuthPermitsPerMinute", null);
        }
    }
}
