using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Posts;
using HOAManagementCompany.Features.Dashboard.Models;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Dashboard;

// <!-- REPOWISE:START domain=dashboard -->
// GET /dashboard: balance, recent ledger slice, announcements for active property (propertyId claim).
// <!-- REPOWISE:END -->

public class DashboardService(ApplicationDbContext db, TimeProvider clock)
{
    public async Task<DashboardResponse> GetDashboardAsync(Guid propertyId, Guid communityId, CancellationToken ct = default)
    {
        var property = await db.Properties.FindAsync([propertyId], ct)
            ?? throw new Features.Auth.DomainException("NOT_FOUND", "Property not found.", 404);

        // 006: Sequence, not EntryDate, is the authoritative ledger order (a backdated entry can be
        // appended later), so the current balance is the RunningBalance of the highest Sequence.
        var currentBalance = await db.LedgerEntries
            .Where(e => e.PropertyId == propertyId)
            .OrderByDescending(e => e.Sequence)
            .Select(e => e.RunningBalance)
            .FirstOrDefaultAsync(ct);
        var balanceDueDate = property.Status == PropertyStatuses.Retired ? null : CalculateDueDate(property.AssessmentDueDay);

        var openViolations = await db.Violations
            .CountAsync(v => v.PropertyId == propertyId && v.Status == ViolationStatus.Open, ct);

        var documentCount = await db.HoaDocuments.CountAsync(
            d => d.CommunityId == communityId && d.Visibility == DocumentVisibility.Owner, ct);
        var utcNow = DateTime.UtcNow;
        var monthStart = new DateTimeOffset(utcNow.Year, utcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var newDocuments = await db.HoaDocuments
            .CountAsync(d => d.CommunityId == communityId && d.Visibility == DocumentVisibility.Owner && d.CreatedAt >= monthStart, ct);

        var now = clock.GetUtcNow();
        var time = await CommunityTime.ForAsync(db, communityId, ct);
        var pinnedAnnouncement = await db.Announcements.VisibleToResidents(now)
            .Where(a => a.CommunityId == communityId && a.Pinned)
            .OrderByDescending(a => a.PublishedAt)
            .Select(a => new AnnouncementSummary(a.Id, a.Title, a.Body, a.Category.ToString(), a.PublishedAt!.Value, a.AuthorName, time.ZoneId))
            .FirstOrDefaultAsync(ct);

        // Days start at midnight in the community, so tonight's event isn't tomorrow's.
        var weekStart = time.StartOfDay(now);
        var weekEnd = time.StartOfDay(now, days: 7);
        var thisWeekEvents = await db.CalendarEvents.VisibleToResidents(now)
            .Where(e => e.CommunityId == communityId && e.EventDate >= weekStart && e.EventDate < weekEnd)
            .OrderBy(e => e.EventDate)
            .Select(e => new EventSummary(e.Id, e.Title, e.EventDate, e.Location, e.Category.ToString(), e.RsvpEnabled, time.ZoneId))
            .ToListAsync(ct);

        var nextEvent = await db.CalendarEvents.VisibleToResidents(now)
            .Where(e => e.CommunityId == communityId && e.EventDate >= weekEnd)
            .OrderBy(e => e.EventDate)
            .Select(e => new EventSummary(e.Id, e.Title, e.EventDate, e.Location, e.Category.ToString(), e.RsvpEnabled, time.ZoneId))
            .FirstOrDefaultAsync(ct);

        var recentActivity = await db.LedgerEntries
            .Where(e => e.PropertyId == propertyId)
            .OrderByDescending(e => e.EntryDate)
            .ThenByDescending(e => e.Sequence)
            .Take(5)
            .Select(e => new LedgerSummary(e.Id, e.EntryDate, e.Description, e.ChargeAmount, e.PaymentAmount, e.RunningBalance, e.EntryType.ToString()))
            .ToListAsync(ct);

        var communityExpenses = await db.CommunityExpenses
            .Where(e => e.CommunityId == communityId && e.FiscalYear == DateTime.Today.Year)
            .Select(e => new ExpenseSummary(e.Id, e.Label, e.Color, e.Amount))
            .ToListAsync(ct);

        var awaitingInfo = await db.ArchitecturalApplications
            .Where(a => a.PropertyId == propertyId
                        && a.Status == ArcApplicationStatus.Open
                        && a.InfoRequests.Any(i => i.RespondedAt == null))
            .OrderBy(a => a.InfoRequests.Where(i => i.RespondedAt == null).Min(i => i.RequestedAt))
            .Select(a => a.Id)
            .ToListAsync(ct);

        return new DashboardResponse(
            currentBalance,
            balanceDueDate,
            openViolations,
            documentCount,
            newDocuments,
            pinnedAnnouncement,
            thisWeekEvents,
            nextEvent,
            recentActivity,
            communityExpenses,
            new ArchitecturalInfoRequestedSummary(awaitingInfo.Count, awaitingInfo.Count > 0 ? awaitingInfo[0] : null));
    }

    private static string CalculateDueDate(int assessmentDueDay)
    {
        var today = DateTime.Today;
        var thisMonth = new DateTime(today.Year, today.Month, Math.Min(assessmentDueDay, DateTime.DaysInMonth(today.Year, today.Month)));
        var dueDate = thisMonth >= today ? thisMonth : thisMonth.AddMonths(1);
        return dueDate.ToString("yyyy-MM-dd");
    }
}
