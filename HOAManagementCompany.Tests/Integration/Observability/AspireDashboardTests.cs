using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Sinks.OpenTelemetry;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Observability;

/// <summary>
/// Spec 005 / US1 against the real dashboard container pinned in <c>docker-compose.yaml</c>.
/// </summary>
public class AspireDashboardTests
{
    // US1-AS1 / US1-IT: "the dashboard loads with no additional authentication or configuration
    // required" — no login page and no browser token.
    [Fact]
    public async Task Dashboard_LoadsAnonymously_WithNoLoginOrToken()
    {
        var baseUri = await AspireDashboardContainer.UiBaseAsync();

        using var noRedirect = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = baseUri };
        var first = await noRedirect.GetAsync("/");
        if (first.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found or HttpStatusCode.TemporaryRedirect)
        {
            var location = first.Headers.Location?.ToString() ?? "";
            Assert.DoesNotContain("login", location, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("token", location, StringComparison.OrdinalIgnoreCase);
        }

        using var client = new HttpClient { BaseAddress = baseUri };
        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("login", response.RequestMessage!.RequestUri!.AbsolutePath, StringComparison.OrdinalIgnoreCase);
    }

    // US1-AS4: backend logs are exported over OTLP directly to the dashboard, correlated with
    // their trace. Uses the same Serilog OTLP sink configuration as Program.cs.
    [Fact]
    public async Task BackendLogs_ExportedViaOtlp_AreAcceptedByDashboard_WithTraceCorrelation()
    {
        var otlp = await AspireDashboardContainer.OtlpBaseAsync();
        var observer = new ObservingHandler();

        using var source = new ActivitySource("aspire-dashboard-tests");
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == source.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);

        string traceId;
        var logger = new LoggerConfiguration()
            .WriteTo.OpenTelemetry(o =>
            {
                o.Endpoint = $"{otlp.ToString().TrimEnd('/')}/v1/logs";
                o.Protocol = OtlpProtocol.HttpProtobuf;
                o.ResourceAttributes = new Dictionary<string, object> { ["service.name"] = "hoa-api" };
                o.HttpMessageHandler = observer;
            })
            .CreateLogger();
        using (var activity = source.StartActivity("request"))
        {
            Assert.NotNull(activity);
            traceId = activity.TraceId.ToHexString();
            logger.Information("Dashboard smoke log {Probe}", "us1-as4");
        }
        await logger.DisposeAsync(); // flushes the batch

        var exchange = Assert.Single(observer.Exchanges);
        Assert.EndsWith("/v1/logs", exchange.Uri);
        Assert.Equal(HttpStatusCode.OK, exchange.Status);
        Assert.Equal(0, OtlpProto.RejectedCount(exchange.ResponseBody));
        // The exported record carries its trace id, so the dashboard correlates it with the trace.
        Assert.Contains(traceId, Convert.ToHexString(exchange.RequestBody), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// US1-AS2 / US1-IT: a browser trace sent to the API's telemetry proxy (the path the Angular
/// app uses) is forwarded to the local dashboard, which accepts it within 30 seconds.
/// </summary>
public class AspireDashboardBrowserTraceTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly ObservingHandler Forward = new();

    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() => new[]
    {
        // No OTEL headers, no account: the endpoint is the only setting, as in docker-compose.
        new KeyValuePair<string, string?>("OTEL_EXPORTER_OTLP_ENDPOINT",
            AspireDashboardContainer.OtlpBaseAsync().GetAwaiter().GetResult().ToString()),
    };

    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.AddHttpClient("telemetry-forward").ConfigurePrimaryHttpMessageHandler(() => Forward);

    [Fact]
    public async Task BrowserTrace_ThroughTelemetryProxy_IsAcceptedByDashboard_Within30Seconds()
    {
        var traceId = Guid.NewGuid().ToByteArray();
        var payload = OtlpProto.TraceRequest("neko-hoa", "resident-dashboard load", traceId, traceId[..8]);
        var content = new ByteArrayContent(payload);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");

        var started = Stopwatch.StartNew();
        var response = await Client.PostAsync("/api/v1/telemetry", content);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        ObservingHandler.Exchange? exchange = null;
        while (started.Elapsed < TimeSpan.FromSeconds(30) && exchange is null)
        {
            exchange = Forward.Exchanges.FirstOrDefault(e => e.RequestBody.AsSpan().SequenceEqual(payload));
            if (exchange is null) await Task.Delay(100);
        }

        Assert.NotNull(exchange);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(30));
        Assert.EndsWith("/v1/traces", exchange.Uri);
        Assert.Equal(HttpStatusCode.OK, exchange.Status);
        Assert.Equal(0, OtlpProto.RejectedCount(exchange.ResponseBody));
    }
}

/// <summary>Passes requests through to the real network and records each request/response.</summary>
public sealed class ObservingHandler : DelegatingHandler
{
    public sealed record Exchange(string Uri, byte[] RequestBody, HttpStatusCode Status, byte[] ResponseBody);

    private readonly List<Exchange> _exchanges = [];

    public ObservingHandler() : base(new HttpClientHandler()) { }

    public IReadOnlyList<Exchange> Exchanges { get { lock (_exchanges) return [.. _exchanges]; } }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var requestBody = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        var response = await base.SendAsync(request, cancellationToken);
        var responseBody = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        lock (_exchanges)
            _exchanges.Add(new Exchange(request.RequestUri!.ToString(), requestBody, response.StatusCode, responseBody));
        return response;
    }

    // The handler is shared across HttpClient instances built by the factory; never dispose the inner handler.
    protected override void Dispose(bool disposing) { }
}
