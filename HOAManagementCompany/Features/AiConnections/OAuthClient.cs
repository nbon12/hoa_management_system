using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Features.Auth;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;

namespace HOAManagementCompany.Features.AiConnections;

// <!-- REPOWISE:START domain=ai-connections -->
// Who is asking for access (034 FR-004…FR-006). A client_id is either the HTTPS URL of a Client ID
// Metadata Document, which is fetched here, or a dynamic registration: the registered name and return
// addresses, signed, so nothing is stored for clients that never connect. Neither proves who the client
// is. The consent page therefore shows the return address's host, which is what actually decides
// who receives the access.
// <!-- REPOWISE:END -->

/// <param name="MetadataHost">The host of the metadata document, or null for a dynamically registered client.</param>
public sealed record OAuthClient(string ClientId, string Name, IReadOnlyList<string> RedirectUris, string? MetadataHost);

public sealed class OAuthClients(
    IHttpClientFactory http, IMemoryCache cache, IConfiguration config, ILogger<OAuthClients> logger)
{
    public const string HttpClientName = "oauth-client-metadata";
    public const int MaxRedirectUris = 10;
    private const int MaxRedirectUriLength = 500;
    private const int MaxNameLength = 80;
    private const int MaxDocumentBytes = 64 * 1024;
    private const string RegisteredPrefix = "nekohoa.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Registration(string N, IReadOnlyList<string> R);

    /// <summary>The client, or null when the id is unknown, unreachable or malformed.</summary>
    public async Task<OAuthClient?> FindAsync(string? clientId, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(clientId) || clientId.Length > 8000)
            return null;
        if (clientId.StartsWith(RegisteredPrefix, StringComparison.Ordinal))
            return ReadRegistration(clientId);
        if (!IsMetadataUrl(clientId, out var url))
            return null;
        if (cache.TryGetValue(CacheKey(clientId), out OAuthClient? known))
            return known;

        var client = await FetchAsync(clientId, url, ct);
        if (client is not null)
            cache.Set(CacheKey(clientId), client, TimeSpan.FromMinutes(15));
        return client;
    }

    /// <summary>Registers a client by signing its name and return addresses into its id (RFC 7591).</summary>
    public OAuthClient? Register(string? name, IReadOnlyList<string>? redirectUris)
    {
        if (redirectUris is null || redirectUris.Count is 0 or > MaxRedirectUris || !redirectUris.All(IsAllowedRedirect))
            return null;
        var registration = new Registration(CleanName(name) ?? "AI app", redirectUris);
        var payload = WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(registration, Json));
        var id = $"{RegisteredPrefix}{payload}.{Sign(payload)}";
        return new OAuthClient(id, registration.N, registration.R, null);
    }

    /// <summary>Exact match, except that a loopback address may use any port (RFC 8252 §7.3).</summary>
    public static bool RedirectMatches(OAuthClient client, string? redirectUri)
    {
        if (!IsAllowedRedirect(redirectUri))
            return false;
        if (client.RedirectUris.Contains(redirectUri!, StringComparer.Ordinal))
            return true;
        var asked = new Uri(redirectUri!);
        return IsLoopback(asked) && client.RedirectUris.Any(r =>
            Uri.TryCreate(r, UriKind.Absolute, out var known) && IsLoopback(known)
            && known.Scheme == asked.Scheme && known.Host == asked.Host && known.PathAndQuery == asked.PathAndQuery);
    }

    /// <summary>HTTPS anywhere, or plain HTTP to this computer. Never a fragment or embedded credentials.</summary>
    public static bool IsAllowedRedirect(string? value) =>
        value is { Length: > 0 and <= MaxRedirectUriLength }
        && TryReadUrl(value, out var uri)
        && uri.Fragment.Length == 0 && !value.Contains('#') && uri.UserInfo.Length == 0
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && IsLoopback(uri)));

    /// <summary>
    /// False also for an address whose host has no valid domain name. TryCreate accepts some of those, and
    /// IdnHost, which everything here reads, then throws.
    /// </summary>
    private static bool TryReadUrl(string value, out Uri url)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out url!))
            return false;
        try
        {
            _ = url.IdnHost;
            return true;
        }
        catch (UriFormatException)
        {
            return false;
        }
    }

    public static bool IsLoopback(Uri uri) => uri.IdnHost is "localhost" or "127.0.0.1" or "::1" or "[::1]";

    private static bool IsMetadataUrl(string clientId, out Uri url) =>
        TryReadUrl(clientId, out url)
        && url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.AbsolutePath.Length > 1
        && url.UserInfo.Length == 0 && !clientId.Contains('#') && clientId.Length <= 1000;

    private OAuthClient? ReadRegistration(string clientId)
    {
        var parts = clientId[RegisteredPrefix.Length..].Split('.');
        if (parts.Length != 2 || !AuthCrypto.HashesEqual(Sign(parts[0]), parts[1]))
            return null;
        var registration = JsonSerializer.Deserialize<Registration>(WebEncoders.Base64UrlDecode(parts[0]), Json)!;
        return new OAuthClient(clientId, registration.N, registration.R, null);
    }

    private string Sign(string payload) =>
        WebEncoders.Base64UrlEncode(HMACSHA256.HashData(AiTokenKeys.Derive(config, "client-registration"), Encoding.ASCII.GetBytes(payload)));

    private async Task<OAuthClient?> FetchAsync(string clientId, Uri url, CancellationToken ct)
    {
        try
        {
            using var client = http.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await client.SendAsync(request, ct);
            if (response.StatusCode != HttpStatusCode.OK)
                return Refused(url, $"status {(int)response.StatusCode}");

            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "client_id") != clientId)
                return Refused(url, "a different client_id");
            var redirects = root.TryGetProperty("redirect_uris", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()!).Where(IsAllowedRedirect).ToList()
                : [];
            if (redirects.Count == 0 || CleanName(Text(root, "client_name")) is not { } name)
                return Refused(url, "a missing name or return address");
            return new OAuthClient(clientId, name, redirects, url.IdnHost);
        }
        // GetString throws InvalidOperationException for half a surrogate pair.
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or InvalidOperationException
                                   || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return Refused(url, ex.GetType().Name);
        }
    }

    private OAuthClient? Refused(Uri url, string reason)
    {
        logger.LogInformation("AiConnection: client metadata at {Host} was refused: {Reason}", url.IdnHost, reason);
        return null;
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>A name is shown on the consent page, so control and direction-changing characters are dropped.</summary>
    private static string? CleanName(string? name)
    {
        var clean = new string((name ?? string.Empty).Where(c => !char.IsControl(c)
            && char.GetUnicodeCategory(c) is not (System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.Surrogate)).ToArray()).Trim();
        return clean.Length == 0 ? null : clean[..Math.Min(clean.Length, MaxNameLength)];
    }

    private static string CacheKey(string clientId) => $"oauth-client:{clientId}";

    /// <summary>
    /// The handler that fetches metadata documents. The address is chosen by a stranger, so it connects
    /// only to public addresses (checked after DNS, on the address actually dialled) and follows no redirects.
    /// </summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(4),
        ConnectCallback = async (context, ct) =>
        {
            var addresses = (await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct)).Where(IsPublic).ToList();
            return addresses.Count == 0
                ? throw new HttpRequestException("The host has no public address.")
                : await DialAsync(addresses, context.DnsEndPoint.Port, ct);
        },
    };

    /// <summary>Connects to the first address that answers. A dead one gets a second, so the next still has time.</summary>
    public static async Task<Stream> DialAsync(IReadOnlyList<IPAddress> addresses, int port, CancellationToken ct)
    {
        for (var i = 0; ; i++)
        {
            var socket = new Socket(addresses[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var isLast = i == addresses.Count - 1;
            if (!isLast)
                patience.CancelAfter(TimeSpan.FromSeconds(1));
            try
            {
                await socket.ConnectAsync(new IPEndPoint(addresses[i], port), patience.Token);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex)
            {
                socket.Dispose();
                if (isLast || ct.IsCancellationRequested || ex is not (SocketException or OperationCanceledException))
                    throw;
            }
        }
    }

    public static void ConfigureHttpClient(HttpClient client)
    {
        client.Timeout = TimeSpan.FromSeconds(5);
        client.MaxResponseContentBufferSize = MaxDocumentBytes;
    }

    /// <summary>False for loopback, private, link-local (cloud metadata), shared, multicast and reserved addresses.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            // Only global unicast (2000::/3), without the ranges that can wrap an IPv4 address or are documentation.
            return (b[0] & 0xE0) == 0x20
                   && !(b[0] == 0x20 && b[1] == 0x02)
                   && !(b[0] == 0x20 && b[1] == 0x01 && b[2] < 0x02)
                   && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8);
        return !(b[0] is 0 or 10 or 127 or >= 224
                 || (b[0] == 100 && b[1] is >= 64 and < 128)
                 || (b[0] == 169 && b[1] == 254)
                 || (b[0] == 172 && b[1] is >= 16 and < 32)
                 || (b[0] == 192 && b[1] == 168)
                 || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2)
                 || (b[0] == 198 && b[1] is 18 or 19)
                 || (b[0] == 198 && b[1] == 51 && b[2] == 100)
                 || (b[0] == 203 && b[1] == 0 && b[2] == 113));
    }
}

/// <summary>Separate keys for each use, derived from the signing secret, so no token can stand in for another.</summary>
public static class AiTokenKeys
{
    public static byte[] Derive(IConfiguration config, string purpose) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256,
            Encoding.UTF8.GetBytes(config["Jwt:Secret"] ?? throw new InvalidOperationException("Jwt:Secret is required.")),
            32, info: Encoding.ASCII.GetBytes($"nekohoa ai-connections {purpose}"));
}
