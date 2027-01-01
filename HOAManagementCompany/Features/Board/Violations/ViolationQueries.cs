using System.Linq.Expressions;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Board.Posts;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Violations;

/// <summary>Reads violations for both sides (041). The caller has checked that this person may see them.</summary>
public sealed class ViolationQueries(ApplicationDbContext db, ViolationMail mail, TimeProvider clock)
{
    public async Task<ViolationsResponse> ListAsync(ViolationsQuery q, bool canManage, CancellationToken ct)
    {
        var time = await CommunityTime.ForAsync(db, q.CommunityId, ct);
        var overdue = ViolationRules.IsOverdue(time.Day(clock.GetUtcNow()));
        Expression<Func<Violation, bool>> filter = q.Filter switch
        {
            null or "" or "open" => v => v.Status == ViolationStatus.Open,
            "overdue" => overdue,
            "saysFixed" => ViolationRules.OwnerSaysFixed,
            "closed" => v => v.Status == ViolationStatus.Closed,
            "all" => _ => true,
            _ => throw Bad("filter", "filter must be open, overdue, saysFixed, closed or all."),
        };
        if (q.Sort is not (null or "" or "fixBy" or "title" or "home")) throw Bad("sort", "sort must be fixBy, title or home.");
        if (q.Dir is not (null or "" or "asc" or "desc")) throw Bad("dir", "dir must be asc or desc.");
        var search = ViolationRules.Text(q.Search)?.ToLowerInvariant();
        if (search is { Length: > 100 }) throw Bad("search", "Search can be at most 100 characters.");
        var (limit, offset) = Paging.Normalize(q.Limit, q.Offset);

        var all = db.Violations.AsNoTracking().Where(v => v.CommunityId == q.CommunityId);
        // The counts ignore the search and the filter, so the filters always show the whole community.
        var open = await all.CountAsync(v => v.Status == ViolationStatus.Open, ct);
        var closed = await all.CountAsync(v => v.Status == ViolationStatus.Closed, ct);
        var counts = new ViolationCounts(open, await all.CountAsync(overdue, ct), await all.CountAsync(ViolationRules.OwnerSaysFixed, ct), closed, open + closed);

        var matches = all.Where(filter);
        if (search is not null)
            matches = matches.Where(v => v.Title.ToLower().Contains(search) || v.RuleCited!.ToLower().Contains(search) || v.Property.Address.ToLower().Contains(search)
                || (v.Property.Owner!.FirstName + " " + v.Property.Owner.LastName).ToLower().Contains(search));
        var total = await matches.CountAsync(ct);
        var descending = q.Dir == "desc";
        var ordered = q.Sort switch
        {
            "title" => By(v => EF.Functions.Collate(v.Title, "natural_sort")),
            "home" => By(v => EF.Functions.Collate(v.Property.Address, "natural_sort")),
            _ => By(v => v.DueDate),
        };
        var page = await ordered.ThenBy(v => v.Id).Skip(offset).Take(limit).Select(v => new
        {
            v.Id, v.Title, v.Category, v.Property.Address, v.Status, v.DueDate, v.IssuedDate,
            First = v.Property.Owner!.FirstName, Last = v.Property.Owner.LastName,
            Entry = v.Events.OrderByDescending(e => e.Number).Select(e => new { e.Kind, e.CreatedAt }).FirstOrDefault(),
        }).ToListAsync(ct);
        var ids = page.Select(v => v.Id).ToList();
        var shown = all.Where(v => ids.Contains(v.Id));
        var late = await shown.Where(overdue).Select(v => v.Id).ToListAsync(ct);
        var saidFixed = await shown.Where(ViolationRules.OwnerSaysFixed).Select(v => v.Id).ToListAsync(ct);

        return new ViolationsResponse(page.Select(v => new ViolationRowDto(v.Id, v.Title, v.Category.ToString(), v.Address, HomeRules.OwnerName(v.First ?? "", v.Last ?? ""),
            ViolationRules.Name(v.Status), late.Contains(v.Id), saidFixed.Contains(v.Id), v.DueDate, v.IssuedDate,
            v.Entry is null ? null : new LastEntryDto(ViolationRules.Name(v.Entry.Kind), v.Entry.CreatedAt))).ToList(), total, limit, offset, counts, canManage, time.ZoneId);

        IOrderedQueryable<Violation> By<TKey>(Expression<Func<Violation, TKey>> key) => descending ? matches.OrderByDescending(key) : matches.OrderBy(key);
    }

    /// <param name="forStaff">Managers and board members see what became of the emails. Residents don't.</param>
    public async Task<ViolationDetailDto> DetailAsync(Guid violationId, bool forStaff, bool canManage, CancellationToken ct)
    {
        var v = await db.Violations.AsNoTracking().AsSplitQuery().Include(x => x.Events).Include(x => x.Photos)
            .Include(x => x.Property).ThenInclude(p => p.Owner).SingleAsync(x => x.Id == violationId, ct);
        var time = await CommunityTime.ForAsync(db, v.CommunityId, ct);
        var entries = v.Events.ToDictionary(e => e.Id);
        var emails = forStaff ? await mail.StatesAsync(v.Events, ct) : [];
        return new ViolationDetailDto(v.Id, v.Version, v.Title, v.Category.ToString(), v.RuleCited, v.Description, v.Property.Address,
            v.Property.Owner is { } owner ? HomeRules.OwnerName(owner.FirstName, owner.LastName) : "", ViolationRules.Name(v.Status),
            ViolationRules.IsOverdue(time.Day(clock.GetUtcNow())).Compile()(v), ViolationRules.OwnerSaysFixed.Compile()(v), v.DueDate, v.IssuedDate,
            v.Status == ViolationStatus.Closed ? v.ResolvedDate : null, canManage,
            v.Events.OrderByDescending(e => e.Number).Select(e => new ViolationEntryDto(e.Id, ViolationRules.Name(e.Kind), e.AuthorName, e.CreatedAt, e.Text,
                e.PreviousDueDate, e.DueDate, e.SaysFixed,
                !forStaff || e.Kind == ViolationEventKind.Replied ? null : emails.GetValueOrDefault(e.Id, "noAddress"))).ToList(),
            v.Photos.OrderBy(p => entries[p.EventId].Number).ThenBy(p => p.Position)
                .Select(p => new ViolationPhotoDto(p.Id, p.EventId, entries[p.EventId].AuthorName, entries[p.EventId].CreatedAt)).ToList(),
            time.ZoneId);
    }

    private static Auth.DomainException Bad(string field, string message) => CompanyErrors.Validation(new CompanyErrors.FieldError(field, message));
}
