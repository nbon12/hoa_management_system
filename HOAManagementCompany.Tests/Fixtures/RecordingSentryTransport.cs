using System.Collections.Concurrent;
using System.Text;
using Sentry.Extensibility;
using Sentry.Protocol.Envelopes;

namespace HOAManagementCompany.Tests.Fixtures;

/// <summary>Keeps what the Sentry SDK would send, as text.</summary>
public sealed class RecordingSentryTransport : ITransport
{
    public ConcurrentQueue<string> Envelopes { get; } = new();

    public async Task SendEnvelopeAsync(Envelope envelope, CancellationToken cancellationToken = default)
    {
        using var stream = new MemoryStream();
        await envelope.SerializeAsync(stream, null, cancellationToken);
        Envelopes.Enqueue(Encoding.UTF8.GetString(stream.ToArray()));
    }
}
