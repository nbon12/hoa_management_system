using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HOAManagementCompany.Tests.Fixtures;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Security;

// 019-C FR-C3 / FR-C4 (US2 scenarios 2 and 3): the telemetry limiter partitions by the verified
// trusted-edge client identity, not the shared edge address; and endpoints without a named policy —
// anonymous ones included — fall under a per-client global default limiter.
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
        ["RateLimiting:AuthPermitsPerMinute"] = GlobalLimit.ToString(),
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
    public async Task AnonymousRegistration_IsRateLimited()
    {
        // Registration carries the per-client `auth` policy (016-A FR-A2), set to GlobalLimit here.
        HttpContent Register() => JsonContent.Create(new
        {
            verificationToken = "not-a-real-proof", claimCode = "XXXX-XXXX", firstName = "A", lastName = "B",
            password = "Password1!Password1!"
        });

        for (var i = 0; i < GlobalLimit; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Post, "/api/v1/auth/register", Register(), "203.0.113.30"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Post, "/api/v1/auth/register", Register(), "203.0.113.30"));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Post, "/api/v1/auth/register", Register(), "198.51.100.31"));
    }

    [Fact]
    public async Task AnonymousEndpointWithoutAPolicy_FallsUnderTheGlobalDefaultLimiter()
    {
        // The e2e test-support lookup is anonymous with no named policy (it answers 404 while disabled,
        // but only after the global limiter has counted the matched endpoint).
        const string url = "/api/v1/e2e/auth-codes";

        for (var i = 0; i < GlobalLimit; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Get, url, null, "203.0.113.50"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Get, url, null, "203.0.113.50"));

        // Per client: another client is unaffected.
        Assert.NotEqual(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Get, url, null, "198.51.100.51"));
    }

    [Fact]
    public async Task SystemPaths_AndUnmatchedRoutes_AreNeverInTheGlobalLimiter()
    {
        // Scheduler jobs hit the run.app host directly (no edge header), so they and Stripe share the
        // "unknown" bucket with any stranger. Fill it with junk 404s and unpolicied calls first...
        for (var i = 0; i < GlobalLimit * 2; i++)
            Assert.Equal(HttpStatusCode.NotFound, await SendAsync(HttpMethod.Post, "/api/v1/no-such-route", null, null));
        for (var i = 0; i < GlobalLimit; i++)
            await SendAsync(HttpMethod.Get, "/api/v1/e2e/auth-codes", null, null);
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Get, "/api/v1/e2e/auth-codes", null, null));

        // ...then every system path still gets through.
        foreach (var url in new[]
                 {
                     "/api/v1/payments/jobs/run-drafts", "/api/v1/payments/jobs/reconcile", "/api/v1/payments/jobs/post-dues",
                     "/api/v1/architectural/jobs/sweep", "/api/v1/documents/jobs/convert", "/api/v1/community/jobs/send-posts",
                     "/api/v1/payments/webhooks/stripe",
                 })
            for (var i = 0; i < GlobalLimit * 2; i++)
                Assert.NotEqual(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Post, url,
                    new StringContent("{}", System.Text.Encoding.UTF8, "application/json"), null));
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

        // Telemetry has its own policy (3/min here). Its requests do not spend the global bucket: the
        // same client can still make GlobalLimit un-policied calls afterwards.
        for (var i = 0; i < TelemetryLimit; i++)
            await SendAsync(HttpMethod.Post, "/api/v1/telemetry", Otlp(), "203.0.113.41");
        for (var i = 0; i < GlobalLimit; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, await SendAsync(HttpMethod.Get, "/api/v1/e2e/auth-codes", null, "203.0.113.41"));
    }
}
