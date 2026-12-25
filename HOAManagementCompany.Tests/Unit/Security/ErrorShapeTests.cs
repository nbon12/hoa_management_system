using System.Text.Json;
using HOAManagementCompany.Features.Common;
using HOAManagementCompany.Infrastructure.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Security;

// 019-C FR-C5 / T050 (US3 scenario 1): on a deployed non-local environment an unhandled error returns
// only a generic message and a correlation ID — no exception type, message or stack. Full detail is
// returned only in local Development.
public class ErrorShapeTests
{
    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "tests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private const string Secret = "Host=db.internal;Password=hunter2";

    // Records each log call with its level, exception and structured properties.
    private sealed class CapturingLogger : ILogger<GlobalExceptionHandler>
    {
        public List<(LogLevel Level, Exception? Exception, IReadOnlyDictionary<string, object?> Properties)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var properties = new Dictionary<string, object?>();
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                foreach (var pair in pairs)
                    properties[pair.Key] = pair.Value;
            Entries.Add((logLevel, exception, properties));
        }
    }

    private static Task<JsonElement> HandleAsync(string environment, bool? configured = null) =>
        HandleAsync(environment, configured, NullLogger<GlobalExceptionHandler>.Instance, new InvalidOperationException(Secret));

    private static async Task<JsonElement> HandleAsync(
        string environment, bool? configured, ILogger<GlobalExceptionHandler> logger, Exception exception)
    {
        var options = new DevToolsOptions { ExposeExceptionDetail = configured };
        options.ApplyEnvironmentDefaults(new Env(environment));
        var handler = new GlobalExceptionHandler(Options.Create(options), logger);

        var context = new DefaultHttpContext { TraceIdentifier = "trace-019c" };
        context.Response.Body = new MemoryStream();
        Assert.True(await handler.TryHandleAsync(context, exception, CancellationToken.None));

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        return await JsonSerializer.DeserializeAsync<JsonElement>(context.Response.Body);
    }

    [Theory]
    [InlineData("Dev", null)]
    [InlineData("Dev", true)]          // even when configured on, the deployed Dev host stays sanitized
    [InlineData("Staging", null)]
    [InlineData("Production", true)]   // production behavior preserved
    public async Task DeployedNonLocal_ReturnsGenericMessageAndCorrelationIdOnly(string environment, bool? configured)
    {
        var body = await HandleAsync(environment, configured);
        var raw = body.GetRawText();

        Assert.Equal("INTERNAL_ERROR", body.GetProperty("code").GetString());
        Assert.Equal("An unexpected error occurred.", body.GetProperty("message").GetString());
        Assert.Equal("trace-019c", body.GetProperty("correlationId").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("detail").ValueKind);
        Assert.DoesNotContain("hunter2", raw);
        Assert.DoesNotContain(nameof(InvalidOperationException), raw);
        Assert.DoesNotContain("   at ", raw);
    }

    [Fact]
    public async Task LocalDevelopment_ReturnsFullDetail_AndCorrelationId()
    {
        var body = await HandleAsync("Development");

        Assert.Equal("trace-019c", body.GetProperty("correlationId").GetString());
        Assert.Contains(nameof(InvalidOperationException), body.GetProperty("detail").GetString());
        Assert.Contains("hunter2", body.GetProperty("detail").GetString());
    }

    // FR-C5: full detail stays available via server-side logs keyed by the correlation ID the
    // sanitized response returns.
    [Theory]
    [InlineData("Dev", null)]
    [InlineData("Staging", null)]
    [InlineData("Production", true)]
    public async Task DeployedNonLocal_LogsFullExceptionServerSide_KeyedByResponseCorrelationId(string environment, bool? configured)
    {
        var logger = new CapturingLogger();
        var exception = new InvalidOperationException(Secret);

        var body = await HandleAsync(environment, configured, logger, exception);
        var correlationId = body.GetProperty("correlationId").GetString();

        Assert.Equal(JsonValueKind.Null, body.GetProperty("detail").ValueKind);
        var entry = Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
        Assert.Same(exception, entry.Exception);
        Assert.True(entry.Properties.TryGetValue("CorrelationId", out var logged), "error log has no CorrelationId property");
        Assert.Equal(correlationId, logged?.ToString());
    }
}
