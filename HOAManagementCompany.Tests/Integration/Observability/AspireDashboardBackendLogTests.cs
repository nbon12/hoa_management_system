using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Observability;

/// <summary>
/// US1-AS4 through the backend's own logging configuration: "Given the local development stack
/// is running, When the .NET backend emits logs, Then those logs are exported via OTLP directly
/// to the local Aspire Dashboard and are visible there, correlated with their traces."
/// The real <c>Program</c> host runs as <c>Development</c> (as the compose <c>api</c> service
/// does), so Program.cs's Serilog OTLP sink and <c>ActivityTraceEnricher</c> are what export the
/// log. Its <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> points at a pass-through relay in front of the
/// dashboard container, which records each exchange without changing it.
/// </summary>
public class AspireDashboardBackendLogTests(TestDatabaseFixture fixture) : IClassFixture<TestDatabaseFixture>
{
    [Fact]
    public async Task BackendRequestLog_FromProgramSerilogConfig_ReachesDashboardLogsEndpoint_WithRequestTraceId()
    {
        var dashboard = await AspireDashboardContainer.OtlpBaseAsync();
        await using var relay = OtlpRelay.Start(dashboard);
        var connectionString = await fixture.CreateFreshDatabaseAsync();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("environment", "Development");
            // The only telemetry setting, exactly as in docker-compose's api service.
            b.UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", relay.BaseUri.ToString().TrimEnd('/'));
            b.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            b.UseSetting("Startup:ApplyMigrations", "false");
            b.UseSetting("Startup:SeedData", "false");
            b.UseSetting("Storage:ServiceUrl", fixture.MinioEndpoint);
            b.UseSetting("Storage:PublicServiceUrl", fixture.MinioEndpoint);
            b.UseSetting("Storage:AccessKey", fixture.MinioAccessKey);
            b.UseSetting("Storage:SecretKey", fixture.MinioSecretKey);
            b.UseSetting("Sentry:Dsn", "");
        });
        using var client = factory.CreateClient();

        // The request joins a known trace, so every request-scoped log belongs to it.
        var traceId = Convert.ToHexString(Guid.NewGuid().ToByteArray()).ToLowerInvariant();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/us1-as4-log-probe");
        request.Headers.Add("traceparent", $"00-{traceId}-{traceId[..16]}-01");
        await client.SendAsync(request);

        // The backend's batched export must reach the dashboard within 30 seconds.
        var deadline = DateTime.UtcNow.AddSeconds(30);
        OtlpRelay.Exchange? match = null;
        while (match is null && DateTime.UtcNow < deadline)
        {
            match = relay.Exchanges.FirstOrDefault(e =>
                Encoding.UTF8.GetString(e.RequestBody).Contains(traceId, StringComparison.Ordinal));
            if (match is null) await Task.Delay(250);
        }

        Assert.True(match is not null,
            $"no OTLP export carrying trace {traceId} reached the dashboard; saw: " +
            string.Join(", ", relay.Exchanges.Select(e => $"{e.Path} {(int)e.Status}")));
        // Exported over OTLP/HTTP protobuf to the dashboard's logs receiver…
        Assert.Equal("/v1/logs", match!.Path);
        Assert.Equal("application/x-protobuf", match.ContentType);
        // …which accepted every record.
        Assert.Equal(HttpStatusCode.OK, match.Status);
        Assert.Equal(0, OtlpProto.RejectedCount(match.ResponseBody));
        // Correlated with the request's trace: ActivityTraceEnricher's trace_id attribute
        // (hex text — the native LogRecord.trace_id field is raw bytes, not this string).
        var body = Encoding.UTF8.GetString(match.RequestBody);
        Assert.Contains("trace_id", body, StringComparison.Ordinal);
        Assert.Contains(traceId, body, StringComparison.Ordinal);
    }
}

/// <summary>A pass-through HTTP relay to an OTLP receiver that records every exchange.</summary>
public sealed class OtlpRelay : IAsyncDisposable
{
    public sealed record Exchange(string Path, string? ContentType, byte[] RequestBody, HttpStatusCode Status, byte[] ResponseBody);

    private readonly HttpListener _listener = new();
    private readonly HttpClient _upstream;
    private readonly ConcurrentQueue<Exchange> _exchanges = new();
    private readonly Task _loop;

    private OtlpRelay(Uri upstream)
    {
        var port = FreePort();
        BaseUri = new Uri($"http://127.0.0.1:{port}/");
        _listener.Prefixes.Add(BaseUri.ToString());
        _listener.Start();
        _upstream = new HttpClient { BaseAddress = upstream };
        _loop = Task.Run(LoopAsync);
    }

    public Uri BaseUri { get; }

    public IReadOnlyList<Exchange> Exchanges => _exchanges.ToArray();

    public static OtlpRelay Start(Uri upstream) => new(upstream);

    private async Task LoopAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch (Exception) when (!_listener.IsListening) { return; }
            catch (HttpListenerException) { return; }
            catch (ObjectDisposedException) { return; }
            _ = Task.Run(() => RelayAsync(ctx));
        }
    }

    private async Task RelayAsync(HttpListenerContext ctx)
    {
        using var ms = new MemoryStream();
        await ctx.Request.InputStream.CopyToAsync(ms);
        var requestBody = ms.ToArray();
        var path = ctx.Request.Url!.AbsolutePath;

        using var forward = new HttpRequestMessage(new HttpMethod(ctx.Request.HttpMethod), path)
        {
            Content = new ByteArrayContent(requestBody),
        };
        if (ctx.Request.ContentType is { } contentType)
            forward.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);

        using var response = await _upstream.SendAsync(forward);
        var responseBody = await response.Content.ReadAsByteArrayAsync();
        _exchanges.Enqueue(new Exchange(path, ctx.Request.ContentType?.Split(';')[0].Trim(), requestBody, response.StatusCode, responseBody));

        ctx.Response.StatusCode = (int)response.StatusCode;
        if (response.Content.Headers.ContentType is { } rct) ctx.Response.ContentType = rct.ToString();
        await ctx.Response.OutputStream.WriteAsync(responseBody);
        ctx.Response.Close();
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Stop();
        _listener.Close();
        try { await _loop; } catch { /* listener shut down */ }
        _upstream.Dispose();
    }
}
