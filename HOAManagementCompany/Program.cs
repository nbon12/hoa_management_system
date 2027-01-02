// <!-- REPOWISE:START domain=bootstrap -->
// Middleware pipeline and DI registration — HOAManagementCompany API.
// Observability wiring lives here: Serilog (Console + OTLP/JSON sink, trace/span +
// user-GUID enrichment), Sentry-on-OTel (consumes the OpenTelemetry activity pipeline
// with an independent trace sample rate), and builder.AddObservability() (OTel tracing/
// metrics → OTLP, scrubbing, sampling). Telemetry-init is guarded as non-fatal (FR-008).
// All strongly-typed options groups are bound via AddValidatedOptions(...).ValidateOnStart(),
// so invalid configuration fails the host at startup with a clear error (008-config-validation).
// Startup behavior (apply-migrations / seed / Swagger) and CORS allowed-origins are
// configuration-driven via StartupOptions and Cors:AllowedOrigins (009-dev-auto-deploy), so a
// deployed `Dev` service migrates+seeds and exposes Swagger while Production stays locked down.
// <!-- REPOWISE:END -->

using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Amazon.Runtime;
using Amazon.S3;
using FastEndpoints;
using FastEndpoints.Swagger;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.AiConnections;
using HOAManagementCompany.Features.Common;
using HOAManagementCompany.Features.Payments;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Observability;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Infrastructure.RateLimiting;
using HOAManagementCompany.Infrastructure.Security;
using HOAManagementCompany.Infrastructure.Storage;
using Sentry.OpenTelemetry;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.Options;
using Npgsql;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddJsonFile("appsettings.Secrets.json", optional: true, reloadOnChange: true);

// ── Startup behavior (config-driven; replaces hardcoded IsDevelopment() gating) ──────────────
// Drives migrations/seed/Swagger from the "Startup" section so a deployed `Dev` service behaves
// correctly without running as `Development` (which would leak dev error pages and localhost CORS).
// Defaults preserve existing local Development behavior. See StartupOptions (009-dev-auto-deploy).
var startupOptions = StartupOptions.Resolve(builder.Configuration, builder.Environment);

// ── Serilog ────────────────────────────────────────────────────────────────
// 3-arg form so DI-registered ILogEventSink/ILogEventEnricher (e.g. the integration
// test in-memory sink, the scrubbing + trace enrichers) are composed in via
// ReadFrom.Services. The OTLP sink ships structured logs to the dashboard/vendor; the
// human-readable Console sink is kept for local DX (FR-019/FR-020).
builder.Host.UseSerilog((ctx, services, cfg) =>
{
    cfg.ReadFrom.Configuration(ctx.Configuration)
        .ReadFrom.Services(services)
        .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
        // Global config silences "Microsoft" to Warning; carve this one category back to
        // Information so "Now listening on: ..." / "Application started" still print locally.
        .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
        .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message}{NewLine}{Exception}")
        // 030 FR-040: a DomainException is an expected refusal, logged by GlobalExceptionHandler as
        // its code only. On .NET 9 the exception middleware also logs every exception with its
        // message before the handler runs, and some refusal messages name an invited email.
        .Filter.ByExcluding(e => e.Exception is HOAManagementCompany.Features.Auth.DomainException)
        .Enrich.FromLogContext()
        .Enrich.With(new ActivityTraceEnricher()) // trace_id/span_id on every record (FR-003).
        .Enrich.WithProperty("Environment", ctx.HostingEnvironment.EnvironmentName);

    // Tests use the in-memory sink only — no external OTLP egress in the test path.
    if (!ctx.HostingEnvironment.IsEnvironment("Test"))
    {
        var obs = ObservabilityOptions.FromConfiguration(ctx.Configuration, ctx.HostingEnvironment);
        cfg.WriteTo.OpenTelemetry(o =>
        {
            o.Endpoint = $"{obs.OtlpEndpoint.TrimEnd('/')}/v1/logs";
            o.Protocol = Serilog.Sinks.OpenTelemetry.OtlpProtocol.HttpProtobuf;
            o.ResourceAttributes = new Dictionary<string, object> { ["service.name"] = obs.ServiceName };
            if (!string.IsNullOrWhiteSpace(obs.OtlpHeaders))
                foreach (var pair in obs.OtlpHeaders.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var idx = pair.IndexOf('=');
                    if (idx > 0) o.Headers[pair[..idx].Trim()] = pair[(idx + 1)..].Trim();
                }
        });
    }
});

// ── Sentry (consumes the OpenTelemetry pipeline — Sentry-on-OTel, FR-023) ────
builder.WebHost.UseSentry();
// The SDK also puts a handler of its own on every HttpClient. Next to OpenTelemetry's it would report each call
// twice, the second time with its query, and send Sentry's trace headers to every service this API calls.
foreach (var filter in builder.Services.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Http.IHttpMessageHandlerBuilderFilter)
             && d.ImplementationType?.Namespace?.StartsWith("Sentry", StringComparison.Ordinal) == true).ToList())
    builder.Services.Remove(filter);
