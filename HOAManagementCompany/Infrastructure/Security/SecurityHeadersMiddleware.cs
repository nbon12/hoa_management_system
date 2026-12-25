// <!-- REPOWISE:START domain=security-headers -->
// 019-C FR-C7: the API's own security-header baseline, so responses are hardened whether or not the
// edge injects headers. Every header is set only when absent, so a header an endpoint (or a later
// edge rule) sets deliberately is never duplicated or contradicted. The API serves JSON, so the CSP
// forbids everything; the Swagger UI (local/dev only) is left out of the CSP so it can load.
// HSTS is sent outside local Development only (a localhost HSTS pin breaks other local apps).
// <!-- REPOWISE:END -->

namespace HOAManagementCompany.Infrastructure.Security;

public sealed class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    public const string Hsts = "max-age=31536000; includeSubDomains";
    public const string ApiContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'";

    private readonly bool _sendHsts = !environment.IsDevelopment();

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.TryAdd("X-Content-Type-Options", "nosniff");
            headers.TryAdd("X-Frame-Options", "DENY");
            headers.TryAdd("Referrer-Policy", "no-referrer");
            headers.TryAdd("Cross-Origin-Opener-Policy", "same-origin");
            headers.TryAdd("Permissions-Policy", "camera=(), microphone=(), geolocation=()");
            if (!context.Request.Path.StartsWithSegments("/swagger"))
                headers.TryAdd("Content-Security-Policy", ApiContentSecurityPolicy);
            if (_sendHsts)
                headers.TryAdd("Strict-Transport-Security", Hsts);
            return Task.CompletedTask;
        });
        return next(context);
    }
}
