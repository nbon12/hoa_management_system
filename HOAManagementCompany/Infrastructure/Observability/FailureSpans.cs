using System.Diagnostics;

namespace HOAManagementCompany.Infrastructure.Observability;

/// <summary>
/// Marks the current trace as errored when a payment or an alert fails (006 FR-026). Such a request still
/// answers 200, so nothing else would show it. Takes codes only, never a message: those can name a person.
/// </summary>
public static class FailureSpans
{
    /// <param name="outcome">What happened, such as <c>failed</c> or <c>returned</c>.</param>
    /// <param name="code">The processor's reason code, if it gave one.</param>
    public static void PaymentFailed(string outcome, string? code) => Mark($"payment {outcome}", code);

    public static void AlertFailed(string channel) => Mark("alert not sent", channel);

    private static void Mark(string what, string? code) =>
        Activity.Current?.SetStatus(ActivityStatusCode.Error, string.IsNullOrEmpty(code) ? what : $"{what}: {code}");
}
