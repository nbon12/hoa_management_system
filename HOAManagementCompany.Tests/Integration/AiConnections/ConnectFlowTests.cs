using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.AiConnections;

/// <summary>US1: connecting an AI with the portal sign-in.</summary>
public class ConnectFlowTests(TestDatabaseFixture fixture) : AiConnectionTestBase(fixture)
{
    // US1 Independent Test, SC-001: the official client library, given only the address and a way to open a page.
    [Fact]
    public async Task AStandardClient_DiscoversRegistersConnectsAndCallsATool()
    {
        var (_, userId, document) = await ResidentWithDocumentAsync();
        await using var mcp = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri("http://localhost/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            OAuth = new ClientOAuthOptions
            {
                RedirectUri = new Uri(Callback),
                DynamicClientRegistration = new DynamicClientRegistrationOptions { ClientName = "Assistant" },
                AuthorizationCallbackHandler = async (context, _) =>
                {
                    // What the consent page does with the address it was opened at.
                    var asked = QueryHelpers.ParseQuery(context.AuthorizationUri.Query);
                    string? Of(string name) => asked.TryGetValue(name, out var v) ? v.ToString() : null;
                    var returned = await ReturnedAsync(await AnswerAsync(PortalFor(userId), new Dictionary<string, object?>
                    {
                        ["clientId"] = Of("client_id"), ["redirectUri"] = Of("redirect_uri"), ["responseType"] = Of("response_type"),
                        ["codeChallenge"] = Of("code_challenge"), ["codeChallengeMethod"] = Of("code_challenge_method"),
                        ["scope"] = Of("scope"), ["resource"] = Of("resource"), ["state"] = Of("state"),
                    }));
                    return new AuthorizationResult { Code = returned["code"], State = returned.GetValueOrDefault("state"), Iss = returned["iss"] };
                },
            },
        }, CreateClient(), ownsHttpClient: true));

        var (text, isError) = await CallAsync(mcp, "search", ("query", "gazebo"));

        Assert.False(isError);
        Assert.Contains($"[D{document.ReferenceNumber} p.1]", text);
    }

    // US1-S1
    [Fact]
    public async Task WithoutAToken_TheAnswerLeadsToTheAuthorizationServer()
    {
        var refused = await PingMcpAsync(null);

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        var challenge = refused.Headers.WwwAuthenticate.ToString();
        Assert.Contains("resource_metadata=\"http://localhost/.well-known/oauth-protected-resource/mcp\"", challenge);
        Assert.Contains("scope=\"documents:read\"", challenge);
        foreach (var path in new[] { "/.well-known/oauth-protected-resource/mcp", "/.well-known/oauth-protected-resource" })
        {
            var resource = await JsonAsync(await Client.GetAsync(path));
            Assert.Equal("http://localhost/mcp", resource.GetProperty("resource").GetString());
            Assert.Equal("http://localhost", resource.GetProperty("authorization_servers")[0].GetString());
        }
        var server = await JsonAsync(await Client.GetAsync("/.well-known/oauth-authorization-server"));
        Assert.Equal("http://localhost", server.GetProperty("issuer").GetString());
        Assert.EndsWith("/connect", server.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("http://localhost/oauth/token", server.GetProperty("token_endpoint").GetString());
        Assert.Equal("http://localhost/oauth/register", server.GetProperty("registration_endpoint").GetString());
        Assert.Equal("S256", Assert.Single(server.GetProperty("code_challenge_methods_supported").EnumerateArray()).GetString());
        Assert.True(server.GetProperty("client_id_metadata_document_supported").GetBoolean());
        Assert.True(server.GetProperty("authorization_response_iss_parameter_supported").GetBoolean());
    }

    // US1-S3
    [Fact]
    public async Task TheConsentPage_ShowsTheAppItsDestinationAndEachCommunity()
    {
        var company = await CreateCompanyAsync();
        var master = await CreateCommunityInAsync(company, name: "Master");
        var village = await CreateCommunityInAsync(company, name: "Village", parentId: master);
        var (userId, _) = await CreateStaffAsync(village, CommunityRole.BoardMember);

        var res = await CheckAsync(PortalFor(userId), Ask(await RegisterAsync("My\u202eAssistant\n")));

        var body = await JsonAsync(res);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("MyAssistant", body.GetProperty("clientName").GetString()); // no characters that could disguise the name
        Assert.Equal("assistant.example", body.GetProperty("sentTo").GetString());
        Assert.False(body.GetProperty("isLocalApp").GetBoolean());
        Assert.Equal([("Master", "Owner"), ("Village", "Board")], body.GetProperty("communities").EnumerateArray()
            .Select(c => (c.GetProperty("name").GetString()!, c.GetProperty("level").GetString()!)).Order());
    }

    // US1-S4, FR-003, FR-007
    [Fact]
    public async Task Allow_GivesTheClientOneCode_ForAnHourLongTokenAndARefreshToken()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        var clientId = await RegisterAsync();

        var returned = await ReturnedAsync(await AnswerAsync(PortalFor(userId), Ask(clientId)));
        var res = await ExchangeAsync(returned["code"], clientId);

        Assert.Equal("st&te=1", returned["state"]);
        Assert.Equal("http://localhost", returned["iss"]);
        var body = await JsonAsync(res);
        Assert.Equal(("Bearer", 3600, "documents:read"), (body.GetProperty("token_type").GetString(), body.GetProperty("expires_in").GetInt32(), body.GetProperty("scope").GetString()));
        Assert.True(res.Headers.CacheControl!.NoStore);
        Assert.Equal(HttpStatusCode.OK, (await PingMcpAsync(body.GetProperty("access_token").GetString())).StatusCode);
        // Only hashes are stored.
        var hashes = await WithDbAsync(db => db.AiConnectionSecrets.Where(s => s.Connection.UserId == userId).Select(s => s.Hash).ToListAsync());
        Assert.Equal(2, hashes.Count);
        Assert.DoesNotContain(returned["code"], hashes);
        Assert.DoesNotContain(body.GetProperty("refresh_token").GetString(), hashes);
    }

    // US1-S5
    [Fact]
    public async Task DontAllow_ReturnsAccessDenied_AndCreatesNothing()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();

        var returned = await ReturnedAsync(await AnswerAsync(PortalFor(userId), Ask(await RegisterAsync()), allow: false));

        Assert.Equal("access_denied", returned["error"]);
        Assert.Equal("http://localhost", returned["iss"]);
        Assert.False(returned.ContainsKey("code"));
        Assert.False(await WithDbAsync(db => db.AiConnections.AnyAsync(c => c.UserId == userId)));
    }

    // US1-S6: nothing is returned that a page could redirect to.
    [Theory]
    [InlineData("clientId", "nekohoa.forged.signature", "INVALID_CLIENT")]
    [InlineData("clientId", "https://unknown.example/client.json", "INVALID_CLIENT")]
    [InlineData("clientId", "nothing", "INVALID_CLIENT")]
    [InlineData("redirectUri", "https://attacker.example/callback", "INVALID_REDIRECT")]
    [InlineData("redirectUri", "https://assistant.example/callback?next=x", "INVALID_REDIRECT")]
    [InlineData("codeChallenge", null, "INVALID_REQUEST")]
    [InlineData("codeChallengeMethod", "plain", "INVALID_REQUEST")]
    [InlineData("responseType", "token", "INVALID_REQUEST")]
    [InlineData("resource", "https://elsewhere.example/mcp", "INVALID_TARGET")]
    [InlineData("scope", "payments:write", "INVALID_SCOPE")]
    public async Task AnUnusableRequest_IsRefused_BeforeAndAfterTheDecision(string field, string? value, string code)
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        var ask = Ask(await RegisterAsync());
        ask[field] = value;
        var portal = PortalFor(userId);

        foreach (var res in new[] { await CheckAsync(portal, ask), await AnswerAsync(portal, ask), await AnswerAsync(portal, ask, allow: false) })
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
            var body = await JsonAsync(res);
            Assert.Equal(code, Code(body));
            Assert.False(body.TryGetProperty("redirectUrl", out _));
        }
    }

    // US1-S7
    [Fact]
    public async Task ALocalApp_IsFlagged_AndMayUseAnyPort()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        var clientId = await RegisterAsync("Terminal app", "http://localhost/callback", "http://127.0.0.1:3000/callback");
        var portal = PortalFor(userId);

        foreach (var address in new[] { "http://localhost:51123/callback", "http://127.0.0.1:9/callback" })
            Assert.True((await JsonAsync(await CheckAsync(portal, Ask(clientId, address)))).GetProperty("isLocalApp").GetBoolean());

        Assert.Equal("INVALID_REDIRECT", Code(await JsonAsync(await CheckAsync(portal, Ask(clientId, "http://localhost:51123/other")))));
        Assert.Equal("INVALID_REDIRECT", Code(await JsonAsync(await CheckAsync(portal, Ask(clientId, "http://localhost.attacker.example/callback")))));
    }

    // US1-S8
    [Fact]
    public async Task ACode_IsRefused_WithAWrongVerifierClientOrAddress_OrWhenLate()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        var (code, clientId) = await ApproveAsync(userId);

        await AssertInvalidGrantAsync(await ExchangeAsync(code, clientId, verifier: "another-verifier-that-is-at-least-forty-three-characters"));
        await AssertInvalidGrantAsync(await ExchangeAsync(code, await RegisterAsync("Other")));
        await AssertInvalidGrantAsync(await ExchangeAsync(code, clientId, redirectUri: "https://assistant.example/other"));
        Clock.UtcNow = Clock.UtcNow.AddSeconds(121);
        await AssertInvalidGrantAsync(await ExchangeAsync(code, clientId));
    }

    [Fact]
    public async Task ASecondUseOfACode_IsRefused_AndEndsTheConnection()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        var (code, clientId) = await ApproveAsync(userId);
        var tokens = await TokensAsync(await ExchangeAsync(code, clientId), clientId);

        await AssertInvalidGrantAsync(await ExchangeAsync(code, clientId));

        Assert.Equal(HttpStatusCode.Unauthorized, (await PingMcpAsync(tokens.Access)).StatusCode);
        await AssertInvalidGrantAsync(await RefreshAsync(tokens.Refresh, clientId));
    }

    // Edge case: nothing to share.
    [Fact]
    public async Task SomeoneWithNoCommunity_CantAllowAnApp()
    {
        var portal = PortalFor(await WithDbAsync(CreateUserAsync));
        var ask = Ask(await RegisterAsync());

        Assert.Empty((await JsonAsync(await CheckAsync(portal, ask))).GetProperty("communities").EnumerateArray());
        var res = await AnswerAsync(portal, ask);

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("NOTHING_TO_SHARE", Code(await JsonAsync(res)));
    }

    // Edge case: approvals nobody came back for don't pile up.
    [Fact]
    public async Task AbandonedApprovals_AreRemovedByTheNextOne()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();
        await ApproveAsync(userId);
        Clock.UtcNow = Clock.UtcNow.AddDays(2);

        await ApproveAsync(userId);

        Assert.Equal(1, await WithDbAsync(db => db.AiConnections.CountAsync(c => c.UserId == userId)));
    }

    [Fact]
    public async Task TheConsentCalls_NeedAPortalSignIn()
    {
        var ask = Ask(await RegisterAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, (await CheckAsync(Client, ask)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AnswerAsync(Client, ask)).StatusCode);
    }

    // FR-004: Client ID Metadata Documents.
    [Fact]
    public async Task AMetadataDocument_IdentifiesAClient_AndIsReadOnce()
    {
        const string id = "https://assistant.example/oauth/client.json";
        Metadata.Documents[id] = (HttpStatusCode.OK, JsonSerializer.Serialize(new { client_id = id, client_name = "Assistant", redirect_uris = new[] { Callback } }));
        var (_, userId, _) = await ResidentWithDocumentAsync();

        var tokens = await ConnectAsync(userId, id);

        Assert.Equal(HttpStatusCode.OK, (await PingMcpAsync(tokens.Access)).StatusCode);
        await ConnectAsync(userId, id);
        Assert.Single(Metadata.Requested);
    }

    public static TheoryData<HttpStatusCode, string> BadDocuments() => new()
    {
        { HttpStatusCode.OK, """{"client_id":"https://other.example/client.json","client_name":"A","redirect_uris":["https://assistant.example/callback"]}""" },
        { HttpStatusCode.OK, """{"client_id":"https://assistant.example/bad.json","redirect_uris":["https://assistant.example/callback"]}""" },
        { HttpStatusCode.OK, """{"client_id":"https://assistant.example/bad.json","client_name":"A","redirect_uris":["http://assistant.example/callback"]}""" },
        { HttpStatusCode.OK, """{"client_id":"https://assistant.example/bad.json","client_name":"A"}""" },
        { HttpStatusCode.OK, """{"client_id":"https://assistant.example/bad.json","client_name":"\ud800","redirect_uris":["https://assistant.example/callback"]}""" },
        { HttpStatusCode.OK, "[]" },
        { HttpStatusCode.OK, "not json" },
        { HttpStatusCode.OK, new string(' ', 70_000) },
        { HttpStatusCode.Found, "" },
        { HttpStatusCode.InternalServerError, "" },
    };

    [Theory]
    [MemberData(nameof(BadDocuments))]
    public async Task ABadMetadataDocument_MakesTheClientUnknown(HttpStatusCode status, string body)
    {
        const string id = "https://assistant.example/bad.json";
        Metadata.Documents[id] = (status, body);
        var (_, userId, _) = await ResidentWithDocumentAsync();

        var res = await CheckAsync(PortalFor(userId), Ask(id));

        Assert.Equal("INVALID_CLIENT", Code(await JsonAsync(res)));
    }

    [Fact]
    public async Task AClientIdWithAnUnreadableHost_IsUnknown()
    {
        var (_, userId, _) = await ResidentWithDocumentAsync();

        var res = await CheckAsync(PortalFor(userId), Ask("https://assistant.example\uFF0Fx/client.json"));

        Assert.Equal("INVALID_CLIENT", Code(await JsonAsync(res)));
        Assert.Empty(Metadata.Requested);
    }

    [Theory]
    [InlineData("""{"client_name":"A"}""", "invalid_redirect_uri")]
    [InlineData("""{"redirect_uris":["http://assistant.example/callback"]}""", "invalid_redirect_uri")]
    [InlineData("""{"redirect_uris":["https://user:pw@assistant.example/callback"]}""", "invalid_redirect_uri")]
    [InlineData("""{"redirect_uris":["https://assistant.example/callback#x"]}""", "invalid_redirect_uri")]
    [InlineData("""{"redirect_uris":["javascript:alert(1)"]}""", "invalid_redirect_uri")]
    [InlineData("""{"redirect_uris":["https://assistant.example\uFF0Fx/callback"]}""", "invalid_redirect_uri")]
    [InlineData("""{"redirect_uris":["http://assistant.example\uFF0Fx/callback"]}""", "invalid_redirect_uri")]
    [InlineData("nonsense", "invalid_client_metadata")]
    [InlineData("""{"client_name":"\ud800"}""", "invalid_client_metadata")]
    public async Task ABadRegistration_IsRefused(string body, string error)
    {
        var res = await Client.PostAsync("/oauth/register", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(error, (await JsonAsync(res)).GetProperty("error").GetString());
    }

    // Anyone can send these, so they must not end as unhandled errors. The test server doesn't enforce the size limit.
    [Theory]
    [InlineData("multipart/form-data", 1)]
    [InlineData("application/x-www-form-urlencoded", 1100)]
    public async Task AFormThatCantBeRead_IsRefused_NotAnError(string type, int fields)
    {
        var content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(string.Join('&', Enumerable.Repeat("a=1", fields))));
        content.Headers.TryAddWithoutValidation("Content-Type", type);

        var res = await Client.PostAsync("/oauth/token", content);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("invalid_request", (await JsonAsync(res)).GetProperty("error").GetString());
        Assert.DoesNotContain(LogSink.Events, e => e.Level >= Serilog.Events.LogEventLevel.Error);
    }

    [Fact]
    public async Task TheTokenEndpoint_AnswersInOAuthTerms()
    {
        async Task<string?> ErrorOf(HttpResponseMessage res)
        {
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            return (await JsonAsync(res)).GetProperty("error").GetString();
        }

        Assert.Equal("unsupported_grant_type", await ErrorOf(await TokenAsync(("grant_type", "password"))));
        Assert.Equal("invalid_target", await ErrorOf(await TokenAsync(("grant_type", "refresh_token"), ("resource", "https://elsewhere.example/mcp"))));
        Assert.Equal("invalid_request", await ErrorOf(await Client.PostAsJsonAsync("/oauth/token", new { grant_type = "refresh_token" })));
        Assert.Equal("invalid_grant", await ErrorOf(await TokenAsync(("grant_type", "refresh_token"))));
    }
}
