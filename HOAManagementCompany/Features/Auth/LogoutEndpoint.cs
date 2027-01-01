using FastEndpoints;
using HOAManagementCompany.Features.Auth.Models;
using HOAManagementCompany.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Auth;

public class LogoutEndpoint(
    AuthService authService,
    IOptions<RefreshCookieOptions> cookieOptions,
    CorsOriginSettings corsOrigins) : EndpointWithoutRequest
{
    public override void Configure()
    {
        Post("/auth/logout");
        // 042: an access token that has just ended must not keep the refresh token alive.
        AllowAnonymous();
        Description(x => x.WithName("Logout").WithTags("Auth"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value
            ?? string.Empty;

        if (userId.Length > 0)
            await authService.LogoutAsync(userId, User.FindFirst(SessionStamp.Claim)?.Value, ct);
        else if (HttpContext.Request.Cookies[RefreshCookieOptions.CookieName] is { Length: > 0 } rawToken
                 && RefreshCookie.IsFromAllowedOrigin(HttpContext, corsOrigins))
            await authService.EndSessionAsync(rawToken, ct);
        // 042: and a page on another site can't make the browser forget its session either.
        // 020-D FR-D1: clear the HttpOnly refresh cookie alongside server-side revocation.
        if (userId.Length > 0 || RefreshCookie.IsFromAllowedOrigin(HttpContext, corsOrigins))
            RefreshCookie.Clear(HttpContext, cookieOptions.Value);
        await SendNoContentAsync(ct);
    }
}
