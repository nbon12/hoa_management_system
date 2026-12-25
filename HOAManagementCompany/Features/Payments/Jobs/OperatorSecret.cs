using System.Security.Cryptography;
using System.Text;

namespace HOAManagementCompany.Features.Payments.Jobs;

/// <summary>
/// The operator shared-secret gate for privileged, non-resident payments operations — the
/// reconcile job and the settlement review queue (018 research D-B6). Constant-time compare of the
/// <c>X-Scheduler-Secret</c> header with <c>Jobs:SchedulerSharedSecret</c>; an unset secret denies.
/// </summary>
public static class OperatorSecret
{
    public const string HeaderName = "X-Scheduler-Secret";

    public static bool IsValid(HttpContext ctx, string? expected)
    {
        var provided = ctx.Request.Headers[HeaderName].FirstOrDefault();
        return !string.IsNullOrEmpty(expected) && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(provided ?? string.Empty));
    }
}
