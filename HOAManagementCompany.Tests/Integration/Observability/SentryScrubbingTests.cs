using HOAManagementCompany.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Sentry;
using Sentry.AspNetCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Observability;

/// <summary>FR-009 for Sentry: an error report holds no secret that came in a request header.</summary>
public class SentryScrubbingTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    private readonly RecordingSentryTransport _sent = new();

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
        [new("Sentry:Dsn", "https://0123456789abcdef0123456789abcdef@sentry.invalid/1")];

    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.PostConfigure<SentryAspNetCoreOptions>(o => o.Transport = _sent);

    [Fact]
    public async Task ErrorReport_HasNoSecretHeaders()
    {
        var hub = Services.GetRequiredService<IHub>();
        var report = new SentryEvent(new InvalidOperationException("boom"));
        report.Request.Headers["X-Edge-Auth"] = "edge-secret-test";   // 014 FR-002a: on every request from Cloudflare
        report.Request.Headers["X-Scheduler-Secret"] = "scheduler-secret-test";
        report.Request.Headers["User-Agent"] = "Firefox";

        hub.CaptureEvent(report);
        await hub.FlushAsync(TimeSpan.FromSeconds(5));

        var sent = Assert.Single(_sent.Envelopes, e => e.Contains("boom"));
        Assert.DoesNotContain("edge-secret-test", sent);
        Assert.DoesNotContain("scheduler-secret-test", sent);
        Assert.Contains("Firefox", sent);
    }
}
