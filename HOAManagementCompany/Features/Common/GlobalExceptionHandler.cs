// <!-- REPOWISE:START domain=error-handling -->
// Global exception handler: logs the unhandled exception server-side and returns a consistent,
// client-safe error envelope ({ code, message, correlationId, detail }). 019-C FR-C5: callers outside
// local Development — the internet-reachable deployed `Dev` host included — get only a generic message
// and a correlation ID; `detail` (the full exception) is filled only when
// DevToolsOptions.ExposeExceptionDetail is on, which is possible in local Development alone. The same
// correlation ID is logged with the exception, so support can find the full detail server-side.
// <!-- REPOWISE:END -->

using System.Diagnostics;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Infrastructure.Configuration;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Common;

public class GlobalExceptionHandler(
    IOptions<DevToolsOptions> devToolsOptions,
    ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    private readonly bool _exposeDetail = devToolsOptions.Value.ExposeExceptionDetail ?? false;

    public async ValueTask<bool> TryHandleAsync(
        HttpContext context,
        Exception exception,
        CancellationToken ct)
    {
        // 017-A FR-A8: DomainException carries a deliberate, client-safe status/code — surface it
        // instead of converting it to a 500. Endpoints that catch it locally are unaffected.
        if (exception is DomainException domainEx)
        {
            // The message is user-facing copy and can name an invited email address (030
            // INVITATION_PENDING, ALREADY_MEMBER), so only the code and status are logged (FR-040).
            logger.LogWarning("Domain error {Code} ({StatusCode})", domainEx.Code, domainEx.StatusCode);

            context.Response.StatusCode = domainEx.StatusCode;
            context.Response.ContentType = "application/json";
            // Refusals are user-specific; the exception middleware clears headers set earlier.
            context.Response.Headers.CacheControl = "no-store";
            await context.Response.WriteAsJsonAsync(domainEx.ToBody(), ct);
            return true;
        }

        // The trace ID when tracing is on (matches the request log and the exported span), else the
        // per-request identifier. Logged with the exception so it is the key into server-side detail.
        var correlationId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
        logger.LogError(exception, "Unhandled exception {CorrelationId}: {Message}", correlationId, exception.Message);

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "An unexpected error occurred.",
            Detail = _exposeDetail ? exception.ToString() : null
        };

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";

        await context.Response.WriteAsJsonAsync(
            new { code = "INTERNAL_ERROR", message = problem.Title, correlationId, detail = problem.Detail },
            ct);

        return true;
    }
}
