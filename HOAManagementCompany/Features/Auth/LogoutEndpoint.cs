using FastEndpoints;
using HOAManagementCompany.Features.Auth.Models;
using HOAManagementCompany.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Auth;

public class LogoutEndpoint(
    AuthService authService,
    IOptions<RefreshCookieOptions> cookieOptions) : EndpointWithoutRequest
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
            await authService.LogoutAsync(userId, ct);
        else if (HttpContext.Request.Cookies[RefreshCookieOptions.CookieName] is { Length: > 0 } rawToken)
            await authService.EndSessionAsync(rawToken, ct);
        // 020-D FR-D1: clear the HttpOnly refresh cookie alongside server-side revocation.
        RefreshCookie.Clear(HttpContext, cookieOptions.Value);
        await SendNoContentAsync(ct);
    }
}
