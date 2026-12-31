using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Payments.Alerts;

/// <summary>
/// Turns SMS alerts off for a phone whose owner replied STOP, and records the opt-out as TCPA proof
/// (FR-031). One phone can belong to the owners of several homes; all of them are opted out.
/// </summary>
public sealed class SmsOptOutService(ApplicationDbContext db)
{
    // Twilio's own list: https://help.twilio.com/articles/223134027
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
        { "STOP", "STOPALL", "UNSUBSCRIBE", "CANCEL", "END", "QUIT", "REVOKE", "OPTOUT" };

    /// <summary>Like the carriers, matches the whole message only: "don't stop" is not an opt-out.</summary>
    public static bool IsStop(string? body) => StopWords.Contains((body ?? string.Empty).Trim().TrimEnd('.', '!'));

    /// <summary>Opts the phone's owners out. Tracked, not saved. Returns how many were opted in.</summary>
    public async Task<int> OptOutAsync(string phone, string evidence, CancellationToken ct = default)
    {
        var owners = await db.Owners.Where(o => o.AlertPhone == phone && o.AlertSmsOptIn).ToListAsync(ct);
        foreach (var owner in owners)
        {
            owner.AlertSmsOptIn = false;
            owner.UpdatedAt = DateTimeOffset.UtcNow;
            db.AlertConsents.Add(new AlertConsent
            {
                OwnerId = owner.Id, Channel = "sms", Action = "opt_out", ConsentText = evidence,
            });
        }
        return owners.Count;
    }
}
