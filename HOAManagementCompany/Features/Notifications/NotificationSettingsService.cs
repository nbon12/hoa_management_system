using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Notifications;

public sealed record NotificationItemDto(string Type, Guid PlaceId, string Label, string Description, bool On);

/// <summary>The payment alerts of one home. Everyone who lives there shares them.</summary>
public sealed record HomeAlertsDto(Guid HomeId, string Address, string OwnerEmail, bool EmailOn, bool TextOn, string? Phone);

public sealed record NotificationGroupDto(
    string Audience, Guid PlaceId, string Place, IReadOnlyList<NotificationItemDto> Items, IReadOnlyList<HomeAlertsDto> Homes);

public sealed record AlwaysOnDto(string Label, string Reason);

public sealed record NotificationSettingsDto(string Email, IReadOnlyList<NotificationGroupDto> Groups, IReadOnlyList<AlwaysOnDto> AlwaysOn);

public sealed record NotificationChoiceDto(string Type, Guid PlaceId, bool On);

/// <summary>043: what one person can turn on and off, which follows from the homes and roles they have now.</summary>
public sealed class NotificationSettingsService(
    ApplicationDbContext db, PaymentAlertSettings paymentAlerts, TimeProvider clock, ILogger<NotificationSettingsService> logger)
{
    public async Task<NotificationSettingsDto> GetAsync(string userId, CancellationToken ct)
    {
        var email = await db.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleAsync(ct) ?? string.Empty;
        var choices = await db.NotificationChoices.AsNoTracking().Where(c => c.UserId == userId)
            .ToDictionaryAsync(c => (c.Type, c.PlaceId), c => c.On, ct);
        var groups = new List<NotificationGroupDto>();

        var homes = await db.UserProperties.Where(up => up.UserId == userId && up.Property.Community.Status == CommunityStatus.Active)
            .OrderBy(up => up.Property.Address)
            .Select(up => new
            {
                up.PropertyId, up.Property.Address, up.Property.CommunityId, Retired = up.Property.Status == PropertyStatuses.Retired,
                Community = up.Property.Community.CommunityName == "" ? up.Property.Community.LegalName : up.Property.Community.CommunityName,
                up.Property.Owner,
            }).AsNoTracking().ToListAsync(ct);
        foreach (var community in homes.GroupBy(h => (h.CommunityId, h.Community)).OrderBy(g => g.Key.Community))
            groups.Add(new NotificationGroupDto("resident", community.Key.CommunityId, community.Key.Community,
                // A retired home gets no news, but it can still owe money.
                community.All(h => h.Retired) ? [] : Items(NotificationAudience.Resident, community.Key.CommunityId),
                community.Where(h => h.Owner is not null).Select(h => new HomeAlertsDto(h.PropertyId, h.Address, h.Owner!.Email,
                    h.Owner.AlertEmailOptIn, h.Owner.AlertSmsOptIn, h.Owner.AlertPhone)).ToList()));

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var roles = await db.CommunityMemberships.Where(m => m.UserId == userId && m.Status == MembershipStatus.Active
                && (m.EndDate == null || m.EndDate >= today) && m.Community.Status != CommunityStatus.Archived)
            .Select(m => new { m.Role, m.CommunityId, Community = m.Community.CommunityName == "" ? m.Community.LegalName : m.Community.CommunityName })
            .Distinct().ToListAsync(ct);
        foreach (var (role, audience) in new[] { (CommunityRole.BoardMember, NotificationAudience.Board), (CommunityRole.CommunityManager, NotificationAudience.Manager) })
            foreach (var r in roles.Where(r => r.Role == role).OrderBy(r => r.Community))
                groups.Add(new NotificationGroupDto(audience.ToString().ToLowerInvariant(), r.CommunityId, r.Community, Items(audience, r.CommunityId), []));

        var companies = await db.CompanyAdministratorGrants.Where(g => g.UserId == userId && g.RevokedAt == null)
            .Select(g => new { g.CompanyId, g.Company.Name }).Distinct().OrderBy(c => c.Name).ToListAsync(ct);
        foreach (var c in companies)
            groups.Add(new NotificationGroupDto("company", c.CompanyId, c.Name, Items(NotificationAudience.Company, c.CompanyId), []));

        var audiences = groups.Select(g => g.Audience).ToHashSet();
        return new NotificationSettingsDto(email, groups, NotificationCatalogue.AlwaysOn
            .Where(a => a.Audience is null || audiences.Contains(a.Audience.Value.ToString().ToLowerInvariant()))
            .Select(a => new AlwaysOnDto(a.Label, a.Reason)).ToList());

        List<NotificationItemDto> Items(NotificationAudience audience, Guid placeId) => NotificationCatalogue.Types
            .Where(t => t.Audience == audience && t.Id != NotificationCatalogue.PaymentFailed)
            .Select(t => new NotificationItemDto(t.Id, placeId, t.Label, t.Description, choices.GetValueOrDefault((t.Id, placeId), t.StartsOn))).ToList();
    }

    /// <summary>Changes one setting that the person has now (FR-008). Anything else is refused.</summary>
    public async Task<NotificationChoiceDto> SetAsync(string userId, string type, Guid placeId, bool on, string? ip, CancellationToken ct)
    {
        if (NotificationCatalogue.Find(type) is null)
            throw NotificationCatalogue.IsAlwaysOn(type)
                ? new DomainException("NOTIFICATION_ALWAYS_ON", "These emails can't be turned off.", StatusCodes.Status409Conflict)
                : new DomainException("NOTIFICATION_UNKNOWN", "There are no emails of this kind.", StatusCodes.Status404NotFound);

        var groups = (await GetAsync(userId, ct)).Groups;
        var before = type == NotificationCatalogue.PaymentFailed
            ? groups.SelectMany(g => g.Homes).FirstOrDefault(h => h.HomeId == placeId)?.EmailOn
            : groups.SelectMany(g => g.Items).FirstOrDefault(i => i.Type == type && i.PlaceId == placeId)?.On;
        if (before is null)
            throw new DomainException("FORBIDDEN", "You don't get these emails.", StatusCodes.Status403Forbidden);

        await StoreAsync(userId, type, placeId, on, ip, ct);
        NotificationLog.Changed(logger, userId, type, placeId, before.Value, on, clock.GetUtcNow());
        return new NotificationChoiceDto(type, placeId, on);
    }

    private async Task StoreAsync(string userId, string type, Guid placeId, bool on, string? ip, CancellationToken ct)
    {
        if (type == NotificationCatalogue.PaymentFailed)
        {
            var owner = await db.Owners.SingleAsync(o => o.PropertyId == placeId, ct);
            await paymentAlerts.UpdateAsync(owner, sms: null, email: on, phone: null, ip, ct);
            return;
        }
        // One statement, so that two tabs at once can't collide: the last one wins.
        var now = clock.GetUtcNow();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "NotificationChoices" ("UserId", "Type", "PlaceId", "On", "UpdatedAt") VALUES ({userId}, {type}, {placeId}, {on}, {now})
            ON CONFLICT ("UserId", "Type", "PlaceId") DO UPDATE SET "On" = EXCLUDED."On", "UpdatedAt" = EXCLUDED."UpdatedAt"
            """, ct);
    }
}

internal static class NotificationLog
{
    /// <summary>FR-009. The account by id only, never an address.</summary>
    public static void Changed(ILogger logger, string actorId, string type, Guid placeId, bool from, bool to, DateTimeOffset at) =>
        logger.LogInformation("NotificationSettingChanged: Actor={ActorId} Type={Type} Place={PlaceId} Old={Old} New={New} At={UtcNow:o}",
            actorId, type, placeId, from, to, at);
}