builder.Services.Configure<Sentry.AspNetCore.SentryAspNetCoreOptions>(o =>
{
    o.Dsn = builder.Configuration["Sentry:Dsn"] ?? "";
    o.Environment = builder.Environment.EnvironmentName;
    // Sentry keeps its OWN trace sample rate so its quota is decoupled from OTel's 100%
    // default; error capture stays unconditional (FR-013/FR-023/FR-027).
    // A sampler, not TracesSampleRate: that one gives way to the caller's traceparent, in which the browser
    // marks every trace as sampled.
    var sentryTraceSampleRate = builder.Configuration.GetValue<double?>("Observability:SentryTraceSampleRatio") ?? 0.2;
    o.TracesSampler = _ => sentryTraceSampleRate;
    o.UseOpenTelemetry();
    // Broaden the before-send scrub to the FR-009 field set (adds emails, names, etc.).
    var scrubKeys = new[]
    {
        "password", "token", "cardNumber", "cardCvv",
        "routingNumber", "accountNumber", "email", "fullName"
    };
    o.SetBeforeSend((sentryEvent, _) =>
    {
        if (sentryEvent.Request?.Data is IDictionary<string, object?> data)
        {
            foreach (var key in data.Keys.ToList())
                if (scrubKeys.Any(s => key.Contains(s, StringComparison.OrdinalIgnoreCase)))
                    data.Remove(key);
        }
        SentryScrubbing.Clean(sentryEvent.Request);
        return sentryEvent;
    });
    o.SetBeforeSendTransaction((transaction, _) =>
    {
        // Cloud Run asks for this every 30 seconds, which would use up the quota and says nothing.
        if (transaction.Name.EndsWith(" /health", StringComparison.Ordinal)) return null;
        SentryScrubbing.Clean(transaction.Request);
        return transaction;
    });
});

// ── Database ───────────────────────────────────────────────────────────────
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is required.");

// One traced data source shared by both registrations so DB spans carry SQL text (FR-004).
// Registered via a factory so the DI container owns and disposes its connection pool.
builder.Services.AddSingleton(_ => ObservabilityNpgsql.BuildTracedDataSource(connectionString));

// ConfigureWarnings ignores ManyServiceProvidersCreatedWarning: it fires only when 20+ EF internal
// providers are built in one process — a WebApplicationFactory test artifact (many factories per
// run), not a real issue here since the app uses one shared NpgsqlDataSource singleton. Matches the
// suppression IntegrationTestBase already applies, so test factories booting Program don't throw.
builder.Services.AddDbContext<ApplicationDbContext>((sp, o) =>
    o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(), npgsql => npgsql.EnableRetryOnFailure(3))
     .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning)));

builder.Services.AddDbContextFactory<ApplicationDbContext>((sp, o) =>
    o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(), npgsql => npgsql.EnableRetryOnFailure(3))
     .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning)), ServiceLifetime.Scoped);

// ── ASP.NET Core Identity ──────────────────────────────────────────────────
builder.Services.AddIdentityCore<ApplicationUser>(o =>
{
    o.Password.RequireDigit = true;
    o.Password.RequireUppercase = true;
    o.Password.RequireNonAlphanumeric = true;
    o.Password.RequiredLength = 8;
    o.User.RequireUniqueEmail = true;
    // 016-A FR-A4: per-account lockout. The thresholds come from the validated
    // IdentityLockoutOptions (Identity:Lockout, default 10 attempts → 30 minutes) below.
    o.Lockout.AllowedForNewUsers = true;
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddDefaultTokenProviders();

// ── JWT Bearer ─────────────────────────────────────────────────────────────
var jwtSecret = builder.Configuration["Jwt:Secret"]
    ?? throw new InvalidOperationException("Jwt:Secret is required.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
            // 016-A FR-A7: pin the signing algorithm (symmetric HS256) and tighten clock skew.
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = ClaimTypes.NameIdentifier
        };
        // 003 AS7 / contracts ErrorResponse: a missing, malformed or expired token gets the standard
        // { code, message } body instead of an empty 401. The message stays generic (no oracle).
        o.Events = new JwtBearerEvents
        {
            // 042 FR-009: a session ends as soon as the password it was made under is replaced.
            OnTokenValidated = async ctx =>
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<ApplicationDbContext>();
                if (!await HOAManagementCompany.Features.Auth.SessionStamp.IsCurrentAsync(db, ctx.Principal!, ctx.HttpContext.RequestAborted))
                    ctx.Fail("The session has ended.");
            },
            OnChallenge = async ctx =>
            {
                ctx.HandleResponse();
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                ctx.Response.Headers.WWWAuthenticate = "Bearer";
                await ctx.Response.WriteAsJsonAsync(
                    new { code = "UNAUTHORIZED", message = "Authentication is required." }, ctx.HttpContext.RequestAborted);
            },
        };
    });

