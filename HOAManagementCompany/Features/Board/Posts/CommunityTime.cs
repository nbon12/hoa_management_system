using System.Globalization;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Board.Architectural;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Posts;

/// <summary>
/// Converts between moments and what a clock in the community shows (040 FR-008). People type and read
/// community time, and browsers only ever send and receive it as text, so the server alone applies the zone's rules.
/// </summary>
public sealed class CommunityTime(string zoneId)
{
    private const string Format = "yyyy-MM-ddTHH:mm";
    private static readonly string[] Accepted = [Format, "yyyy-MM-ddTHH:mm:ss"];
    private readonly TimeZoneInfo _zone = ArcQueries.ResolveTimeZone(zoneId);

    public string ZoneId { get; } = zoneId;

    public static async Task<CommunityTime> ForAsync(ApplicationDbContext db, Guid communityId, CancellationToken ct) =>
        new(await db.CommunityArcSettings.Where(s => s.CommunityId == communityId).Select(s => s.TimeZoneId).FirstOrDefaultAsync(ct)
            ?? CommunityArcSettings.DefaultTimeZoneId);

    /// <summary>The moment, in UTC, or null when the text isn't a time or names one that a clock change skips.</summary>
    public DateTimeOffset? Parse(string? text) =>
        DateTime.TryParseExact(text, Accepted, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) && !_zone.IsInvalidTime(local)
            ? new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, _zone), TimeSpan.Zero)
            : null;

    /// <summary>The community's day at a moment.</summary>
    public DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, _zone).DateTime);

    public string? ToText(DateTimeOffset? at) =>
        at is { } moment ? TimeZoneInfo.ConvertTime(moment, _zone).ToString(Format, CultureInfo.InvariantCulture) : null;

    /// <summary>
    /// The moment the community's day that contains <paramref name="at"/> began, or the day <paramref name="days"/>
    /// later. Days are counted on the calendar, because the ones on which clocks change aren't 24 hours long.
    /// </summary>
    public DateTimeOffset StartOfDay(DateTimeOffset at, int days = 0)
    {
        var midnight = TimeZoneInfo.ConvertTime(at, _zone).Date.AddDays(days);
        return new DateTimeOffset(midnight, _zone.GetUtcOffset(midnight)).ToUniversalTime();
    }
}
