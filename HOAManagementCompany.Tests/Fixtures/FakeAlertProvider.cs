using HOAManagementCompany.Infrastructure.Payments.Alerts;

namespace HOAManagementCompany.Tests.Fixtures;

/// <summary>
/// In-memory <see cref="IAlertProvider"/> for tests — records every accepted message and can be
/// forced to reject (to prove a rejection is terminal and never retried) or to report itself
/// unconfigured. No network calls.
/// </summary>
public sealed class FakeAlertProvider(string channel) : IAlertProvider
{
    public string Channel { get; } = channel;
    public bool IsConfigured { get; set; } = true;
    public bool RejectSends { get; set; }
    /// <summary>Takes nothing, as SES does during an outage or past its quota.</summary>
    public bool Unavailable { get; set; }
    /// <summary>Refuses sends the way Twilio does once the recipient has replied STOP.</summary>
    public bool RecipientOptedOut { get; set; }
    /// <summary>How long a send takes, to hold two dispatchers in it at once.</summary>
    public TimeSpan SendDelay { get; set; }
    /// <summary>Sends begun, finished or not.</summary>
    public int Started { get; private set; }
    public List<AlertMessage> Sent { get; } = [];

    public async Task<AlertSendResult> SendAsync(AlertMessage message, CancellationToken ct = default)
    {
        if (RejectSends) return AlertSendResult.Fail("forced rejection");
        if (Unavailable) return AlertSendResult.Unavailable("forced outage");
        Started++;
        if (RecipientOptedOut) return AlertSendResult.OptedOut("recipient replied STOP");
        if (SendDelay > TimeSpan.Zero) await Task.Delay(SendDelay, ct);
        lock (Sent) Sent.Add(message);
        return AlertSendResult.Ok($"fake_{Sent.Count}");
    }
}
