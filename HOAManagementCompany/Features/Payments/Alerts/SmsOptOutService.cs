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

    /// <summary>
    /// Opts the phone's owners out. One statement, and nothing tracked, so each owner's switch and consent
    /// row always change together, also when the caller's transaction is retried. Joins that transaction if
    /// there is one. Returns how many owners were opted in.
    /// </summary>
    public Task<int> OptOutAsync(string phone, string evidence, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH opted_out AS (
                UPDATE "Owners" SET "AlertSmsOptIn" = FALSE, "UpdatedAt" = {now}
                WHERE "AlertPhone" = {phone} AND "AlertSmsOptIn"
                RETURNING "Id")
            INSERT INTO "AlertConsents" ("Id", "OwnerId", "Channel", "Action", "ConsentText", "OccurredAt")
            SELECT gen_random_uuid(), "Id", 'sms', 'opt_out', {evidence}, {now} FROM opted_out
            """, ct);
    }
}