builder.Services.AddAuthorization();

// ── Validated configuration (008-config-validation) ─────────────────────────
// Every strongly-typed options group is bound AND validated at startup via FluentValidation
// (FluentValidateOptions<T>) + ValidateOnStart, so misconfiguration fails the host fast with a
// clear Section:Field error instead of surfacing later mid-request (FR-001/FR-013). Validation
// is uniform across environments; local/CI satisfy secret presence with placeholder values.
builder.Services.AddValidatedOptions<StorageOptions, StorageOptionsValidator>(
    builder.Configuration, "Storage");
builder.Services.AddValidatedOptions<StripeOptions, StripeOptionsValidator>(
    builder.Configuration, StripeOptions.SectionName, o => o.ApplyEnvironment(builder.Environment));
builder.Services.AddValidatedOptions<PaymentsOptions, PaymentsOptionsValidator>(
    builder.Configuration, PaymentsOptions.SectionName);
builder.Services.AddValidatedOptions<JobsOptions, JobsOptionsValidator>(
    builder.Configuration, JobsOptions.SectionName);
builder.Services.AddValidatedOptions<RefreshCookieOptions, RefreshCookieOptionsValidator>(
    builder.Configuration, RefreshCookieOptions.SectionName);
builder.Services.AddValidatedOptions<TwilioOptions, TwilioOptionsValidator>(
    builder.Configuration, TwilioOptions.SectionName);
builder.Services.AddValidatedOptions<SesOptions, SesOptionsValidator>(
    builder.Configuration, SesOptions.SectionName);
builder.Services.AddValidatedOptions<ObservabilityOptions, ObservabilityOptionsValidator>(
    builder.Configuration, ObservabilityOptions.SectionName);
builder.Services.AddValidatedOptions<RateLimitingOptions, RateLimitingOptionsValidator>(
    builder.Configuration, RateLimitingOptions.SectionName);
builder.Services.AddValidatedOptions<ArcUploadOptions, ArcUploadOptionsValidator>(
    builder.Configuration, ArcUploadOptions.SectionName);
// Document knowledge base (033): upload and conversion limits, and the optional Claude API key.
builder.Services.AddValidatedOptions<DocumentKnowledgeOptions, DocumentKnowledgeOptionsValidator>(
    builder.Configuration, DocumentKnowledgeOptions.SectionName);
builder.Services.AddValidatedOptions<AnthropicOptions, AnthropicOptionsValidator>(
    builder.Configuration, AnthropicOptions.SectionName);
// Portal document chat (035): switch, model and limits.
builder.Services.AddValidatedOptions<DocumentChatOptions, DocumentChatOptionsValidator>(
    builder.Configuration, DocumentChatOptions.SectionName);
// AI connections (034): the remote MCP server, its public address and token lifetimes.
builder.Services.AddValidatedOptions<AiConnectionOptions, AiConnectionOptionsValidator>(
    builder.Configuration, AiConnectionOptions.SectionName);
// 016-A FR-A4: sign-in lockout thresholds, applied to ASP.NET Core Identity.
builder.Services.AddValidatedOptions<IdentityLockoutOptions, IdentityLockoutOptionsValidator>(
    builder.Configuration, IdentityLockoutOptions.SectionName);
builder.Services.AddOptions<IdentityOptions>()
    .Configure<IOptions<IdentityLockoutOptions>>((o, lockout) =>
    {
        o.Lockout.MaxFailedAccessAttempts = lockout.Value.MaxFailedAttempts;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(lockout.Value.LockoutMinutes);
    });
// Company administration (030): invitation limits (R12) and the one origin for emailed links (R10).
builder.Services.AddValidatedOptions<InvitationOptions, InvitationOptionsValidator>(
    builder.Configuration, InvitationOptions.SectionName);
builder.Services.AddValidatedOptions<AppLinksOptions, AppLinksOptionsValidator>(
    builder.Configuration, AppLinksOptions.SectionName, o => o.ApplyEnvironment(builder.Configuration, builder.Environment));
builder.Services.AddSingleton<AppLinks>();
// DevTools toggles are config-gated (not host-name-gated) so they evaluate correctly in the deployed
// `Dev` environment; defaults derive from IsDevLike(env) and are forced off in Production (014 US3).
builder.Services.AddValidatedOptions<DevToolsOptions, DevToolsOptionsValidator>(
    builder.Configuration, DevToolsOptions.SectionName, o => o.ApplyEnvironmentDefaults(builder.Environment));

// The host environment name itself must be one of the known set — fail fast on a mis-set
// ASPNETCORE_ENVIRONMENT (e.g. "prod" instead of "Production", or deployed-"Dev" vs local
// "Development"). The 010 IaC sets this on Cloud Run (FR-006/FR-030); this guards it (constitution §8).
builder.Services.AddValidatedHostEnvironment(builder.Environment);

