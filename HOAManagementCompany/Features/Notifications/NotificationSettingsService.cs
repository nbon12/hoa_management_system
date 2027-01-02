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

/// <summary>What the link in an email is about, in words.</summary>
public sealed record UnsubscribeDto(string Type, string Label, string Place, bool On);

/// <summary>043: what one person can turn on and off, which follows from the homes and roles they have now.</summary>
public sealed class NotificationSettingsService(
    ApplicationDbContext db, PaymentAlertSettings paymentAlerts, NotificationPreferences preferences, NotificationLinks links,
    TimeProvider clock, ILogger<NotificationSettingsService> logger)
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

    /// <summary>Names what a link turns off, and changes nothing (FR-011).</summary>
    public async Task<UnsubscribeDto> CheckLinkAsync(string token, CancellationToken ct) => (await ReadLinkAsync(token, ct)).Words;

    /// <summary>Turns off what the link names. The signature is the permission: whoever has the email may.</summary>
    public async Task<UnsubscribeDto> TurnOffAsync(string token, string? ip, CancellationToken ct)
    {
        var (target, words) = await ReadLinkAsync(token, ct);
        if (words.On)
        {
            await StoreAsync(target.Recipient, target.Type, target.PlaceId, on: false, ip, ct);
            NotificationLog.Changed(logger, target.Type == NotificationCatalogue.PaymentFailed ? "link" : target.Recipient, target.Type, target.PlaceId, true, false, clock.GetUtcNow());
        }
        return words with { On = false };
    }

    private async Task<(UnsubscribeTarget Target, UnsubscribeDto Words)> ReadLinkAsync(string token, CancellationToken ct)
    {
        if (links.Read(token) is { } target && NotificationCatalogue.Find(target.Type) is { } type)
        {
            if (type.Id == NotificationCatalogue.PaymentFailed)
            {
                var owner = await db.Owners.Where(o => o.PropertyId == target.PlaceId)
                    .Select(o => new { o.Email, o.Property.Address, o.AlertEmailOptIn }).FirstOrDefaultAsync(ct);
                if (owner is not null && UnsubscribeTarget.OwnerOf(owner.Email) == target.Recipient)
                    return (target, new UnsubscribeDto(type.Id, type.Label, owner.Address, owner.AlertEmailOptIn));
            }
            else
            {
                var place = type.Audience == NotificationAudience.Company
                    ? await db.ManagementCompanies.Where(c => c.Id == target.PlaceId).Select(c => c.Name).FirstOrDefaultAsync(ct)
                    : await db.Communities.Where(c => c.Id == target.PlaceId).Select(c => c.CommunityName == "" ? c.LegalName : c.CommunityName).FirstOrDefaultAsync(ct);
                if (place is not null && await db.Users.AnyAsync(u => u.Id == target.Recipient, ct))
                    return (target, new UnsubscribeDto(type.Id, type.Label, place, await preferences.WantsAsync(target.Recipient, type.Id, target.PlaceId, ct)));
            }
        }
        throw new DomainException("UNSUBSCRIBE_LINK_INVALID", "This link doesn't work.", StatusCodes.Status404NotFound);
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
