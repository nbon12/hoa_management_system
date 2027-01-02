using System.Diagnostics;

namespace HOAManagementCompany.Infrastructure.Observability;

/// <summary>
/// Marks the current trace as errored when a payment or an alert fails (006 FR-026). Such a request still
/// answers 200, so nothing else would show it. Takes codes only, never a message: those can name a person.
/// </summary>
public static class FailureSpans
{
    private const string Payment = "payment ";

    /// <param name="outcome">What happened, such as <c>failed</c> or <c>returned</c>.</param>
    /// <param name="code">The processor's reason code, if it gave one.</param>
    public static void PaymentFailed(string outcome, string? code) => Mark(Payment + outcome, code);

    public static void AlertFailed(string channel) => Mark("alert not sent", channel);

    /// <summary>
    /// One request can hold several failures, so each is an event on its span. A span has one status: the
    /// first failure's, except that a failed payment goes before the alert that couldn't be sent.
    /// </summary>
    private static void Mark(string what, string? code)
    {
        if (Activity.Current is not { } span) return;
        var failure = string.IsNullOrEmpty(code) ? what : $"{what}: {code}";
        span.AddEvent(new ActivityEvent(failure));
        var paymentShown = span.StatusDescription?.StartsWith(Payment, StringComparison.Ordinal) == true;
        if (span.Status != ActivityStatusCode.Error || (!paymentShown && what.StartsWith(Payment, StringComparison.Ordinal)))
            span.SetStatus(ActivityStatusCode.Error, failure);
    }
}
