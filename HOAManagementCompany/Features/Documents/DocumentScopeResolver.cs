using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Documents;

// <!-- REPOWISE:START domain=document-knowledge -->
// Decides which documents a person may read, across all their communities (033 FR-002…FR-004).
// Everything is re-read from the database on every call, so an ended membership or a removed
// resident link takes effect on the next request:
//   Resident of an Active community, or Accountant ........ Owner
//   Board Member .......................................... Owner, Board
//   Community Manager, Company Administrator (own company)  Owner, Board, Manager
// Intentional cross-community query (constitution §3): someone with rights in a sub-association
// also reads the OWNER documents of its immediate parent, when that parent is Active, because the
// master's governing documents bind them. One step up only, never down, never Board or Manager.
// This is the only place that follows ParentCommunityId for access. CommunityScopeResolver, which
// gates everything else, still never does.
// <!-- REPOWISE:END -->

/// <summary>A community the caller can read documents of, and the most restricted level they reach there.</summary>
public sealed record ReadableCommunity(Guid Id, string Name, DocumentVisibility Level);

/// <summary>What one person may read right now. Build it with <see cref="DocumentScopeResolver"/> only.</summary>
public sealed class DocumentScope(string userId, IReadOnlyList<ReadableCommunity> communities)
{
    public string UserId { get; } = userId;
    public IReadOnlyList<ReadableCommunity> Communities { get; } = communities;

    /// <summary>
    /// The scope as a WHERE clause. Every document query must go through this before it ranks,
    /// counts or selects anything.
    /// </summary>
    public IQueryable<HoaDocument> Filter(IQueryable<HoaDocument> documents)
    {
        var owner = At(DocumentVisibility.Owner);
        var board = At(DocumentVisibility.Board);
        var manager = At(DocumentVisibility.Manager);
        return documents.Where(d =>
            (d.Visibility == DocumentVisibility.Owner && owner.Contains(d.CommunityId))
            || (d.Visibility == DocumentVisibility.Board && board.Contains(d.CommunityId))
            || (d.Visibility == DocumentVisibility.Manager && manager.Contains(d.CommunityId)));
    }

    /// <summary>The same rule for rows of the responsibility list (036).</summary>
    public IQueryable<ResponsibilityItem> Filter(IQueryable<ResponsibilityItem> rows)
    {
        var owner = At(DocumentVisibility.Owner);
        var board = At(DocumentVisibility.Board);
        var manager = At(DocumentVisibility.Manager);
        return rows.Where(r =>
            (r.Visibility == DocumentVisibility.Owner && owner.Contains(r.CommunityId))
            || (r.Visibility == DocumentVisibility.Board && board.Contains(r.CommunityId))
            || (r.Visibility == DocumentVisibility.Manager && manager.Contains(r.CommunityId)));
    }

    public bool CanRead(Guid communityId, DocumentVisibility visibility) =>
        Communities.Any(c => c.Id == communityId && c.Level >= visibility);

    /// <summary>
    /// Narrows to the communities matching an id or part of a name. It can only ever remove
    /// communities, so a caller-supplied value never widens access.
    /// </summary>
    public DocumentScope Narrow(string? community)
    {
        if (string.IsNullOrWhiteSpace(community))
            return this;
        var wanted = community.Trim();
        var exact = Communities.Where(c => string.Equals(c.Name, wanted, StringComparison.OrdinalIgnoreCase)
                                           || (Guid.TryParse(wanted, out var id) && c.Id == id)).ToList();
        return new DocumentScope(UserId, exact.Count > 0
            ? exact
            : Communities.Where(c => c.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    private Guid[] At(DocumentVisibility visibility) =>
        Communities.Where(c => c.Level >= visibility).Select(c => c.Id).ToArray();
}

public sealed class DocumentScopeResolver(ApplicationDbContext db)
{
    public async Task<DocumentScope> ResolveAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(userId))
            return new DocumentScope(string.Empty, []);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var viaMembership = await db.CommunityMemberships.AsNoTracking()
            .Where(m => m.UserId == userId
                        && m.Status == MembershipStatus.Active
                        && (m.EndDate == null || m.EndDate >= today)
                        && m.Community.Status != CommunityStatus.Archived)
            .Select(m => new { m.CommunityId, m.Role })
            .ToListAsync(ct);

        var viaHome = await db.UserProperties.AsNoTracking()
            .Where(up => up.UserId == userId && up.Property.Community.Status == CommunityStatus.Active)
            .Select(up => up.Property.CommunityId)
            .Distinct()
            .ToListAsync(ct);

        var viaCompany = await db.Communities.AsNoTracking()
            .Where(c => c.Status != CommunityStatus.Archived
                        && db.CompanyAdministratorGrants.Any(g =>
                            g.UserId == userId && g.RevokedAt == null && g.CompanyId == c.ManagementCompanyId))
            .Select(c => c.Id)
            .ToListAsync(ct);

        var levels = new Dictionary<Guid, DocumentVisibility>();
        void Grant(Guid communityId, DocumentVisibility level)
        {
            if (!levels.TryGetValue(communityId, out var current) || level > current)
                levels[communityId] = level;
        }

        foreach (var membership in viaMembership)
            if (LevelFor(membership.Role) is { } level)
                Grant(membership.CommunityId, level);
        foreach (var communityId in viaHome)
            Grant(communityId, DocumentVisibility.Owner);
        foreach (var communityId in viaCompany)
            Grant(communityId, DocumentVisibility.Manager);

        if (levels.Count == 0)
            return new DocumentScope(userId, []);

        // One step up, Owner only. The ids are taken before any parent is added, so a grandparent
        // can't be reached.
        var direct = levels.Keys.ToArray();
        var parents = await db.Communities.AsNoTracking()
            .Where(c => direct.Contains(c.Id) && c.ParentCommunity != null
                        && c.ParentCommunity.Status == CommunityStatus.Active)
            .Select(c => c.ParentCommunityId!.Value)
            .Distinct()
            .ToListAsync(ct);
        foreach (var parentId in parents)
            Grant(parentId, DocumentVisibility.Owner);

        var ids = levels.Keys.ToArray();
        var names = await db.Communities.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new { c.Id, c.CommunityName, c.LegalName })
            .ToListAsync(ct);
        return new DocumentScope(userId, names
            .Select(c => new ReadableCommunity(c.Id,
                string.IsNullOrWhiteSpace(c.CommunityName) ? c.LegalName : c.CommunityName, levels[c.Id]))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList());
    }

    /// <summary>
    /// The level a membership role reaches. Must agree with <c>CommunityCapability.ViewDocuments</c>:
    /// the roles that hold it are exactly those above Owner here (a test compares them).
    /// </summary>
    public static DocumentVisibility? LevelFor(CommunityRole role) => role switch
    {
        CommunityRole.CommunityManager => DocumentVisibility.Manager,
        CommunityRole.BoardMember => DocumentVisibility.Board,
        CommunityRole.Accountant or CommunityRole.Resident => DocumentVisibility.Owner,
        _ => null
    };
}
