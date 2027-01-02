using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Notifications;

/// <summary>
/// Who wants an email that can be turned off (043 FR-004, FR-006, FR-007). A sender asks when it queues the email and
/// marks it with <see cref="AlertMessage.Optional"/>; the outbox asks again when it sends it.
/// </summary>
public sealed class NotificationPreferences(ApplicationDbContext db)
{
    /// <summary>It works on a query, so that counting and sending always agree. Not for payment alerts.</summary>
    public IQueryable<ApplicationUser> WhoWant(IQueryable<ApplicationUser> people, string type, Guid placeId)
    {
        var startsOn = NotificationCatalogue.Find(type)!.StartsOn;
        return people.Where(u => db.NotificationChoices.Where(c => c.UserId == u.Id && c.Type == type && c.PlaceId == placeId)
            .Select(c => (bool?)c.On).FirstOrDefault() ?? startsOn);
    }

    public Task<bool> WantsAsync(string userId, string type, Guid placeId, CancellationToken ct) =>
        WhoWant(db.Users.Where(u => u.Id == userId), type, placeId).AnyAsync(ct);

    /// <summary>Whether the recipient of a queued email still wants it.</summary>
    public Task<bool> StillWantedAsync(OutboxMessage message, OptionalEmail optional, CancellationToken ct) =>
        optional.Type == NotificationCatalogue.PaymentFailed
            ? db.Owners.AnyAsync(o => o.PropertyId == optional.PlaceId && o.AlertEmailOptIn, ct)
            : WantsAsync(message.RecipientUserId!, optional.Type, optional.PlaceId, ct);
}
