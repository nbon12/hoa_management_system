using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HOAManagementCompany.Tests.Fixtures;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Security;

// 019-C FR-C3 / FR-C4 (US2 scenarios 2 and 3): the telemetry limiter partitions by the verified
// trusted-edge client identity, not the shared edge address; and endpoints without a named policy —
// anonymous registration included — fall under a per-client global default limiter.
public class PlatformRateLimitTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    private const string EdgeHeader = "X-Edge-Auth";
    private const string EdgeSecret = "edge-secret-019c";
    private const int TelemetryLimit = 3;
    private const int GlobalLimit = 4;

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() => new Dictionary<string, string?>
    {
        ["Observability:TelemetryProxyRateLimitPerMinute"] = TelemetryLimit.ToString(),
        ["RateLimiting:GlobalPermitsPerMinute"] = GlobalLimit.ToString(),
        ["RateLimiting:TrustedEdge:SecretHeaderName"] = EdgeHeader,
        ["RateLimiting:TrustedEdge:SecretHeaderValue"] = EdgeSecret,
    };

    private async Task<HttpStatusCode> SendAsync(HttpMethod method, string url, HttpContent? content, string? clientIp, string? bearer = null)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        if (clientIp is not null)
        {
            // Every request arrives from the same connection (the edge); only CF-Connecting-IP differs.
            request.Headers.TryAddWithoutValidation(EdgeHeader, EdgeSecret);
            request.Headers.TryAddWithoutValidation("CF-Connecting-IP", clientIp);
        }
        if (bearer is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return (await Client.SendAsync(request)).StatusCode;
    }

    private static ByteArrayContent Otlp()
    {
        var content = new ByteArrayContent([0x0a, 0x00]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");
        return content;
    }

    [Fact]
    public async Task Telemetry_PartitionsByTrustedEdgeClient_NotByEdgeAddress()
    {
        for (var i = 0; i < TelemetryLimit; i++)
            Assert.Equal(HttpStatusCode.Accepted, await SendAsync(HttpMethod.Post, "/api/v1/telemetry", Otlp(), "203.0.113.10"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Post, "/api/v1/telemetry", Otlp(), "203.0.113.10"));

        // A different real client behind the same edge connection keeps its own bucket.
        Assert.Equal(HttpStatusCode.Accepted, await SendAsync(HttpMethod.Post, "/api/v1/telemetry", Otlp(), "198.51.100.20"));
    }

    [Fact]
    public async Task AnonymousRegistration_FallsUnderTheGlobalDefaultLimiter()
    {
        HttpContent Register() => JsonContent.Create(new
        {
            verificationToken = "not-a-real-proof", claimCode = "XXXX-XXXX", firstName = "A", lastName = "B",
            password = "Password1!Password1!"
        });

        for (var i = 0; i < GlobalLimit; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Post, "/api/v1/auth/register", Register(), "203.0.113.30"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Post, "/api/v1/auth/register", Register(), "203.0.113.30"));

        // Per client: another client is unaffected.
        Assert.NotEqual(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Post, "/api/v1/auth/register", Register(), "198.51.100.31"));
    }

    [Fact]
    public async Task UnpoliciedRead_FallsUnderTheGlobalDefaultLimiter_PerSignedInUser()
    {
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login", new { email = "resident@nekohoa.dev", password = "Password1!" });
        var token = (await login.Content.ReadFromJsonAsync<Dictionary<string, object>>())!["token"]!.ToString()!;

        for (var i = 0; i < GlobalLimit; i++)
            Assert.Equal(HttpStatusCode.OK, await SendAsync(HttpMethod.Get, "/api/v1/property", null, null, token));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Get, "/api/v1/property", null, null, token));
    }

    [Fact]
    public async Task PoliciedEndpoints_AndHealth_AreNotCountedByTheGlobalLimiter()
    {
        // /health is a platform probe and never limited.
        for (var i = 0; i < GlobalLimit * 2; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Get, "/health", null, "203.0.113.40"));

        // Login has its own `auth` policy (default 20/min here), so it is not cut off at the global 4.
        for (var i = 0; i < GlobalLimit * 2; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(HttpMethod.Post, "/api/v1/auth/login",
                JsonContent.Create(new { email = "nobody@nekohoa.dev", password = "Wrong1!" }), "203.0.113.41"));
    }
}