// ── S3 / MinIO ─────────────────────────────────────────────────────────────
// Resolve the validated StorageOptions (guaranteed non-null/valid post ValidateOnStart) rather
// than a raw, possibly-null bind (FR-011).
builder.Services.AddSingleton<IAmazonS3>(sp =>
{
    var storageOpts = sp.GetRequiredService<IOptions<StorageOptions>>().Value;
    var config = new AmazonS3Config
    {
        ServiceURL = storageOpts.ServiceUrl,
        ForcePathStyle = storageOpts.ForcePathStyle,
        UseHttp = storageOpts.ServiceUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase),
        // Cloudflare R2 does not implement the SDK's default streaming-trailer checksum
        // ("STREAMING-AWS4-HMAC-SHA256-PAYLOAD-TRAILER not implemented" → 501), which silently
        // breaks every PutObject in deployed envs. WhenRequired returns the SDK to a normal,
        // SigV4-signed (x-amz-content-sha256) PUT — integrity is still covered by the signed
        // payload hash + TLS. MinIO tolerates either, so local behaviour is unchanged.
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        // R2 expects SigV4 region "auto"; the SDK can't infer a region from a non-AWS ServiceURL.
        AuthenticationRegion = "auto",
    };
    return new AmazonS3Client(
        new BasicAWSCredentials(storageOpts.AccessKey, storageOpts.SecretKey),
        config);
});
builder.Services.AddScoped<IDocumentStorage, S3DocumentStorage>();

