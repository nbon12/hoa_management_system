// <!-- REPOWISE:START domain=observability -->
// Single owner of the OpenTelemetry pipeline (FR-023). Registers the resource
// (service.name), the OTLP/HTTP-protobuf exporter pointed at the env-configured
// destination (FR-007/FR-015/FR-022), a head-based sampler (FR-027), the sensitive-data
// scrubbing processor (FR-009), and — added by their respective user stories — ASP.NET
// Core + HttpClient + Npgsql instrumentation and the metrics pipeline. The OTLP exporter
// is skipped in the Test environment, where in-memory exporters are appended instead.
// <!-- REPOWISE:END -->

using HOAManagementCompany.Infrastructure.Observability;
using Npgsql;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Sentry.OpenTelemetry;

namespace HOAManagementCompany.Infrastructure.Observability;

public static class ObservabilityServiceCollectionExtensions
{
    /// <summary>
    /// Registers the OpenTelemetry tracing + metrics pipeline and the shared scrubbing
    /// policy. Telemetry-init must never block startup; the caller guards this (FR-008).
    /// </summary>
    public static WebApplicationBuilder AddObservability(this WebApplicationBuilder builder)
    {
        // Snapshot used only for build-time pipeline settings (resource, sampler, exporter
        // endpoint) — these come from OTEL_*/appsettings, available before the host is built.
        var startup = ObservabilityOptions.FromConfiguration(builder.Configuration, builder.Environment);

        // Runtime-bound options/policy: resolved from the FINAL IConfiguration so per-request
        // settings (e.g. CaptureSqlText) reflect overrides applied during host build. The
        // telemetry proxy and the scrubbing processor consume these (FR-007/FR-010).
        builder.Services.AddSingleton(sp => ObservabilityOptions.FromConfiguration(
            sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IHostEnvironment>()));
        builder.Services.AddSingleton(sp => new ScrubbingPolicy(
            sp.GetRequiredService<ObservabilityOptions>().ScrubbedKeys));
        builder.Services.AddSingleton<OtlpTraceScrubber>();

        // 019-C FR-C1: register the Serilog-side scrubbing enricher so `ReadFrom.Services` composes
        // it. The processor below scrubs OTel spans; without this, the Serilog → OTLP log path
        // shipped sensitive fields (e.g. {Email}) un-redacted.
        builder.Services.AddSingleton<Serilog.Core.ILogEventEnricher>(sp =>
            new TelemetryScrubbingEnricher(sp.GetRequiredService<ScrubbingPolicy>()));

        var exportToOtlp = !builder.Environment.IsEnvironment("Test");

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName: startup.ServiceName))
            .WithTracing(tracing =>
            {
                // Head-based, parent-respecting sampler (default 100%, FR-027).
                tracing.SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(startup.TraceSampleRatio)));

                // Source-level scrubbing before anything leaves the process (FR-009). Built from
                // runtime options so the SQL-text gate (FR-010) honors the resolved config.
                tracing.AddProcessor(sp => new TelemetryScrubbingProcessor(
                    sp.GetRequiredService<ScrubbingPolicy>(),
                    sp.GetRequiredService<ObservabilityOptions>().CaptureSqlText,
                    // 027: object keys in outbound storage URLs never reach telemetry.
                    [sp.GetRequiredService<IConfiguration>()["Storage:ServiceUrl"],
                     sp.GetRequiredService<IConfiguration>()["Storage:PublicServiceUrl"]]));

                // Instrumentations are added by their user stories:
                //   US1 → AddAspNetCoreInstrumentation / AddHttpClientInstrumentation
                //   US4 → AddNpgsql
                AddTracingInstrumentation(tracing, startup);

                // FR-023: Sentry gets the same spans, after the scrubbing above, and samples them at its own
                // rate (Program.cs). W3C headers only, for two reasons: Sentry's own headers would override
                // the browser's traceparent (FR-002), and every service this API calls would get them.
                tracing.AddSentry(new CompositeTextMapPropagator([new TraceContextPropagator(), new BaggagePropagator()]));

                if (exportToOtlp)
                    tracing.AddOtlpExporter(o => ConfigureOtlp(o, startup, "traces"));
            })
            .WithMetrics(metrics =>
            {
                AddMetricsInstrumentation(metrics);

                if (exportToOtlp)
                    metrics.AddOtlpExporter(o => ConfigureOtlp(o, startup, "metrics"));
            });

        return builder;
    }

    // Applies the env-configured OTLP destination uniformly to every signal (FR-007).
    // OtlpEndpoint is the OTLP base URL (OTEL_EXPORTER_OTLP_ENDPOINT). An Endpoint set in code is
    // used verbatim for HTTP/protobuf, so the signal path is appended here (FR-022), as the logs
    // exporter (Program.cs) and the browser telemetry proxy already do.
    public static void ConfigureOtlp(OtlpExporterOptions o, ObservabilityOptions options, string signal)
    {
        o.Endpoint = new Uri($"{options.OtlpEndpoint.TrimEnd('/')}/v1/{signal}");
        o.Protocol = OtlpExportProtocol.HttpProtobuf; // FR-022: HTTP/protobuf only.
        if (!string.IsNullOrWhiteSpace(options.OtlpHeaders))
            o.Headers = options.OtlpHeaders;
    }

    // Tracing instrumentation.
    private static void AddTracingInstrumentation(TracerProviderBuilder tracing, ObservabilityOptions options)
    {
        // US1: inbound HTTP server spans + outbound HttpClient spans.
        tracing.AddAspNetCoreInstrumentation();
        tracing.AddHttpClientInstrumentation();

        // US4: PostgreSQL spans via Npgsql's built-in OTel source (FR-004).
        tracing.AddNpgsql();
    }

    // Metrics instrumentation — ASP.NET Core + HttpClient meters give request count,
    // duration histogram, and error rate per endpoint (FR-012).
    private static void AddMetricsInstrumentation(MeterProviderBuilder metrics)
    {
        metrics.AddAspNetCoreInstrumentation();
        metrics.AddHttpClientInstrumentation();

        // US3: custom payment-domain counters (payment.processed / webhook.processed / alert.sent).
        metrics.AddMeter(PaymentMetrics.MeterName);
    }
}
