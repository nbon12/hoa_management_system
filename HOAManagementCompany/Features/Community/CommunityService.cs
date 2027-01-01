using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Board.Posts;
using HOAManagementCompany.Features.Common;
using HOAManagementCompany.Features.Community.Models;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Community;

// <!-- REPOWISE:START domain=community -->
// Announcements, polls, events, documents (R2/MinIO), violations; CommunityId tenancy.
// <!-- REPOWISE:END -->

public class CommunityService(ApplicationDbContext db, IDocumentStorage storage, TimeProvider clock)
{
    public async Task<AnnouncementListResponse> GetAnnouncementsAsync(Guid communityId, AnnouncementListRequest req, CancellationToken ct = default)
    {
        var query = db.Announcements.VisibleToResidents(clock.GetUtcNow()).Where(a => a.CommunityId == communityId);

        if (!string.IsNullOrWhiteSpace(req.Category) && Enum.TryParse<AnnouncementCategory>(req.Category, true, out var cat))
            query = query.Where(a => a.Category == cat);

        if (req.Pinned.HasValue)
            query = query.Where(a => a.Pinned == req.Pinned.Value);

        var zoneId = (await CommunityTime.ForAsync(db, communityId, ct)).ZoneId;
        var window = PageWindow.Resolve(req.Limit, req.Offset, req.Page, req.PageSize);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.Pinned)
            .ThenByDescending(a => a.PublishedAt)
            .ThenBy(a => a.Id) // unique tie-breaker: stable windows under limit/offset
            .Skip(window.Offset)
            .Take(window.Limit)
            .Select(a => new AnnouncementDto(a.Id, a.Title, a.Body, a.Category.ToString(), a.PublishedAt!.Value, a.Pinned, a.LikeCount, a.CommentCount, a.AuthorName, a.AuthorRole, a.ImageUrl, zoneId))
            .ToListAsync(ct);

