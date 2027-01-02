namespace HOAManagementCompany.Infrastructure.Payments.Alerts;

/// <summary>Marks an email that its recipient can turn off (043): a type from <c>NotificationCatalogue</c>, and its place.</summary>
public sealed record OptionalEmail(string Type, Guid PlaceId);

/// <summary>
/// A rendered alert ready to deliver. <see cref="Target"/> is the only PII permitted to leave the
/// process (the phone/email the owner opted in with); <see cref="Body"/> is masked and PII-free
/// (FR-016, FR-018). <see cref="Subject"/> is email-only.
/// </summary>
public sealed record AlertMessage(string Target, string? Subject, string Body)
{
    /// <summary>Set when it can be turned off. The outbox then asks again before it sends it.</summary>
    public OptionalEmail? Optional { get; init; }

    /// <summary>Where a mail app's own "Unsubscribe" button posts to (RFC 8058). Set when it is sent. Not stored.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? UnsubscribeUrl { get; init; }

    /// <summary>
    /// One call makes one attempt, so that <see cref="AlertSendResult.NotAccepted"/> covers everything the provider was sent
    /// and the outbox can safely try again later (040 SC-004). Otherwise the provider's SDK retries by itself. Not stored.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool SingleAttempt { get; init; }
}

/// <summary>Outcome of a single delivery attempt. A rejection is terminal — never retried (FR-019).</summary>
public sealed record AlertSendResult(
    bool Success, string? ProviderMessageId = null, string? Error = null, bool RecipientOptedOut = false,
    bool NotAccepted = false)
{
    public static AlertSendResult Ok(string? providerMessageId = null) => new(true, providerMessageId);
    public static AlertSendResult Fail(string error) => new(false, null, error);

    /// <summary>The provider was unreachable, overloaded or out of quota, and certainly didn't take the message, so sending it later is safe.</summary>
    public static AlertSendResult Unavailable(string error) => new(false, null, error, NotAccepted: true);

    /// <summary>The recipient told the carrier or provider to stop, so the channel must be turned off (FR-031).</summary>
    public static AlertSendResult OptedOut(string error) => new(false, null, error, RecipientOptedOut: true);
}

/// <summary>
/// A delivery channel for failure alerts (SMS / email). Implementations are thin network adapters;
/// the channel-selection and outbox logic lives in <c>AlertService</c>/<c>OutboxDispatcher</c>.
/// </summary>
public interface IAlertProvider
{
    /// <summary><c>sms</c> or <c>email</c> — matches the channel half of <c>OutboxMessage.Kind</c>.</summary>
    string Channel { get; }

    /// <summary>True only when credentials are present; an unconfigured provider never sends.</summary>
    bool IsConfigured { get; }

    Task<AlertSendResult> SendAsync(AlertMessage message, CancellationToken ct = default);
}
