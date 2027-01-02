using System.Security.Cryptography;
using System.Text;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Notifications;

/// <summary>What a link in an email turns off, and for whom.</summary>
/// <param name="UserId">Null for payment alerts, which belong to a home and not to an account.</param>
public sealed record UnsubscribeTarget(string? UserId, string Type, Guid PlaceId);

// <!-- REPOWISE:START domain=notifications -->
// The links at the end of every outbox email (043 FR-010 to FR-012), added when it is sent. A link that turns a type
// off is signed and not stored: it holds one recipient, type and place, never expires, and can do nothing else. The key
// is derived from Jwt:Secret, so it works on every instance, and a token can't be passed off as one of these.
// <!-- REPOWISE:END -->
public sealed class NotificationLinks(AppLinks app, IOptions<AiConnectionOptions> api, IConfiguration config)
{
    public const string SettingsPath = "/app/account/notifications";
    public const string OneClickPath = "/api/v1/notifications/unsubscribe/one-click";

    private readonly byte[] _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(config["Jwt:Secret"]!), 32,
        info: "notification-unsubscribe"u8.ToArray());

    public AlertMessage Decorate(OutboxMessage row, AlertMessage message)
    {
        var all = $"Choose which emails you get: {app.Link(SettingsPath)}\n";
        if (message.Optional is not { } optional)
            return message with { Body = $"{message.Body.TrimEnd()}\n\n{all}" };
        var token = Create(new UnsubscribeTarget(optional.Type == NotificationCatalogue.PaymentFailed ? null : row.RecipientUserId, optional.Type, optional.PlaceId));
        // Mail apps only take a secure address (RFC 8058).
        var origin = api.Value.Issuer;
        return message with
        {
            Body = $"{message.Body.TrimEnd()}\n\nTurn off emails like this one: {PageLink(token)}\n{all}",
            UnsubscribeUrl = origin.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? $"{origin}{OneClickPath}?t={token}" : null,
        };
    }

    public string PageLink(string token) => app.Link($"/unsubscribe#t={token}");

    public string Create(UnsubscribeTarget target)
    {
        var payload = Encoding.UTF8.GetBytes($"{target.Type}|{target.PlaceId:N}|{target.UserId}");
        return $"{WebEncoders.Base64UrlEncode(payload)}.{WebEncoders.Base64UrlEncode(HMACSHA256.HashData(_key, payload))}";
    }

    /// <summary>Null when it isn't a link we signed.</summary>
    public UnsubscribeTarget? Read(string token)
    {
        try
        {
            if (token.Split('.') is not [var body, var mac]) return null;
            var payload = WebEncoders.Base64UrlDecode(body);
            if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(_key, payload), WebEncoders.Base64UrlDecode(mac))) return null;
            var parts = Encoding.UTF8.GetString(payload).Split('|', 3);
            return new UnsubscribeTarget(parts[2] == "" ? null : parts[2], parts[0], Guid.ParseExact(parts[1], "N"));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
