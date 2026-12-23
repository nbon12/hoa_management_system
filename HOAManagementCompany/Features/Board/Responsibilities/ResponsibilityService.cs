using System.Security.Claims;
using System.Text.RegularExpressions;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Board.Documents;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Responsibilities;

// <!-- REPOWISE:START domain=document-knowledge -->
// Drafting and checking the responsibility list (036). The AI only ever adds Proposed rows, and drops any
// whose page or quotation it can't back up; a board member accepts or rejects each one. The list is read
// for answers in DocumentKnowledgeService.WhoIsResponsibleAsync, which sees Accepted rows only.
// Rows and sources both go through DocumentScope, and log lines carry ids only.
// <!-- REPOWISE:END -->
public sealed partial class ResponsibilityService(
    ApplicationDbContext db,
    DocumentScopeResolver scopes,
    ICommunityScopeResolver communities,
    IDocumentConverter converter,
    TimeProvider clock,
    ILogger<ResponsibilityService> logger)
{
    public const int MaxDraftCharacters = 240_000;
    private const int MaxSources = 10;
    private const int MaxAliases = 12;

    /// <summary>One document isn't drafted from twice in this time, so a double click or a retry costs nothing.</summary>
    private static readonly TimeSpan DraftPause = TimeSpan.FromMinutes(10);

    /// <summary>Under Cloud Run's 300-second request limit.</summary>
    private static readonly TimeSpan DraftTimeLimit = TimeSpan.FromSeconds(240);

    /// <summary>Pages worth sending: the ones that speak of upkeep, cost or insurance.</summary>
    [GeneratedRegex(@"\b(maint|repair|replac|insur|responsib|upkeep|at (its|their|his|the owner)|expense|cost|dedicated to)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Relevant();

    public async Task<ResponsibilityListResponse> ListAsync(ClaimsPrincipal user, ResponsibilityListRequest req, CancellationToken ct)
    {
        var (limit, offset) = Paging.Normalize(req.Limit, req.Offset);
        var status = Parse(req.Status, ResponsibilityStatus.Proposed, "status", "Choose Proposed, Accepted or Rejected.");
        var scope = await scopes.ResolveAsync(LibraryService.UserId(user), ct);
        var readable = Readable(scope, req.CommunityId);
        var counts = await readable.GroupBy(r => r.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var rows = readable.Where(r => r.Status == status);
        // New rows in the order they arrived; the list itself by name.
        rows = status == ResponsibilityStatus.Proposed ? rows.OrderBy(r => r.CreatedAt).ThenBy(r => r.Item).ThenBy(r => r.Id) : rows.OrderBy(r => r.Item).ThenBy(r => r.Id);
        return new ResponsibilityListResponse(
            await DtosAsync(scope, rows.Skip(offset).Take(limit), ct), counts.GetValueOrDefault(status), limit, offset,
            new ResponsibilityCounts(counts.GetValueOrDefault(ResponsibilityStatus.Proposed), counts.GetValueOrDefault(ResponsibilityStatus.Accepted),
                counts.GetValueOrDefault(ResponsibilityStatus.Rejected)),
            await CanDecideAsync(user, req.CommunityId, ScopeOperation.Read, ct), converter.IsAvailable, await AssociationsAsync(req.CommunityId, ct),
            Enum.GetValues<DocumentVisibility>().Where(v => scope.CanRead(req.CommunityId, v)).Select(v => v.ToString()).ToList());
    }

    public async Task<ResponsibilityDto> CreateAsync(ClaimsPrincipal user, ResponsibilitySaveRequest req, CancellationToken ct)
    {
        var scope = await scopes.ResolveAsync(LibraryService.UserId(user), ct);
        var row = new ResponsibilityItem { Id = Guid.NewGuid(), CommunityId = req.CommunityId, CreatedAt = clock.GetUtcNow(), CreatedByUserId = scope.UserId };
        await ApplyAsync(scope, row, req, ct);
        db.ResponsibilityItems.Add(row);
        await db.SaveChangesAsync(ct);
        Log(scope.UserId, req.CommunityId, row.Id, "Added");
        return await DtoAsync(scope, row, ct);
    }

    public async Task<ResponsibilityDto> UpdateAsync(ClaimsPrincipal user, ResponsibilitySaveRequest req, CancellationToken ct)
    {
        var (scope, row) = await FindAsync(user, req, req.Version, ct);
        if (row.Status == ResponsibilityStatus.Accepted && !await CanDecideAsync(user, req.CommunityId, ScopeOperation.Write, ct))
            throw new DomainException("BOARD_MEMBER_REQUIRED", "This row is in use, so only a board member can change it.", StatusCodes.Status403Forbidden);
        await ApplyAsync(scope, row, req, ct);
        if (row.Status == ResponsibilityStatus.Accepted)
        {
            RequireSource(row);
            (row.DecidedAt, row.DecidedByUserId) = (clock.GetUtcNow(), scope.UserId);
        }
        await SaveAsync(row, ct);
        Log(scope.UserId, req.CommunityId, row.Id, "Changed");
        return await DtoAsync(scope, row, ct);
    }

    public async Task<ResponsibilityDto> DecideAsync(ClaimsPrincipal user, ResponsibilityDecisionRequest req, CancellationToken ct)
    {
        var (scope, row) = await FindAsync(user, req, req.Version, ct);
        if (req.Accept)
        {
            RequireSource(row);
            // Accepting is the check that "Documented" was waiting for. A conflict stays one.
            if (row.Confidence == ResponsibilityConfidence.Documented)
                row.Confidence = ResponsibilityConfidence.Confirmed;
        }
        row.Status = req.Accept ? ResponsibilityStatus.Accepted : ResponsibilityStatus.Rejected;
        (row.DecidedAt, row.DecidedByUserId) = (clock.GetUtcNow(), scope.UserId);
        await SaveAsync(row, ct);
        Log(scope.UserId, req.CommunityId, row.Id, row.Status.ToString());
        return await DtoAsync(scope, row, ct);
    }

    public async Task<ResponsibilityDraftResponse> DraftAsync(ClaimsPrincipal user, ResponsibilityDraftRequest req, CancellationToken ct)
    {
        if (!converter.IsAvailable)
            throw new DomainException("DRAFTING_UNAVAILABLE", "Drafting rows needs the AI, which is switched off here. You can add rows yourself.", StatusCodes.Status503ServiceUnavailable);
        var scope = await scopes.ResolveAsync(LibraryService.UserId(user), ct);
        var document = await scope.Filter(db.HoaDocuments.AsNoTracking())
                           .Where(d => d.CommunityId == req.CommunityId && d.Id == req.DocumentId)
                           .Select(d => new { d.Id, d.Name, d.Visibility, d.ConversionStatus, d.ResponsibilitiesDraftedAt }).FirstOrDefaultAsync(ct)
                       ?? throw DocumentKnowledgeService.NotFound();
        if (document.ConversionStatus != DocumentConversionStatus.Converted)
            throw new DomainException("NOT_CONVERTED", "Rows can be drafted once all the document's pages are converted.", StatusCodes.Status409Conflict);

        var pages = await db.DocumentPages.AsNoTracking().Where(p => p.DocumentId == document.Id).OrderBy(p => p.PageNumber)
            .Select(p => new KnowledgePage(p.PageNumber, p.Markdown)).ToListAsync(ct);
        var relevant = pages.Where(p => Relevant().IsMatch(p.Markdown)).ToList();
        var length = 0;
        var sent = relevant.TakeWhile(p => (length += p.Markdown.Length) <= MaxDraftCharacters).ToList();
        if (sent.Count == 0)
            return new ResponsibilityDraftResponse(0, 0, 0, relevant.Count);

        var now = clock.GetUtcNow();
        var before = now - DraftPause;
        if (await db.HoaDocuments.Where(d => d.Id == document.Id && (d.ResponsibilitiesDraftedAt == null || d.ResponsibilitiesDraftedAt < before))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.ResponsibilitiesDraftedAt, now), ct) == 0)
            throw new DomainException("DRAFTED_RECENTLY", "Rows were just drafted from this document. Try again in ten minutes.", StatusCodes.Status409Conflict);

        IReadOnlyList<DraftedResponsibility> drafted;
        var associations = await AssociationsAsync(req.CommunityId, ct);
        var listed = await db.ResponsibilityItems.AsNoTracking().Where(r => r.CommunityId == req.CommunityId)
            .Select(r => new { r.Item, r.Visibility }).ToListAsync(ct);
        try
        {
            using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
            time.CancelAfter(DraftTimeLimit);
            // Names the caller can't see aren't sent; the check below still catches those rows.
            drafted = await converter.DraftResponsibilitiesAsync(document.Name, sent, associations.Select(a => a.Name).ToList(),
                listed.Where(l => scope.CanRead(req.CommunityId, l.Visibility)).Select(l => l.Item).ToList(), time.Token);
        }
        catch (Exception ex)
        {
            await db.HoaDocuments.Where(d => d.Id == document.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.ResponsibilitiesDraftedAt, document.ResponsibilitiesDraftedAt), CancellationToken.None);
            if (ct.IsCancellationRequested)
                throw;
            // The type only: a message could quote the document.
            logger.LogWarning("ResponsibilityDraftFailed: Document={DocumentId} Error={ErrorType}", document.Id, ex.GetType().Name);
            throw new DomainException("DRAFTING_FAILED", "The rows couldn't be drafted. Try again, or add them yourself.", StatusCodes.Status502BadGateway);
        }

        var seen = listed.Select(l => Key(l.Item)).ToHashSet(StringComparer.Ordinal);
        var text = sent.ToDictionary(p => p.PageNumber, p => Plain(p.Markdown));
        var (added, already) = (0, 0);
        foreach (var draft in drafted)
        {
            var sources = draft.Sources.Where(s => text.ContainsKey(s.PageNumber))
                .DistinctBy(s => (s.PageNumber, s.Section)).Take(MaxSources).ToList();
            if (sources.Count == 0 || Trimmed(draft.Item, 200) is not { } item)
                continue;
            if (!seen.Add(Key(item)))
            {
                already++;
                continue;
            }
            Guid? Which(ResponsibleParty party, string? name) => party == ResponsibleParty.Community
                ? associations.FirstOrDefault(a => string.Equals(a.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase))?.Id : null;
            db.ResponsibilityItems.Add(new ResponsibilityItem
            {
                Id = Guid.NewGuid(), CommunityId = req.CommunityId, Item = item, Aliases = Names(draft.Aliases),
                Maintains = draft.Maintains, MaintainsCommunityId = Which(draft.Maintains, draft.MaintainsAssociation),
                Pays = draft.Pays, PaysCommunityId = Which(draft.Pays, draft.PaysAssociation),
                Insures = draft.Insures, InsuresCommunityId = Which(draft.Insures, draft.InsuresAssociation),
                // Only a board member's check makes a row Confirmed.
                Confidence = draft.Conflict ? ResponsibilityConfidence.Conflict : ResponsibilityConfidence.Documented,
                Notes = Trimmed(draft.Notes, 1000), Visibility = document.Visibility, Drafted = true,
                CreatedAt = now.AddTicks(added * 10), CreatedByUserId = scope.UserId,
                Sources = sources.Select(s => new ResponsibilitySource
                {
                    Id = Guid.NewGuid(), DocumentId = document.Id, PageNumber = s.PageNumber, Section = Trimmed(s.Section, 40),
                    // A quotation that isn't on the page is made up, so it isn't kept.
                    Excerpt = Trimmed(s.Excerpt, 300) is { } quote && text[s.PageNumber].Contains(Plain(quote), StringComparison.OrdinalIgnoreCase) ? quote : null,
                }).ToList(),
            });
            added++;
        }
        await db.SaveChangesAsync(CancellationToken.None);
        logger.LogInformation("ResponsibilitiesDrafted: Actor={ActorId} Community={CommunityId} Document={DocumentId} Added={Added} At={UtcNow:o}",
            scope.UserId, req.CommunityId, document.Id, added, now);
        return new ResponsibilityDraftResponse(added, already, sent.Count, relevant.Count - sent.Count);
    }

    private async Task ApplyAsync(DocumentScope scope, ResponsibilityItem row, ResponsibilitySaveRequest req, CancellationToken ct)
    {
        var errors = new List<CompanyErrors.FieldError>();
        var item = req.Item?.Trim() ?? string.Empty;
        if (item.Length is 0 or > 200)
            errors.Add(new("item", item.Length == 0 ? "Say what this row is about." : "Use at most 200 characters."));
        else if (await db.ResponsibilityItems.AnyAsync(r => r.CommunityId == req.CommunityId && r.Id != row.Id
                                                            && r.Item.ToLower() == item.ToLower() && r.Status != ResponsibilityStatus.Rejected, ct))
            errors.Add(new("item", "There is already a row with this name."));
        var notes = req.Notes?.Trim();
        if (notes?.Length > 1000)
            errors.Add(new("notes", "Use at most 1,000 characters."));
        if (!Enum.TryParse<ResponsibilityConfidence>(req.Confidence, out var confidence) || !Enum.IsDefined(confidence))
            errors.Add(new("confidence", "Choose how sure this is."));
        if (!Enum.TryParse<DocumentVisibility>(req.Visibility, out var visibility) || !Enum.IsDefined(visibility) || !scope.CanRead(req.CommunityId, visibility))
            errors.Add(new("visibility", "Choose who can see this row."));

        var associations = (await AssociationsAsync(req.CommunityId, ct)).Select(a => a.Id).ToHashSet();
        (ResponsibleParty, Guid?) Party(string field, PartyInput? input)
        {
            if (!Enum.TryParse<ResponsibleParty>(input?.Party, out var party) || !Enum.IsDefined(party)
                || (party == ResponsibleParty.Community && input!.CommunityId is { } id && !associations.Contains(id)))
                errors.Add(new(field, "Choose who does this."));
            return (party, party == ResponsibleParty.Community ? input!.CommunityId : null);
        }
        var maintains = Party("maintains", req.Maintains);
        var pays = Party("pays", req.Pays);
        var insures = Party("insures", req.Insures);

        var wanted = (req.Sources ?? []).DistinctBy(s => (s.DocumentId, s.PageNumber, s.Section?.Trim())).ToList();
        var ids = wanted.Select(s => s.DocumentId).ToHashSet();
        var documents = await SourceDocuments(scope, req.CommunityId).Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.PageCount ?? 0, ct);
        if (wanted.Count > MaxSources)
            errors.Add(new("sources", $"Use at most {MaxSources} sources."));
        else if (wanted.Any(s => !documents.TryGetValue(s.DocumentId, out var count) || s.PageNumber < 1 || s.PageNumber > count))
            errors.Add(new("sources", "Choose a document and one of its pages for each source."));
        else if (wanted.Any(s => s.Section?.Trim().Length > 40))
            errors.Add(new("sources", "Use at most 40 characters for a section."));
        if (errors.Count > 0)
            throw CompanyErrors.Validation([.. errors]);

        row.Item = item;
        row.Aliases = Names(req.Aliases);
        row.Notes = string.IsNullOrEmpty(notes) ? null : notes;
        // "Confirmed" is what accepting makes it, so a row nobody accepted can't claim it.
        row.Confidence = confidence == ResponsibilityConfidence.Confirmed && row.Status != ResponsibilityStatus.Accepted
            ? ResponsibilityConfidence.Documented : confidence;
        row.Visibility = visibility;
        (row.Maintains, row.MaintainsCommunityId) = maintains;
        (row.Pays, row.PaysCommunityId) = pays;
        (row.Insures, row.InsuresCommunityId) = insures;

        // A source the editor can't see stays: they couldn't have meant to remove it.
        var visible = row.Sources.Count == 0 ? [] : await VisibleSourcesAsync(scope, row, ct);
        foreach (var source in visible.Where(s => !wanted.Any(w => Same(w, s))))
            row.Sources.Remove(source);
        foreach (var source in wanted.Where(w => !visible.Any(s => Same(w, s))))
        {
            var added = new ResponsibilitySource { Id = Guid.NewGuid(), ItemId = row.Id, DocumentId = source.DocumentId, PageNumber = source.PageNumber, Section = Trimmed(source.Section, 40) };
            row.Sources.Add(added);
            db.Entry(added).State = EntityState.Added;
        }
    }

    private static bool Same(SourceInput input, ResponsibilitySource source) =>
        input.DocumentId == source.DocumentId && input.PageNumber == source.PageNumber && Trimmed(input.Section, 40) == source.Section;

    private async Task<List<ResponsibilitySource>> VisibleSourcesAsync(DocumentScope scope, ResponsibilityItem row, CancellationToken ct)
    {
        var ids = row.Sources.Select(s => s.DocumentId).ToHashSet();
        var visible = await scope.Filter(db.HoaDocuments.AsNoTracking()).Where(d => ids.Contains(d.Id)).Select(d => d.Id).ToListAsync(ct);
        return row.Sources.Where(s => visible.Contains(s.DocumentId)).ToList();
    }

    private static void RequireSource(ResponsibilityItem row)
    {
        if (row.Sources.Count == 0 && row.Confidence != ResponsibilityConfidence.Operational)
            throw new DomainException("SOURCE_REQUIRED",
                "Add the page that says so. If no document does, set how sure it is to “Common practice”.", StatusCodes.Status422UnprocessableEntity);
    }

    private async Task<(DocumentScope, ResponsibilityItem)> FindAsync(ClaimsPrincipal user, ResponsibilityRoute route, int version, CancellationToken ct)
    {
        var scope = await scopes.ResolveAsync(LibraryService.UserId(user), ct);
        var row = await scope.Filter(db.ResponsibilityItems).Include(r => r.Sources)
                      .FirstOrDefaultAsync(r => r.CommunityId == route.CommunityId && r.Id == route.ItemId, ct)
                  ?? throw new DomainException("ROW_NOT_FOUND", "This row no longer exists.", StatusCodes.Status404NotFound);
        return row.Version == version ? (scope, row) : throw Changed();
    }

    private async Task SaveAsync(ResponsibilityItem row, CancellationToken ct)
    {
        row.Version++;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Changed();
        }
    }

    private static DomainException Changed() =>
        new("ROW_CHANGED", "Someone else changed this row. Look at it again.", StatusCodes.Status409Conflict);

    private IQueryable<ResponsibilityItem> Readable(DocumentScope scope, Guid communityId) =>
        scope.Filter(db.ResponsibilityItems.AsNoTracking()).Where(r => r.CommunityId == communityId);

    /// <summary>What a row may cite: this community's documents and its master's, as far as the caller may read them.</summary>
    private IQueryable<HoaDocument> SourceDocuments(DocumentScope scope, Guid communityId) =>
        scope.Filter(db.HoaDocuments.AsNoTracking()).Where(d =>
            d.CommunityId == communityId || db.Communities.Any(c => c.Id == communityId && c.ParentCommunityId == d.CommunityId));

    private async Task<List<AssociationDto>> AssociationsAsync(Guid communityId, CancellationToken ct) =>
        await db.Communities.AsNoTracking()
            .Where(c => c.Id == communityId
                        || (c.Status != CommunityStatus.Archived
                            && (c.ParentCommunityId == communityId || db.Communities.Any(self => self.Id == communityId && self.ParentCommunityId == c.Id))))
            .OrderByDescending(c => c.Id == communityId).ThenBy(c => c.CommunityName)
            .Select(c => new AssociationDto(c.Id, c.CommunityName == "" ? c.LegalName : c.CommunityName)).ToListAsync(ct);

    private async Task<bool> CanDecideAsync(ClaimsPrincipal user, Guid communityId, ScopeOperation operation, CancellationToken ct) =>
        await communities.DecideAsync(user, communityId, CommunityCapability.ConfirmResponsibilities, operation, ct) == ScopeDecision.Allowed;

    private async Task<ResponsibilityDto> DtoAsync(DocumentScope scope, ResponsibilityItem row, CancellationToken ct) =>
        (await DtosAsync(scope, db.ResponsibilityItems.AsNoTracking().Where(r => r.Id == row.Id), ct))[0];

    private async Task<List<ResponsibilityDto>> DtosAsync(DocumentScope scope, IQueryable<ResponsibilityItem> query, CancellationToken ct)
    {
        var documents = scope.Filter(db.HoaDocuments.AsNoTracking());
        var rows = await query.Select(r => new
        {
            Row = r,
            Maintains = r.MaintainsCommunity!.CommunityName, Pays = r.PaysCommunity!.CommunityName, Insures = r.InsuresCommunity!.CommunityName,
            DecidedBy = db.Users.Where(u => u.Id == r.DecidedByUserId).Select(u => (u.FirstName + " " + u.LastName).Trim()).FirstOrDefault(),
            Sources = r.Sources.Join(documents, s => s.DocumentId, d => d.Id,
                    (s, d) => new { s.DocumentId, d.ReferenceNumber, d.Name, s.PageNumber, s.Section, s.Excerpt })
                .OrderBy(s => s.ReferenceNumber).ThenBy(s => s.PageNumber).ThenBy(s => s.Section).ToList(),
        }).ToListAsync(ct);
        return rows.Select(r => new ResponsibilityDto(r.Row.Id, r.Row.Item, r.Row.Aliases,
            Party(r.Row.Maintains, r.Row.MaintainsCommunityId, r.Maintains), Party(r.Row.Pays, r.Row.PaysCommunityId, r.Pays),
            Party(r.Row.Insures, r.Row.InsuresCommunityId, r.Insures), r.Row.Confidence.ToString(), r.Row.Notes, r.Row.Visibility.ToString(),
            r.Row.Status.ToString(), r.Row.Drafted, r.DecidedBy, r.Row.DecidedAt, r.Row.Version,
            r.Sources.Select(s => new ResponsibilitySourceDto(s.DocumentId, s.ReferenceNumber, s.Name, s.PageNumber, s.Section, s.Excerpt)).ToList())).ToList();
    }

    private static PartyDto Party(ResponsibleParty party, Guid? communityId, string? name) =>
        new(party.ToString(), communityId, KnowledgeText.Party(party, name));

    private static T Parse<T>(string? text, T fallback, string field, string message) where T : struct, Enum =>
        string.IsNullOrEmpty(text) ? fallback
        : Enum.TryParse<T>(text, out var value) && Enum.IsDefined(value) ? value
        : throw CompanyErrors.Validation(new CompanyErrors.FieldError(field, message));

    private static string[] Names(IEnumerable<string?>? names) =>
        (names ?? []).Select(n => Trimmed(n, 80)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxAliases).ToArray();

    private static string? Trimmed(string? text, int max)
    {
        text = text?.Replace("\0", string.Empty).Trim();
        return string.IsNullOrEmpty(text) ? null : text.Length > max ? text[..max].TrimEnd() : text;
    }

    /// <summary>"Roofs & Siding" and "roofs siding" are the same thing.</summary>
    private static string Key(string item) => string.Join(' ', KnowledgeQuery.Words(item).Where(w => w is not ("and" or "the" or "of")));

    /// <summary>Letters and digits only, so a quotation matches whatever Markdown and spacing surround it.</summary>
    private static string Plain(string text) => string.Join(' ', KnowledgeQuery.Words(text));

    private void Log(string userId, Guid communityId, Guid itemId, string change) =>
        logger.LogInformation("ResponsibilityChange: Actor={ActorId} Community={CommunityId} Row={RowId} Change={Change} At={UtcNow:o}",
            userId, communityId, itemId, change, clock.GetUtcNow());
}
