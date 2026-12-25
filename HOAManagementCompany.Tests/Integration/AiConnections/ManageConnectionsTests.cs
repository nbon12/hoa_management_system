using System.Net;
using System.Net.Http.Json;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.AiConnections;

/// <summary>US3: seeing and ending connections.</summary>
public class ManageConnectionsTests(TestDatabaseFixture fixture) : AiConnectionTestBase(fixture)
{
    private async Task<System.Text.Json.JsonElement> ListAsync(string userId) =>
        await JsonAsync(await PortalFor(userId).GetAsync("/api/v1/ai-connections"));

    // US3-S1
    [Fact]
    public async Task TheList_ShowsMyConnectedApps_AndTheAddress()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        await ApproveAsync(userId); // approved, but the app never came back
        var tokens = await ConnectAsync(userId, await RegisterAsync("Assistant"));
        await ConnectAsync((await ResidentWithDocumentAsync()).UserId);

        var before = Assert.Single((await ListAsync(userId)).GetProperty("items").EnumerateArray());
        await PingMcpAsync(tokens.Access);
        var body = await ListAsync(userId);

        Assert.True(body.GetProperty("enabled").GetBoolean());
        Assert.Equal("http://localhost/mcp", body.GetProperty("serverUrl").GetString());
        Assert.Equal(1, body.GetProperty("total").GetInt32());
        var item = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(("Assistant", "assistant.example"), (item.GetProperty("name").GetString(), item.GetProperty("host").GetString()));
        Assert.Equal(Clock.UtcNow, item.GetProperty("connectedAt").GetDateTimeOffset());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, before.GetProperty("lastUsedAt").ValueKind);
        Assert.Equal(Clock.UtcNow, item.GetProperty("lastUsedAt").GetDateTimeOffset());
    }

    // US3-S2, SC-003, and the US3 Independent Test
    [Fact]
    public async Task Disconnecting_EndsOneApp_OnItsNextRequest()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        var kept = await ConnectAsync(userId, await RegisterAsync("Kept"));
        var ended = await ConnectAsync(userId, await RegisterAsync("Ended"));
        var id = (await ListAsync(userId)).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("name").GetString() == "Ended").GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await PortalFor(userId).DeleteAsync($"/api/v1/ai-connections/{id}")).StatusCode);

        var refused = await PingMcpAsync(ended.Access);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Contains("error=\"invalid_token\"", refused.Headers.WwwAuthenticate.ToString());
        await AssertInvalidGrantAsync(await RefreshAsync(ended.Refresh, ended.ClientId));
        Assert.Equal(HttpStatusCode.OK, (await PingMcpAsync(kept.Access)).StatusCode);
    }

    // US3-S3
    [Fact]
    public async Task SomeoneElsesConnection_CantBeEnded()
    {
        var (_, owner, _) = await ResidentWithDocumentAsync();
        var (_, other, _) = await ResidentWithDocumentAsync();
        var tokens = await ConnectAsync(owner);
        var id = await WithDbAsync(db => db.AiConnections.Where(c => c.UserId == owner).Select(c => c.Id).SingleAsync());

        var res = await PortalFor(other).DeleteAsync($"/api/v1/ai-connections/{id}");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Equal("CONNECTION_NOT_FOUND", Code(await JsonAsync(res)));
        Assert.Equal(HttpStatusCode.OK, (await PingMcpAsync(tokens.Access)).StatusCode);
    }

    // US3-S4
    [Fact]
    public async Task RefreshTokens_Rotate_AndAReplayEndsTheConnection()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        var first = await ConnectAsync(userId);

        var second = await TokensAsync(await RefreshAsync(first.Refresh, first.ClientId), first.ClientId);
        Assert.NotEqual(first.Refresh, second.Refresh);
        Assert.Equal(HttpStatusCode.OK, (await PingMcpAsync(second.Access)).StatusCode);

        // Within seconds, two workers of one client: refused, but the connection lives.
        await AssertInvalidGrantAsync(await RefreshAsync(first.Refresh, first.ClientId));
        var third = await TokensAsync(await RefreshAsync(second.Refresh, first.ClientId), first.ClientId);

        // Later, an old token means somebody else has it.
        Clock.UtcNow = Clock.UtcNow.AddMinutes(5);
        await AssertInvalidGrantAsync(await RefreshAsync(first.Refresh, first.ClientId));
        await AssertInvalidGrantAsync(await RefreshAsync(third.Refresh, first.ClientId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await PingMcpAsync(third.Access)).StatusCode);
    }

    // Edge case: simultaneous refreshes never give out two live tokens.
    [Fact]
    public async Task SimultaneousRefreshes_SucceedOnce()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        var tokens = await ConnectAsync(userId);

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => RefreshAsync(tokens.Refresh, tokens.ClientId)));

        var winner = Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, (await PingMcpAsync((await TokensAsync(winner, tokens.ClientId)).Access)).StatusCode);
    }

    [Fact]
    public async Task ARefreshToken_BelongsToItsClient()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        var tokens = await ConnectAsync(userId);

        await AssertInvalidGrantAsync(await RefreshAsync(tokens.Refresh, await RegisterAsync("Other")));
        await TokensAsync(await RefreshAsync(tokens.Refresh, tokens.ClientId), tokens.ClientId);
    }

    // Edge case: 60 idle days.
    [Fact]
    public async Task AnIdleConnection_Expires()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        var tokens = await ConnectAsync(userId);
        Clock.UtcNow = Clock.UtcNow.AddDays(61);

        await AssertInvalidGrantAsync(await RefreshAsync(tokens.Refresh, tokens.ClientId));
        Assert.Equal(0, (await ListAsync(userId)).GetProperty("total").GetInt32());
    }

    // US3-S5: the two kinds of token never stand in for each other.
    [Fact]
    public async Task PortalAndAiTokens_AreNotInterchangeable()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        var tokens = await ConnectAsync(userId);

        Assert.Equal(HttpStatusCode.Unauthorized, (await PingMcpAsync(MintToken(userId))).StatusCode);
        var portal = ClientWithToken(tokens.Access);
        Assert.Equal(HttpStatusCode.Unauthorized, (await portal.GetAsync("/api/v1/ai-connections")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await portal.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AnswerAsync(portal, Ask(tokens.ClientId))).StatusCode);
    }
}

/// <summary>US4-S3, FR-011: the kill switch.</summary>
public class AiConnectionSwitchTests(TestDatabaseFixture fixture) : AiConnectionTestBase(fixture)
{
    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() => [new("AiConnections:Enabled", "false")];

    [Fact]
    public async Task SwitchedOff_EverythingAnswers404_AndThePageIsTold()
    {
        var portal = PortalFor((await ResidentWithDocumentAsync()).UserId);

        Assert.Equal(HttpStatusCode.NotFound, (await PingMcpAsync(null)).StatusCode);
        foreach (var path in new[] { "/.well-known/oauth-protected-resource/mcp", "/.well-known/oauth-protected-resource", "/.well-known/oauth-authorization-server" })
            Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.PostAsJsonAsync("/oauth/register", new { redirect_uris = new[] { Callback } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TokenAsync(("grant_type", "refresh_token"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CheckAsync(portal, Ask("x"))).StatusCode);
        var page = await JsonAsync(await portal.GetAsync("/api/v1/ai-connections"));
        Assert.False(page.GetProperty("enabled").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, page.GetProperty("serverUrl").ValueKind);
    }
}
