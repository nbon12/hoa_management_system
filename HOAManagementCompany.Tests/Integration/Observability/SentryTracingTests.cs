using HOAManagementCompany.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Sentry;
using Sentry.AspNetCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Observability;

/// <summary>005 FR-023: Sentry gets the spans that OpenTelemetry makes, and samples them at its own rate.</summary>
public abstract class SentryTracingTestBase(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    protected const string TraceId = "0af7651916cd43dd8448eb211c80319c";

    protected RecordingSentryTransport Sent { get; } = new();

    protected abstract string SampleRatio { get; }

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() =>
    [
        new("Sentry:Dsn", "https://0123456789abcdef0123456789abcdef@sentry.invalid/1"),
        new("Observability:SentryTraceSampleRatio", SampleRatio),
    ];

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.PostConfigure<SentryAspNetCoreOptions>(o => o.Transport = Sent);
        services.AddHttpClient("outgoing").ConfigurePrimaryHttpMessageHandler(() => new Echo());
    }

    /// <summary>Answers with the names of the headers it got.</summary>
    private sealed class Echo : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage { Content = new StringContent(string.Join(' ', request.Headers.Select(h => h.Key))) });
    }

    protected async Task<string[]> TransactionsAfterARequestAsync(string path = "/api/v1/auth/me")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{path}?email=dana@example.com");
        request.Headers.Add("traceparent", $"00-{TraceId}-b7ad6b7169203331-01");
        request.Headers.Add("X-Edge-Auth", "edge-secret-test");
        request.Headers.Referrer = new Uri("https://app.example.com/homes?search=dana@example.com");
        await Client.SendAsync(request);
        await RequestSpanAsync(path);   // The span has ended, so Sentry has it.
        await SentrySdk.FlushAsync(TimeSpan.FromSeconds(5));
        return [.. Sent.Envelopes.Where(e => e.Contains("\"type\":\"transaction\""))];
    }
}

public class SentryTracingTests(TestDatabaseFixture fixture) : SentryTracingTestBase(fixture)
{
    protected override string SampleRatio => "1.0";

    [Fact]
    public async Task Request_IsSentAsATransactionOfTheBrowsersTrace_WithoutItsQuery()
    {
        var transaction = Assert.Single(await TransactionsAfterARequestAsync());

        Assert.Contains("auth/me", transaction);
        Assert.Contains(TraceId, transaction);   // FR-002
        Assert.DoesNotContain("dana@example.com", transaction);   // FR-009
        Assert.DoesNotContain("edge-secret-test", transaction);
    }

    // Some calls go to hosts that an outside caller names, such as a client's metadata document.
    [Fact]
    public async Task OutgoingCall_CarriesNoSentryHeaders_AndIsReportedOnceWithoutItsQuery()
    {
        var client = Services.GetRequiredService<IHttpClientFactory>().CreateClient("outgoing");
        var hub = Services.GetRequiredService<IHub>();
        var work = hub.StartTransaction("work", "test");
        hub.ConfigureScope(scope => scope.Transaction = work);

        var headers = (await client.GetStringAsync("https://elsewhere.example.com/?t=link-token-test")).Split(' ');
        work.Finish();
        hub.CaptureMessage("after the call");   // Carries the breadcrumbs.
        await hub.FlushAsync(TimeSpan.FromSeconds(5));

        Assert.DoesNotContain("sentry-trace", headers);
        Assert.DoesNotContain("baggage", headers);
        Assert.Contains(Sent.Envelopes, e => e.Contains("after the call"));
        Assert.All(Sent.Envelopes, e => Assert.DoesNotContain("link-token-test", e));
    }

    [Fact]
    public async Task HealthCheck_IsNotSent() => Assert.Empty(await TransactionsAfterARequestAsync("/health"));
}

public class SentryTracingOffTests(TestDatabaseFixture fixture) : SentryTracingTestBase(fixture)
{
    protected override string SampleRatio => "0";

    [Fact]
    public async Task AtRateZero_NoTransactionIsSent_ThoughOpenTelemetryHasTheSpan() =>
        Assert.Empty(await TransactionsAfterARequestAsync());
}