        return new AnnouncementListResponse(items, total, window.Page, window.Limit, window.Limit, window.Offset);
    }

    public async Task<AnnouncementDto> GetAnnouncementAsync(Guid communityId, Guid id, CancellationToken ct = default)
    {
        var a = await db.Announcements.VisibleToResidents(clock.GetUtcNow()).FirstOrDefaultAsync(a => a.CommunityId == communityId && a.Id == id, ct)
            ?? throw new DomainException("NOT_FOUND", "Announcement not found.", 404);
        var zoneId = (await CommunityTime.ForAsync(db, communityId, ct)).ZoneId;
        return new AnnouncementDto(a.Id, a.Title, a.Body, a.Category.ToString(), a.PublishedAt!.Value, a.Pinned, a.LikeCount, a.CommentCount, a.AuthorName, a.AuthorRole, a.ImageUrl, zoneId);
    }

    public async Task<ViolationListResponse> GetViolationsAsync(Guid communityId, Guid propertyId, ViolationListRequest req, CancellationToken ct = default)
    {
        var today = (await CommunityTime.ForAsync(db, communityId, ct)).Day(clock.GetUtcNow());
        var query = db.Violations.Where(v => v.PropertyId == propertyId);
        var open = await query.CountAsync(v => v.Status == ViolationStatus.Open, ct);
        var closed = await query.CountAsync(v => v.Status == ViolationStatus.Closed, ct);

        if (!string.IsNullOrWhiteSpace(req.Status) && Enum.TryParse<ViolationStatus>(req.Status, true, out var status))
            query = query.Where(v => v.Status == status);

        if (!string.IsNullOrWhiteSpace(req.Category) && Enum.TryParse<ViolationCategory>(req.Category, true, out var cat))
            query = query.Where(v => v.Category == cat);

        var window = PageWindow.Resolve(req.Limit, req.Offset, req.Page, req.PageSize);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderBy(v => v.Status == ViolationStatus.Closed)
            .ThenByDescending(v => v.IssuedDate)
            .ThenBy(v => v.Id)
            .Skip(window.Offset)
            .Take(window.Limit)
            .Select(v => new ViolationDto(v.Id, v.Title, v.Description, v.Category.ToString(), v.Status.ToString(), v.IssuedDate, v.ResolvedDate, v.DueDate, v.FineAmount, v.ImageUrl,
                v.RuleCited, v.Status == ViolationStatus.Open && v.DueDate < today))
            .ToListAsync(ct);

        return new ViolationListResponse(items, total, window.Page, window.Limit, window.Limit, window.Offset, open, closed);
    }

    public async Task<EventListResponse> GetEventsAsync(Guid communityId, string userId, EventListRequest req, CancellationToken ct = default)
    {
        var query = db.CalendarEvents.VisibleToResidents(clock.GetUtcNow()).Where(e => e.CommunityId == communityId);
        var zoneId = (await CommunityTime.ForAsync(db, communityId, ct)).ZoneId;

        if (!string.IsNullOrWhiteSpace(req.StartDate) && DateTimeOffset.TryParse(req.StartDate, out var start))
            query = query.Where(e => e.EventDate >= start);

        if (!string.IsNullOrWhiteSpace(req.EndDate) && DateTimeOffset.TryParse(req.EndDate, out var end))
            query = query.Where(e => e.EventDate <= end);

        // 003 FR-034: `category` is repeatable (?category=Board&category=Social returns the union).
        var categories = (req.Category ?? [])
            .Select(c => Enum.TryParse<EventCategory>(c, true, out var v) ? v : (EventCategory?)null)
            .Where(v => v.HasValue)
            .Select(v => v!.Value)
            .ToList();
        if (categories.Count > 0)
            query = query.Where(e => categories.Contains(e.Category));

        var window = PageWindow.Resolve(req.Limit, req.Offset, req.Page, req.PageSize);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderBy(e => e.EventDate)
            .ThenBy(e => e.Id)
            .Skip(window.Offset)
            .Take(window.Limit)
            .Select(e => new EventDto(e.Id, e.Title, e.Description, e.EventDate, e.Location, e.Category.ToString(), e.RsvpEnabled,
                db.Going().Count(r => r.EventId == e.Id), zoneId,
                e.Rsvps.Where(r => r.UserId == userId).Select(r => (bool?)r.Attending).FirstOrDefault()))
            .ToListAsync(ct);

        return new EventListResponse(items, total, window.Page, window.Limit, window.Limit, window.Offset);
    }

    public async Task RsvpEventAsync(Guid communityId, Guid eventId, string userId, bool attending, CancellationToken ct = default)
    {
        var ev = await db.CalendarEvents.VisibleToResidents(clock.GetUtcNow()).FirstOrDefaultAsync(e => e.CommunityId == communityId && e.Id == eventId, ct)
            ?? throw new DomainException("NOT_FOUND", "Event not found.", 404);

        if (!ev.RsvpEnabled || ev.EventDate <= clock.GetUtcNow())
            throw new DomainException("RSVP_CLOSED", "This event doesn't take answers any more.", 409);

        // One statement, so that two answers at once can't add two rows or lose one (040 US4-AS3).
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "EventRsvps" ("Id", "EventId", "UserId", "Attending", "RsvpdAt")
            VALUES ({Guid.NewGuid()}, {eventId}, {userId}, {attending}, {clock.GetUtcNow()})
            ON CONFLICT ("EventId", "UserId") DO UPDATE SET "Attending" = EXCLUDED."Attending", "RsvpdAt" = EXCLUDED."RsvpdAt"
            """, ct);
    }

    public async Task<DocumentListResponse> GetDocumentsAsync(Guid communityId, DocumentListRequest req, CancellationToken ct = default)
    {
        // 033 FR-010: residents only ever see documents opened to owners.
        var query = db.HoaDocuments.Where(d => d.CommunityId == communityId && d.Visibility == DocumentVisibility.Owner);

        if (!string.IsNullOrWhiteSpace(req.Category) && Enum.TryParse<DocumentCategory>(req.Category, true, out var cat))
            query = query.Where(d => d.Category == cat);

        if (!string.IsNullOrWhiteSpace(req.Search))
            query = query.Where(d => d.Name.Contains(req.Search));

        // 003 FR-036: optional pinned filter.
        if (req.Pinned.HasValue)
            query = query.Where(d => d.Pinned == req.Pinned.Value);

        var window = PageWindow.Resolve(req.Limit, req.Offset, req.Page, req.PageSize);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(d => d.Pinned)
            .ThenByDescending(d => d.EffectiveDate)
            .ThenBy(d => d.Id)
            .Skip(window.Offset)
            .Take(window.Limit)
            .Select(d => new DocumentDto(d.Id, d.Name, d.Category.ToString(), d.EffectiveDate, d.FileSizeLabel, d.Pinned))
            .ToListAsync(ct);

        return new DocumentListResponse(items, total, window.Page, window.Limit, window.Limit, window.Offset);
    }

    public async Task<CommunityDirectoryResponse> GetCommunityDirectoryAsync(Guid communityId, Guid currentPropertyId, CancellationToken ct = default)
    {
        var totalHouseholds = await db.Properties.CountAsync(p => p.CommunityId == communityId && p.Status != PropertyStatuses.Retired, ct);

        // Find all properties in the community (excluding the current user's property)
        // and whose owners have at least one field marked as Shared
        var propertiesWithShared = await db.Properties
            .Where(p => p.CommunityId == communityId && p.Id != currentPropertyId && p.Status != PropertyStatuses.Retired)
            .Join(db.Owners, p => p.Id, o => o.PropertyId, (p, o) => new { Property = p, Owner = o })
            .ToListAsync(ct);

        var neighbors = new List<NeighborDto>();

        foreach (var row in propertiesWithShared)
        {
            var sharedFields = await db.DirectoryFields
                .Where(f => f.PropertyId == row.Property.Id && f.Shared)
                .ToListAsync(ct);

            if (sharedFields.Count == 0) continue;

            var sharedKeys = sharedFields.Select(f => f.FieldKey).ToHashSet();

            neighbors.Add(new NeighborDto(
                $"{row.Property.Address}, {row.Property.City}",
                sharedKeys.Contains("name") ? $"{row.Owner.FirstName} {row.Owner.LastName}" : null,
                sharedKeys.Contains("email") ? row.Owner.Email : null,
                sharedKeys.Contains("phone") ? row.Owner.Phone : null
            ));
        }

        return new CommunityDirectoryResponse(neighbors, neighbors.Count, totalHouseholds);
    }

    public async Task<DocumentDownloadResponse> GetDocumentDownloadUrlAsync(Guid communityId, Guid id, CancellationToken ct = default)
    {
        var doc = await db.HoaDocuments.FirstOrDefaultAsync(
                d => d.CommunityId == communityId && d.Id == id && d.Visibility == DocumentVisibility.Owner, ct)
            ?? throw new DomainException("NOT_FOUND", "Document not found.", 404);

        var url = await storage.GetPreSignedUrlAsync(doc.StorageKey, ct);
        return new DocumentDownloadResponse(url, DateTimeOffset.UtcNow.AddMinutes(5));
    }
}
