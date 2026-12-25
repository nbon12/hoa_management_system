using System.Text.Json;
using System.Text.Json.Serialization;
using HOAManagementCompany.Infrastructure.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace HOAManagementCompany.Features.AiConnections;

// <!-- REPOWISE:START domain=ai-connections -->
// The addresses that OAuth and MCP clients expect at the root of the host, not under /api/v1 (034
// FR-003). Their shapes, snake_case names and error codes come from RFC 8414, 9728, 7591 and 6749, so they
// are plain minimal-API routes rather than portal endpoints with the portal's error format.
// <!-- REPOWISE:END -->
public static class OAuthProtocol
{
    /// <summary>The authentication scheme that accepts only tokens issued for /mcp.</summary>
    public const string Scheme = "Mcp";
    public const string RateLimit = "oauth";
    private const string ProtectedResource = "/.well-known/oauth-protected-resource";
    private const string AuthorizationServer = "/.well-known/oauth-authorization-server";

    public sealed record RegistrationRequest(
        [property: JsonPropertyName("client_name")] string? ClientName,
        [property: JsonPropertyName("redirect_uris")] List<string>? RedirectUris);

    public static IServiceCollection AddAiConnections(this IServiceCollection services)
    {
        services.AddScoped<AiConnectionService>();
        services.AddScoped<OAuthClients>();
        services.AddHttpClient(OAuthClients.HttpClientName, OAuthClients.ConfigureHttpClient)
            .ConfigurePrimaryHttpMessageHandler(OAuthClients.CreateHandler);

        services.AddAuthentication().AddJwtBearer(Scheme, _ => { });
        services.AddOptions<JwtBearerOptions>(Scheme).Configure<IOptions<AiConnectionOptions>, IConfiguration>((o, options, config) =>
        {
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = options.Value.Issuer,
                ValidAudience = options.Value.Resource,
                IssuerSigningKey = AiConnectionService.AccessTokenKey(config),
                ValidateIssuerSigningKey = true,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ClockSkew = TimeSpan.FromSeconds(30),
            };
            o.Events = new JwtBearerEvents
            {
                OnTokenValidated = async ctx =>
                {
                    var connections = ctx.HttpContext.RequestServices.GetRequiredService<AiConnectionService>();
                    var user = ctx.Principal!;
                    if (!await connections.IsLiveAsync(user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
                            user.FindFirst(AiConnectionService.ConnectionClaim)?.Value, ctx.HttpContext.RequestAborted))
                        ctx.Fail("The connection has ended.");
                },
                OnChallenge = async ctx =>
                {
                    ctx.HandleResponse();
                    var error = ctx.AuthenticateFailure is null ? string.Empty : "error=\"invalid_token\", ";
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    ctx.Response.Headers.WWWAuthenticate =
                        $"Bearer {error}resource_metadata=\"{options.Value.ResourceMetadataUrl}\", scope=\"{AiConnectionService.Scope}\"";
                    await ctx.Response.WriteAsJsonAsync(new { error = "invalid_token" }, ctx.HttpContext.RequestAborted);
                },
            };
        });
        return services;
    }

    /// <summary>Answers 404 for the whole feature while the kill switch is off. Must run before authentication.</summary>
    public static IApplicationBuilder UseAiConnectionSwitch(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var path = ctx.Request.Path;
        if (!ctx.RequestServices.GetRequiredService<IOptions<AiConnectionOptions>>().Value.Enabled
            && (path.StartsWithSegments("/mcp") || path.StartsWithSegments("/oauth") || path.StartsWithSegments(ProtectedResource)
                || path.StartsWithSegments(AuthorizationServer) || path.StartsWithSegments("/api/v1/ai-connections/requests")))
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        await next();
    });

    public static void MapOAuthProtocol(this IEndpointRouteBuilder app)
    {
        // Discovery is fixed text and a made-up token is refused without a query, so only registration has a
        // rate limit. Callers without a known address share one limit, and a stranger who used it up here would
        // otherwise stop every connected app from refreshing. Discovery and tokens opt out of the 019-C global
        // default limiter explicitly for the same reason.
        var routes = app.MapGroup(string.Empty).AllowAnonymous().ExcludeFromDescription();
        foreach (var path in new[] { ProtectedResource, $"{ProtectedResource}/mcp" })
            routes.MapGet(path, (IOptions<AiConnectionOptions> options) => Results.Json(new Dictionary<string, object>
            {
                ["resource"] = options.Value.Resource,
                ["authorization_servers"] = new[] { options.Value.Issuer },
                ["scopes_supported"] = new[] { AiConnectionService.Scope },
                ["bearer_methods_supported"] = new[] { "header" },
                ["resource_name"] = "NekoHOA documents",
            })).DisableRateLimiting();

        routes.MapGet(AuthorizationServer, (IOptions<AiConnectionOptions> options, AppLinks links) => Results.Json(new Dictionary<string, object>
        {
            ["issuer"] = options.Value.Issuer,
            // The portal's own consent page (034 Assumptions). A relative portal URL only happens locally.
            ["authorization_endpoint"] = $"{(links.BaseUrl.Length > 0 ? links.BaseUrl : options.Value.Issuer)}/connect",
            ["token_endpoint"] = $"{options.Value.Issuer}/oauth/token",
            ["registration_endpoint"] = $"{options.Value.Issuer}/oauth/register",
            ["scopes_supported"] = new[] { AiConnectionService.Scope },
            ["response_types_supported"] = new[] { "code" },
            ["grant_types_supported"] = new[] { "authorization_code", "refresh_token" },
            ["token_endpoint_auth_methods_supported"] = new[] { "none" },
            ["code_challenge_methods_supported"] = new[] { "S256" },
            ["client_id_metadata_document_supported"] = true,
            ["authorization_response_iss_parameter_supported"] = true,
        })).DisableRateLimiting();

        routes.MapPost("/oauth/register", async (HttpRequest request, OAuthClients clients, TimeProvider clock, CancellationToken ct) =>
        {
            RegistrationRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<RegistrationRequest>(request.Body, cancellationToken: ct);
            }
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException)
            {
                return Error("invalid_client_metadata", "Send a JSON object of at most 32 KB.");
            }
            if (clients.Register(body?.ClientName, body?.RedirectUris) is not { } client)
                return Error("invalid_redirect_uri", $"Send 1 to {OAuthClients.MaxRedirectUris} redirect_uris that use https, or http on localhost.");
            return Results.Json(new Dictionary<string, object>
            {
                ["client_id"] = client.ClientId,
                ["client_id_issued_at"] = clock.GetUtcNow().ToUnixTimeSeconds(),
                ["client_name"] = client.Name,
                ["redirect_uris"] = client.RedirectUris,
                ["grant_types"] = new[] { "authorization_code", "refresh_token" },
                ["response_types"] = new[] { "code" },
                ["token_endpoint_auth_method"] = "none",
                ["scope"] = AiConnectionService.Scope,
            }, statusCode: StatusCodes.Status201Created);
        }).RequireRateLimiting(RateLimit).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(32 * 1024));

        routes.MapPost("/oauth/token", async (HttpContext http, AiConnectionService connections, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!http.Request.HasFormContentType)
                return Error("invalid_request", "Send application/x-www-form-urlencoded.");
            IFormCollection form;
            try
            {
                form = await http.Request.ReadFormAsync(ct);
            }
            catch (Exception ex) when (ex is InvalidDataException or BadHttpRequestException)
            {
                return Error("invalid_request", "The form can't be read.");
            }
            string? Field(string name) => form.TryGetValue(name, out var value) && value.Count == 1 ? value[0] : null;

            if (Field("resource") is { Length: > 0 } resource && !connections.IsThisResource(resource))
                return Error("invalid_target", "This server only issues tokens for its own /mcp address.");
            IssuedTokens? tokens;
            switch (Field("grant_type"))
            {
                case "authorization_code":
                    tokens = await connections.ExchangeCodeAsync(Field("code"), Field("client_id"), Field("redirect_uri"), Field("code_verifier"), ct);
                    break;
                case "refresh_token":
                    tokens = await connections.RefreshAsync(Field("refresh_token"), Field("client_id"), ct);
                    break;
                default:
                    return Error("unsupported_grant_type", "Use authorization_code or refresh_token.");
            }
            return tokens is null
                ? Error("invalid_grant", "The code or refresh token is wrong, expired or already used.")
                : Results.Json(new Dictionary<string, object>
                {
                    ["access_token"] = tokens.AccessToken,
                    ["token_type"] = "Bearer",
                    ["expires_in"] = tokens.ExpiresIn,
                    ["refresh_token"] = tokens.RefreshToken,
                    ["scope"] = AiConnectionService.Scope,
                });
        }).DisableAntiforgery().DisableRateLimiting().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(32 * 1024));
    }

    private static IResult Error(string error, string description) =>
        Results.Json(new { error, error_description = description }, statusCode: StatusCodes.Status400BadRequest);
}
