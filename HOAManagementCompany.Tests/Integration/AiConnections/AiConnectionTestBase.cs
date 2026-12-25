using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.AiConnections;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Documents;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.AiConnections;

/// <summary>Serves client metadata documents, so no test leaves the machine.</summary>
public sealed class MetadataServer : HttpMessageHandler
{
    public Dictionary<string, (HttpStatusCode Status, string Body)> Documents { get; } = [];
    public List<string> Requested { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requested.Add(request.RequestUri!.ToString());
        var (status, body) = Documents.TryGetValue(request.RequestUri.ToString(), out var found) ? found : (HttpStatusCode.NotFound, "");
        return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}

public sealed record Tokens(string Access, string Refresh, string ClientId);

/// <summary>Shared harness for 034: plays the AI client's side of the sign-in over HTTP.</summary>
public abstract class AiConnectionTestBase(TestDatabaseFixture fixture) : DocumentTestBase(fixture)
{
    protected const string Callback = "https://assistant.example/callback";
    protected const string Verifier = "a-verifier-that-is-at-least-forty-three-characters-long";
    protected static readonly string Challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));

    protected MetadataServer Metadata { get; } = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.AddHttpClient(OAuthClients.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Metadata);
    }

    protected HttpClient PortalFor(string userId) => ClientWithToken(MintToken(userId));

    protected async Task<string> RegisterAsync(string name = "Assistant", params string[] redirects)
    {
        var res = await Client.PostAsJsonAsync("/oauth/register", new { client_name = name, redirect_uris = redirects.Length > 0 ? redirects : [Callback] });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await JsonAsync(res)).GetProperty("client_id").GetString()!;
    }

    protected static Dictionary<string, object?> Ask(string clientId, string redirectUri = Callback) => new()
    {
        ["clientId"] = clientId, ["redirectUri"] = redirectUri, ["responseType"] = "code", ["codeChallenge"] = Challenge,
        ["codeChallengeMethod"] = "S256", ["scope"] = "documents:read", ["resource"] = "http://localhost/mcp", ["state"] = "st&te=1",
    };

    protected static Task<HttpResponseMessage> CheckAsync(HttpClient portal, Dictionary<string, object?> ask) =>
        portal.PostAsJsonAsync("/api/v1/ai-connections/requests/check", ask);

    protected static Task<HttpResponseMessage> AnswerAsync(HttpClient portal, Dictionary<string, object?> ask, bool allow = true) =>
        portal.PostAsJsonAsync("/api/v1/ai-connections/requests/answer", new Dictionary<string, object?>(ask) { ["allow"] = allow });

    /// <summary>The query the person carries back to the client.</summary>
    protected static async Task<Dictionary<string, string>> ReturnedAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var url = new Uri((await JsonAsync(res)).GetProperty("redirectUrl").GetString()!);
        return QueryHelpers.ParseQuery(url.Query).ToDictionary(p => p.Key, p => p.Value.ToString());
    }

    protected async Task<(string Code, string ClientId)> ApproveAsync(string userId, string? clientId = null)
    {
        clientId ??= await RegisterAsync();
        return ((await ReturnedAsync(await AnswerAsync(PortalFor(userId), Ask(clientId))))["code"], clientId);
    }

    protected Task<HttpResponseMessage> TokenAsync(params (string Name, string Value)[] fields) =>
        Client.PostAsync("/oauth/token", new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Name, f.Value))));

    protected Task<HttpResponseMessage> ExchangeAsync(string code, string clientId, string verifier = Verifier, string redirectUri = Callback) =>
        TokenAsync(("grant_type", "authorization_code"), ("code", code), ("client_id", clientId), ("code_verifier", verifier), ("redirect_uri", redirectUri));

    protected Task<HttpResponseMessage> RefreshAsync(string refreshToken, string clientId) =>
        TokenAsync(("grant_type", "refresh_token"), ("refresh_token", refreshToken), ("client_id", clientId));

    protected static async Task<Tokens> TokensAsync(HttpResponseMessage res, string clientId)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await JsonAsync(res);
        return new Tokens(body.GetProperty("access_token").GetString()!, body.GetProperty("refresh_token").GetString()!, clientId);
    }

    protected async Task<Tokens> ConnectAsync(string userId, string? clientId = null)
    {
        var (code, client) = await ApproveAsync(userId, clientId);
        return await TokensAsync(await ExchangeAsync(code, client), client);
    }

    protected static async Task AssertInvalidGrantAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("invalid_grant", (await JsonAsync(res)).GetProperty("error").GetString());
    }

    /// <summary>One raw MCP request, to see the status rather than the client library's exception.</summary>
    protected async Task<HttpResponseMessage> PingMcpAsync(string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list", @params = new { } }),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (accessToken is not null)
            request.Headers.Authorization = new("Bearer", accessToken);
        return await Client.SendAsync(request);
    }

    protected Task<McpClient> McpAsync(string accessToken) => McpClient.CreateAsync(new HttpClientTransport(
        new HttpClientTransportOptions { Endpoint = new Uri("http://localhost/mcp"), TransportMode = HttpTransportMode.StreamableHttp },
        ClientWithToken(accessToken), ownsHttpClient: true));

    protected static async Task<(string Text, bool IsError)> CallAsync(McpClient mcp, string tool, params (string Name, object? Value)[] arguments)
    {
        var result = await mcp.CallToolAsync(tool, arguments.ToDictionary(a => a.Name, a => a.Value));
        return (string.Concat(result.Content.OfType<TextContentBlock>().Select(b => b.Text)), result.IsError == true);
    }

    /// <summary>A community with one resident and one Owner document about a gazebo.</summary>
    protected async Task<(Guid Community, string UserId, HoaDocument Document)> ResidentWithDocumentAsync()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (userId, _) = await CreateResidentAsync(await CreatePropertyAsync(community));
        return (community, userId, await AddDocumentAsync(community, Domain.Enums.DocumentVisibility.Owner, "The gazebo closes at dusk."));
    }
}
