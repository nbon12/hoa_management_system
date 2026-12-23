using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.AiConnections;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.DocumentChat;

public sealed record Told(string Event, JsonElement Data);

/// <summary>Shared harness for 035: the real endpoint and loop, with the Claude API replaced at the HTTP level.</summary>
public abstract class ChatTestBase(TestDatabaseFixture fixture) : AiConnectionTestBase(fixture)
{
    protected FakeClaude Claude { get; } = new();
    protected string? ApiKey { get; set; } = "sk-ant-test";
    protected Action<DocumentChatOptions> Limits { get; set; } = _ => { };

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.AddHttpClient(AnthropicClientFactory.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Claude);
        services.PostConfigure<AnthropicOptions>(o => o.ApiKey = ApiKey);
        services.PostConfigure<DocumentChatOptions>(o => Limits(o));
    }

    protected static string Chat(Guid community) => $"/api/v1/communities/{community}/document-chat";

    protected static Task<HttpResponseMessage> AskAsync(HttpClient client, Guid community, string question = "When does the gazebo close?",
        params object[] history) => client.PostAsJsonAsync(Chat(community), new { question, history });

    protected static async Task<List<Told>> ToldAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/event-stream", res.Content.Headers.ContentType?.MediaType);
        return (await res.Content.ReadAsStringAsync()).Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Where(block => !block.StartsWith(':')).Select(block =>
        {
            var lines = block.Split('\n');
            return new Told(lines[0]["event: ".Length..], JsonDocument.Parse(lines[1]["data: ".Length..]).RootElement.Clone());
        }).ToList();
    }

    protected static string TextOf(IEnumerable<Told> told) =>
        string.Concat(told.Where(t => t.Event == "text").Select(t => t.Data.GetProperty("text").GetString()));

    protected static async Task AssertRefusedAsync(HttpResponseMessage res, HttpStatusCode status, string code)
    {
        Assert.Equal(status, res.StatusCode);
        Assert.Equal(code, Code(await JsonAsync(res)));
    }

    protected Task<List<DocumentChatUsage>> UsagesAsync(Guid community) =>
        WithDbAsync(db => db.DocumentChatUsages.AsNoTracking().Where(u => u.CommunityId == community).OrderBy(u => u.AskedAt).ToListAsync());

    protected Task OpenToOwnersAsync(Guid community) => WithDbAsync(db =>
        db.Communities.Where(c => c.Id == community).ExecuteUpdateAsync(s => s.SetProperty(c => c.OwnerChatEnabled, true)));

    /// <summary>A community with a board member and one Owner document about a gazebo.</summary>
    protected async Task<(Guid Community, HttpClient Board, HoaDocument Document)> BoardMemberAsync()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (userId, _) = await CreateStaffAsync(community, CommunityRole.BoardMember);
        return (community, PortalFor(userId), await AddDocumentAsync(community, DocumentVisibility.Owner, "The gazebo closes at dusk."));
    }

    protected static string ToolResults(JsonElement request) => string.Join("\n", request.GetProperty("messages").EnumerateArray()
        .Where(m => m.GetProperty("role").GetString() == "user" && m.GetProperty("content").ValueKind == JsonValueKind.Array)
        .SelectMany(m => m.GetProperty("content").EnumerateArray())
        .Where(b => b.GetProperty("type").GetString() == "tool_result")
        .Select(b => b.GetProperty("content").ToString()));
}
