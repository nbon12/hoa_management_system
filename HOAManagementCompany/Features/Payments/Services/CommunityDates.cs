using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Board.Architectural;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Payments.Services;

/// <summary>
/// The calendar date at a home's community. Statements, receipts and alerts all use it, so an evening
/// payment isn't dated tomorrow on one of them because it is already tomorrow in UTC.
/// </summary>
public static class CommunityDates
{
    public static async Task<DateOnly> CommunityDateAsync(
        this ApplicationDbContext db, Guid propertyId, DateTimeOffset when, CancellationToken ct = default)
    {
        var zone = await db.Properties.Where(p => p.Id == propertyId)
            .SelectMany(p => db.CommunityArcSettings.Where(s => s.CommunityId == p.CommunityId))
            .Select(s => s.TimeZoneId).FirstOrDefaultAsync(ct);
        return ArcQueries.ResolveTimeZone(zone ?? CommunityArcSettings.DefaultTimeZoneId).DateAt(when);
    }

    public static async Task<TimeZoneInfo> CommunityZoneAsync(this ApplicationDbContext db, Guid communityId, CancellationToken ct) =>
        ArcQueries.ResolveTimeZone(await db.CommunityArcSettings.Where(s => s.CommunityId == communityId).Select(s => s.TimeZoneId).FirstOrDefaultAsync(ct)
            ?? CommunityArcSettings.DefaultTimeZoneId);

    /// <summary>The calendar date in this zone at that moment.</summary>
    public static DateOnly DateAt(this TimeZoneInfo zone, DateTimeOffset when) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(when, zone).DateTime);

    public static DateOnly? DateAt(this TimeZoneInfo zone, DateTimeOffset? when) => when is { } moment ? zone.DateAt(moment) : null;
}
