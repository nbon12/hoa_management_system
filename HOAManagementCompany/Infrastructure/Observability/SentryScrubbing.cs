namespace HOAManagementCompany.Infrastructure.Observability;

/// <summary>What the Sentry SDK copies from a request and must not leave the process (005 FR-009).</summary>
public static class SentryScrubbing
{
    // A list of what stays. The SDK leaves out only Cookie and Authorization, but requests also carry the edge
    // secret (014 FR-002a), the scheduler's secret and Stripe's signature.
    private static readonly string[] KeptHeaders = ["User-Agent", "Accept", "Content-Type", "Content-Length"];

    public static void Clean(SentryRequest request)
    {
        // A query can hold an email address or a token.
        request.QueryString = null;
        if (request.Url is { } url) request.Url = url.Split('?', '#')[0];

        foreach (var name in request.Headers.Keys.Where(k => !KeptHeaders.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList())
            request.Headers.Remove(name);
    }
}