// ── Rate Limiting ──────────────────────────────────────────────────────────
// Per-client limiting (014-post-deploy-hardening): the `auth` and `payments` policies are
// PARTITIONED so one abusive client cannot throttle the whole user base (the prior global,
// partition-less fixed-window limiters were a self-inflicted DoS — token refreshes alone exhausted
// them). `auth` partitions by the true client IP resolved from Cloudflare's `CF-Connecting-IP`
// (trusted only on edge-verified requests; forged headers are ignored → FR-002); `payments`
// partitions by the authenticated user so NAT-shared users keep independent quotas. Un-attributable
// requests collapse to one shared "unknown" bucket with its own strict quota. Thresholds are
// env-tunable via the validated RateLimitingOptions (FR-004). NB: app.UseRateLimiter() runs AFTER
// UseAuthentication/UseAuthorization (below), so HttpContext.User is populated for the `payments`
// partition key.
var rateLimitingOptions = new RateLimitingOptions();
builder.Services.AddRateLimiter(o =>
{
    // Bind inside the configure delegate (which runs at options-build time, after
    // WebApplication.CreateBuilder) so host/test configuration overrides are honored — same reason
    // the telemetry permit is read here. Binding at registration time would capture only the
    // appsettings defaults and ignore later in-memory overrides (e.g. WebApplicationFactory tests).
    builder.Configuration.GetSection(RateLimitingOptions.SectionName).Bind(rateLimitingOptions);
    o.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            ClientIdentityResolver.ResolveAuthPartition(httpContext, rateLimitingOptions.TrustedEdge),
            partitionKey => new FixedWindowRateLimiterOptions
            {
                PermitLimit = PermitsFor(partitionKey, rateLimitingOptions.AuthPermitsPerMinute, rateLimitingOptions),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    o.AddPolicy("payments", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            ClientIdentityResolver.ResolvePaymentsPartition(httpContext),
            partitionKey => new FixedWindowRateLimiterOptions
            {
                PermitLimit = PermitsFor(partitionKey, rateLimitingOptions.PaymentsPermitsPerMinute, rateLimitingOptions),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Board writes (027 research R9): votes, info requests, outcomes and ARC settings are
    // user-generated content, partitioned per authenticated user like `payments`.
    o.AddPolicy("board-writes", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            ClientIdentityResolver.ResolvePaymentsPartition(httpContext),
            partitionKey => new FixedWindowRateLimiterOptions
            {
                PermitLimit = PermitsFor(partitionKey, rateLimitingOptions.BoardWritesPermitsPerMinute, rateLimitingOptions),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Resident architectural-request writes (029 research R9): drafts, uploads, submit, reply,
    // withdraw and revise are user-generated content, partitioned per authenticated user.
    o.AddPolicy("resident-writes", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            ClientIdentityResolver.ResolvePaymentsPartition(httpContext),
            partitionKey => new FixedWindowRateLimiterOptions
            {
                PermitLimit = PermitsFor(partitionKey, rateLimitingOptions.ResidentWritesPermitsPerMinute, rateLimitingOptions),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Document search and links (033): ranked full-text queries, partitioned per authenticated user.
    o.AddPolicy("document-reads", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            ClientIdentityResolver.ResolvePaymentsPartition(httpContext),
            partitionKey => new FixedWindowRateLimiterOptions
            {
                PermitLimit = PermitsFor(partitionKey, rateLimitingOptions.DocumentReadsPermitsPerMinute, rateLimitingOptions),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Conversion steps (033): the open page asks for these by itself, so they can't use up the person's own writes.
    o.AddPolicy("conversion-steps", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            ClientIdentityResolver.ResolvePaymentsPartition(httpContext),
            partitionKey => new FixedWindowRateLimiterOptions
            {
                PermitLimit = PermitsFor(partitionKey, rateLimitingOptions.ConversionStepsPermitsPerMinute, rateLimitingOptions),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // MCP calls (034), per person, whichever of their AI apps makes them.
    o.AddPolicy("mcp", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            ClientIdentityResolver.ResolvePaymentsPartition(httpContext),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rateLimitingOptions.McpPermitsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // OAuth client registration (034). An AI provider's servers share a few addresses, so the limit is well
    // above a person's. OAuthProtocol says why discovery and tokens have none.
    o.AddPolicy(HOAManagementCompany.Features.AiConnections.OAuthProtocol.RateLimit, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            ClientIdentityResolver.ResolveAuthPartition(httpContext, rateLimitingOptions.TrustedEdge),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rateLimitingOptions.OAuthPermitsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Browser telemetry proxy limiter (019-C FR-C3). Partitioned by the trusted-edge client IP on
    // edge-verified requests: behind the edge the connection address is the edge's, so keying on it
    // put every real user in one bucket. Requests that aren't edge-verified keep the per-connection
    // bucket they had before (ClientIdentityResolver.ResolveClientPartition), so an environment with
    // no edge secret configured doesn't collapse every user into one bucket. Env-tunable.
    var telemetryPermits = builder.Configuration.GetValue<int?>("Observability:TelemetryProxyRateLimitPerMinute") ?? 120;
    o.AddPolicy("telemetry", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            ClientIdentityResolver.ResolveClientPartition(httpContext, rateLimitingOptions.TrustedEdge),
            partitionKey => new FixedWindowRateLimiterOptions
            {
                PermitLimit = telemetryPermits,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Global default (019-C FR-C4): every endpoint WITHOUT a named policy — anonymous registration,
    // reads, the rest — is limited per client: the signed-in user when there is one, else the
    // trusted-edge client IP, else the connection address. Endpoints with their own policy (or
    // that opt out), unmatched routes and the /health probe are left alone. Generous by design: it is a
    // backstop against floods, not a product quota.
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        var endpoint = httpContext.GetEndpoint();
        // No endpoint (a 404) does no work, so it isn't counted: junk traffic can't fill a client's
        // bucket. System paths (scheduler jobs, the Stripe webhook, OAuth discovery/token) opt out
        // with DisableRateLimiting so nothing a stranger does can stop them.
        if (endpoint is null
            || httpContext.Request.Path.StartsWithSegments("/health")
            || endpoint?.Metadata.GetMetadata<EnableRateLimitingAttribute>() is not null
            || endpoint?.Metadata.GetMetadata<DisableRateLimitingAttribute>() is not null)
            return RateLimitPartition.GetNoLimiter("policied");

        var user = ClientIdentityResolver.ResolvePaymentsPartition(httpContext);
        var key = user != ClientIdentityResolver.UnknownPartition
            ? "user:" + user
            : "client:" + ClientIdentityResolver.ResolveClientPartition(httpContext, rateLimitingOptions.TrustedEdge);
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rateLimitingOptions.GlobalPermitsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
});

// The shared "unknown" partition gets its own (strict) quota, never the per-client quota.
static int PermitsFor(string partitionKey, int clientPermits, RateLimitingOptions options) =>
    partitionKey == ClientIdentityResolver.UnknownPartition ? options.UnknownPermitsPerMinute : clientPermits;

// ── CORS ───────────────────────────────────────────────────────────────────
// Origins are configuration-driven via Cors:AllowedOrigins so each environment sets its own
// (Dev → the Cloudflare Pages Dev origin); local Development falls back to localhost when unset
// (009-dev-auto-deploy). The explicit header list covers: JWT bearer, content negotiation, W3C
// trace context (traceparent/tracestate/baggage), and the non-safelisted Content-Type values
// (application/x-protobuf) used by the browser telemetry proxy (FR-028). AllowAnyHeader/
// AllowAnyMethod are intentionally NOT used (SonarCloud S5122).
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
if (corsOrigins is null || corsOrigins.Length == 0)
    corsOrigins = ["http://localhost:4200", "https://localhost:4200"];

// Cloudflare Pages preview deployments use a per-deploy origin (https://<hash>.nekohoa-dev.pages.dev)
// that can't be enumerated up front, so the post-deploy Playwright smoke gate (which loads the preview
// URL and logs in against this API) was blocked by CORS. Cors:AllowedOriginSuffixes lets Dev allow any
// host under a trusted suffix; it is set ONLY for Dev, so Production keeps its exact-origin allow-list.
var corsSuffixes = builder.Configuration.GetSection("Cors:AllowedOriginSuffixes").Get<string[]>() ?? [];

// 020-D: expose the RESOLVED policy (incl. the localhost fallback above) so the refresh
// endpoint's Origin check can never diverge from what the CORS middleware allows.
builder.Services.AddSingleton(new CorsOriginSettings(corsOrigins, corsSuffixes));

builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.SetIsOriginAllowed(origin => CorsOriginPolicy.IsAllowed(origin, corsOrigins, corsSuffixes))
     .WithHeaders(
         "Authorization", "Content-Type", "Accept",
         "traceparent", "tracestate", "baggage")
     .WithMethods("GET", "POST", "PUT", "DELETE", "PATCH", "OPTIONS")
     .AllowCredentials()));

// ── Exception Handler ──────────────────────────────────────────────────────
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

// ── Health Checks ──────────────────────────────────────────────────────────
builder.Services.AddHealthChecks();

// ── FastEndpoints + Swagger ────────────────────────────────────────────────
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient(); // used by the browser telemetry proxy forward (FR-029)
builder.Services.AddFastEndpoints();

if (startupOptions.EnableSwagger)
    builder.Services.SwaggerDocument(o => o.DocumentSettings = s =>
    {
        s.Title = "NekoHOA API";
        s.Version = "v1";
    });

// ── Feature Services ───────────────────────────────────────────────────────
builder.Services.AddScoped<HOAManagementCompany.Features.Auth.AuthService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Auth.EmailVerificationService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Auth.ClaimCodeService>();
// Verification/claim-code delivery: SES email when configured, otherwise audit-log only
// (local dev / CI, where no SES credentials exist). When e2e test support is enabled
// (Dev/PR/Test — never Production/Staging), the notifier is decorated so delivered codes are
// also captured in the in-memory AuthCodeVault for the gated /e2e/auth-codes seam (020-D FR-D11).
builder.Services.AddSingleton<HOAManagementCompany.Features.DevTools.AuthCodeVault>();
builder.Services.AddScoped<HOAManagementCompany.Features.Auth.IAuthNotifier>(sp =>
{
    var emailProvider = sp.GetServices<HOAManagementCompany.Infrastructure.Payments.Alerts.IAlertProvider>()
        .FirstOrDefault(p => p.Channel == "email");
    HOAManagementCompany.Features.Auth.IAuthNotifier notifier = emailProvider is { IsConfigured: true }
        ? new HOAManagementCompany.Features.Auth.EmailAuthNotifier(
            emailProvider,
            sp.GetRequiredService<ILogger<HOAManagementCompany.Features.Auth.EmailAuthNotifier>>())
        : new HOAManagementCompany.Features.Auth.LoggingAuthNotifier(
            sp.GetRequiredService<ILogger<HOAManagementCompany.Features.Auth.LoggingAuthNotifier>>());
    return DevToolsOptions.KeepsEmailedCodes(builder.Configuration, builder.Environment)
        ? new HOAManagementCompany.Features.DevTools.VaultingAuthNotifier(
            notifier, sp.GetRequiredService<HOAManagementCompany.Features.DevTools.AuthCodeVault>())
        : notifier;
});
builder.Services.AddSingleton(HOAManagementCompany.Features.Auth.PasswordTiming.Default);
builder.Services.AddScoped<HOAManagementCompany.Features.Auth.AccountNotices>();
builder.Services.AddScoped<HOAManagementCompany.Features.Auth.PasswordService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Dashboard.DashboardService>();
// Invitations (030 R6): one lifecycle for every kind, with a handler per kind for what it offers.
// The dev vault keeps each emailed link only where e2e test support is enabled (T054).
builder.Services.AddScoped<HOAManagementCompany.Features.Board.SenderAuthority>();
builder.Services.AddScoped<HOAManagementCompany.Features.Invitations.InvitationService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Company.CompanyAdministratorService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Company.CommunityLifecycleService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Invitations.IInvitationOfferHandler,
    HOAManagementCompany.Features.Invitations.CompanyAdministratorOfferHandler>();
builder.Services.AddScoped<HOAManagementCompany.Features.Invitations.IInvitationOfferHandler,
    HOAManagementCompany.Features.Invitations.MembershipOfferHandler>();
builder.Services.AddScoped<HOAManagementCompany.Features.Invitations.IInvitationOfferHandler,
    HOAManagementCompany.Features.Invitations.ResidencyOfferHandler>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Settings.MembershipService>();
builder.Services.AddSingleton<HOAManagementCompany.Features.Invitations.IInvitationLinkObserver>(sp =>
    DevToolsOptions.KeepsEmailedCodes(sp.GetRequiredService<IConfiguration>(), builder.Environment)
        ? new HOAManagementCompany.Features.DevTools.VaultingInvitationLinkObserver(
            sp.GetRequiredService<HOAManagementCompany.Features.DevTools.AuthCodeVault>())
        : new HOAManagementCompany.Features.Invitations.NoInvitationLinkObserver());
// Board member experience (025-board-overall-design). The single community-scope
// resolver every board-side endpoint authorizes through (FR-012), and the
// numbers on Community Home (044).
builder.Services.AddScoped<HOAManagementCompany.Features.Board.ICommunityScopeResolver,
    HOAManagementCompany.Features.Board.CommunityScopeResolver>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Home.CommunityFigures>();
foreach (var metric in HOAManagementCompany.Features.Board.Home.HomeMetrics.All)
    builder.Services.AddSingleton(metric);
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.PaymentService>();
// Stripe payments (006-stripe-payments). Gateway is the network adapter; the rest is testable logic.
builder.Services.AddSingleton<HOAManagementCompany.Infrastructure.Payments.IStripeGateway,
    HOAManagementCompany.Infrastructure.Payments.StripeGateway>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Services.FeeCalculator>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Services.IdempotencyService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Services.PaymentConfigService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Ledger.LedgerService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Ledger.AllocationService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Webhooks.WebhookProcessor>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Jobs.ReconciliationService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Recurring.RecurringDraftService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Dues.DuesCalendar>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Dues.DuesService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Recurring.VariableNoticeService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Statements.StatementService>();
// US3 failure alerts (006-stripe-payments): transactional outbox + opt-in alerting.
builder.Services.AddMetrics(); // ensures IMeterFactory is available for PaymentMetrics.
builder.Services.AddSingleton<HOAManagementCompany.Infrastructure.Observability.PaymentMetrics>();
builder.Services.AddSingleton<HOAManagementCompany.Infrastructure.Payments.Alerts.ISesClientFactory,
    HOAManagementCompany.Infrastructure.Payments.Alerts.SesClientFactory>();
builder.Services.AddSingleton<HOAManagementCompany.Infrastructure.Payments.Alerts.IAlertProvider,
    HOAManagementCompany.Infrastructure.Payments.Alerts.TwilioSmsProvider>();
builder.Services.AddSingleton<HOAManagementCompany.Infrastructure.Payments.Alerts.IAlertProvider,
    HOAManagementCompany.Infrastructure.Payments.Alerts.SesEmailProvider>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Alerts.AlertService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Services.DeclinedPaymentRecorder>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Alerts.OutboxDispatcher>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Alerts.SmsOptOutService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Property.PropertyService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Community.CommunityService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Community.PollService>();

// ── Board architectural review (027-board-arc-review) ──────────────────────
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<HOAManagementCompany.Features.Board.Architectural.ArchitecturalReviewOptions>(
    builder.Configuration.GetSection(HOAManagementCompany.Features.Board.Architectural.ArchitecturalReviewOptions.SectionName));
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Architectural.ArcQueries>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Architectural.ArcApplicationFactory>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Architectural.ArcEmailRenderer>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Architectural.ArcSweepService>();

// Resident architectural submission (029): drafts, submit, reads and actions, all scoped to the
// caller's active property by ResidentArcScope.
builder.Services.AddScoped<HOAManagementCompany.Features.Property.Architectural.ResidentArcScope>();
builder.Services.AddScoped<HOAManagementCompany.Features.Property.Architectural.ArcAttachmentValidator>();
builder.Services.AddScoped<HOAManagementCompany.Features.Property.Architectural.ResidentArcDraftService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Property.Architectural.ResidentArcSubmitService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Property.Architectural.ResidentArcQueries>();
builder.Services.AddScoped<HOAManagementCompany.Features.Property.Architectural.ResidentArcActionsService>();

// ── Company administration (030-company-administration) ───────────────────
builder.Services.AddScoped<HOAManagementCompany.Features.Company.ICompanyContext,
    HOAManagementCompany.Features.Company.CompanyContext>();
builder.Services.AddScoped<HOAManagementCompany.Features.Company.CompanyEmailRenderer>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Residents.ResidentRemovalService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Homes.HomeService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Dues.DuesSettingsService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Balances.BalancesService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Balances.EntryService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Posts.PostService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Posts.PostMail>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Posts.PostMailJob>();
builder.Services.AddScoped<HOAManagementCompany.Features.Notifications.NotificationPreferences>();
builder.Services.AddScoped<HOAManagementCompany.Features.Notifications.NotificationLinks>();
builder.Services.AddScoped<HOAManagementCompany.Features.Notifications.NotificationSettingsService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Payments.Alerts.PaymentAlertSettings>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Violations.ViolationPhotoStore>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Violations.ViolationMail>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Violations.ViolationQueries>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Violations.ViolationService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Residents.ResidentAccess>();

// ── Document knowledge base (033-document-knowledge) ──────────────────────
builder.Services.AddScoped<HOAManagementCompany.Features.Documents.DocumentScopeResolver>();
builder.Services.AddScoped<HOAManagementCompany.Features.Documents.DocumentKnowledgeService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Documents.KnowledgeToolbox>();
builder.Services.AddScoped<HOAManagementCompany.Features.Documents.DocumentConversionService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Documents.IDocumentConverter,
    HOAManagementCompany.Features.Documents.ClaudeDocumentConverter>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Documents.LibraryService>();
builder.Services.AddScoped<HOAManagementCompany.Features.Board.Responsibilities.ResponsibilityService>();
builder.Services.AddSingleton<HOAManagementCompany.Features.Documents.AnthropicClientFactory>();
// The SDK applies its own timeouts and a streamed answer can outlast HttpClient's 100-second default.
builder.Services.AddHttpClient(HOAManagementCompany.Features.Documents.AnthropicClientFactory.HttpClientName,
    http => http.Timeout = Timeout.InfiniteTimeSpan);

// ── Portal document chat (035-document-chat) ──────────────────────────────
builder.Services.AddScoped<HOAManagementCompany.Features.DocumentChat.ChatAccess>();
builder.Services.AddScoped<HOAManagementCompany.Features.DocumentChat.DocumentChatService>();

// ── AI connections: MCP server and OAuth (034-mcp-connector) ──────────────
builder.Services.AddAiConnections();
builder.Services.AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "nekohoa-documents", Title = "NekoHOA documents", Version = "1.0.0" };
        o.ServerInstructions = HOAManagementCompany.Features.Documents.KnowledgeText.Instructions;
    })
    .WithHttpTransport(o => o.Stateless = true)
    .WithTools<HOAManagementCompany.Features.AiConnections.KnowledgeTools>();

// ── Seeder (registered for DI so --seed flag can resolve it) ───────────────
builder.Services.AddScoped<HOAManagementCompany.Seed.DatabaseSeeder>();
builder.Services.AddScoped<HOAManagementCompany.Seed.DocumentStorageInitializer>();

// ── OpenTelemetry Observability ────────────────────────────────────────────
// Telemetry-init failures MUST never block startup (FR-008/US1 AS3).
try
{
    builder.AddObservability();
}
catch (Exception ex)
{
    Console.Error.WriteLine(
        $"[Observability] OpenTelemetry initialization failed; continuing without telemetry: {ex.Message}");
}

// ═══════════════════════════════════════════════════════════════════════════
var app = builder.Build();

// Check every setting before anything below touches the database. ValidateOnStart alone runs in app.Run(), which is
// after the migrations: a version with a bad setting would refuse to start but leave its schema behind (046 FR-012).
app.Services.GetRequiredService<IStartupValidator>().Validate();

// ── --seed CLI flag (T068 amendment) — bootstrap glue lives in StartupTasks (009) ─────────
var seedExitCode = await StartupTasks.RunSeedCommandAsync(app, args);
if (seedExitCode is not null)
    return seedExitCode.Value;

// ── --grant-company-admin setup step (030 FR-038) — every environment; never an HTTP route ──
var setupExitCode = await StartupTasks.RunGrantCompanyAdminCommandAsync(app, args);
if (setupExitCode is not null)
    return setupExitCode.Value;

// ── Middleware Pipeline ────────────────────────────────────────────────────
// 019-C FR-C7: security-header baseline first, so error, CORS-preflight and 429 responses carry it.
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseExceptionHandler();
app.UseCors();
app.UseAiConnectionSwitch();
app.UseAuthentication();
app.UseAuthorization();
// Push the authenticated user's subject GUID into the LogContext BEFORE request logging,
// so the request-completion log (and any request-scoped entry) carries user_id (FR-011).
app.UseMiddleware<TraceEnrichmentMiddleware>();
app.UseSerilogRequestLogging(o =>
{
    o.EnrichDiagnosticContext = (diag, ctx) =>
    {
        diag.Set("CorrelationId", ctx.TraceIdentifier);
        diag.Set("UserId", ctx.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "anonymous");
    };
});
app.UseRateLimiter();

app.MapHealthChecks("/health");

// 034: OAuth discovery and tokens at the root of the host, and the MCP server itself.
app.MapOAuthProtocol();
app.MapMcp("/mcp")
    .RequireAuthorization(p => p.AddAuthenticationSchemes(OAuthProtocol.Scheme).RequireAuthenticatedUser())
    .RequireRateLimiting("mcp");

app.UseFastEndpoints(c =>
{
    c.Endpoints.RoutePrefix = "api/v1";
    c.Errors.StatusCode = 422;
    c.Errors.ResponseBuilder = (failures, ctx, status) =>
    {
        var errors = failures.Select(f => new { field = f.PropertyName, message = f.ErrorMessage });
        return new { code = "VALIDATION_ERROR", message = "One or more validation errors occurred.", errors };
    };
});

if (startupOptions.EnableSwagger)
    app.UseSwaggerGen();

// Apply migrations and/or seed at startup, driven by config (009-dev-auto-deploy). The imperative
// side-effects live in StartupTasks (excluded from coverage — they need a live database); the
// decision logic is the config-driven StartupOptions, which is unit-tested.
await StartupTasks.ApplyStartupDatabaseAsync(app, startupOptions);

app.Run();
return 0;

public partial class Program { }
