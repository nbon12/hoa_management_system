using System.Security.Claims;
using System.Text.Json;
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
// Every write holds one lock per community, so two people can't put the same thing on the list twice.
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
    /// <summary>Pages go to the AI in parts of about this size, side by side, so each part is answered in time.</summary>
    public const int DraftPartCharacters = 40_000;
    private const int MaxDefinitionCharacters = 20_000;
    private const int LockKeySpace = 36_001;
    private const int MaxSources = 10;
    private const int MaxAliases = 12;

    /// <summary>One document isn't drafted from twice in this time, so a double click or a retry costs nothing.</summary>
    private static readonly TimeSpan DraftPause = TimeSpan.FromMinutes(10);

    /// <summary>Under the 100 seconds or so after which Cloudflare gives up on a request that hasn't answered.</summary>
    private static readonly TimeSpan DraftTimeLimit = TimeSpan.FromSeconds(90);

    /// <summary>Pages worth sending: the ones that speak of upkeep, cost or insurance.</summary>
    [GeneratedRegex(@"\b(maint|repair|replac|insur|responsib|upkeep|at (its|their|his|the owner)|expense|cost|dedicated to)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Relevant();

    /// <summary>A page that says what "the Association" means: "Association means …", (the "Association"), "as the context requires".</summary>
    [GeneratedRegex("""\bassociations?["”'’*_)]*\s+(shall\s+|will\s+)?(means?|refers?\s+to|is\s+defined)\b|["“'‘][\s*_]*(\w+\s+){0,2}association[\s*_]*["”'’]|\bas\s+the\s+context\s+(may\s+)?requires?\b""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Defining();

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
            Enum.GetValues<DocumentVisibility>().Where(v => MayUse(scope, req.CommunityId, v)).Select(v => v.ToString()).ToList());
    }

    /// <summary>The documents a row may cite, this community's own first.</summary>
    public async Task<CitableDocumentsResponse> CitableAsync(ClaimsPrincipal user, CitableDocumentsRequest req, CancellationToken ct)
    {
        var (limit, offset) = Paging.Normalize(req.Limit, req.Offset);
        var documents = SourceDocuments(await scopes.ResolveAsync(LibraryService.UserId(user), ct), req.CommunityId);
        var items = await documents.OrderByDescending(d => d.CommunityId == req.CommunityId).ThenBy(d => d.ReferenceNumber).Skip(offset).Take(limit)
            .Select(d => new CitableDocumentDto(d.Id, d.ReferenceNumber, d.Name, d.CommunityId == req.CommunityId ? null
                : d.Community.CommunityName == "" ? d.Community.LegalName : d.Community.CommunityName)).ToListAsync(ct);
        return new CitableDocumentsResponse(items, await documents.CountAsync(ct), limit, offset);
    }

    public Task<ResponsibilityDto> CreateAsync(ClaimsPrincipal user, ResponsibilitySaveRequest req, CancellationToken ct) => LockedAsync(req.CommunityId, async () =>
    {
        var scope = await scopes.ResolveAsync(LibraryService.UserId(user), ct);
        var row = new ResponsibilityItem { Id = Guid.NewGuid(), CommunityId = req.CommunityId, CreatedAt = clock.GetUtcNow(), CreatedByUserId = scope.UserId };
        await ApplyAsync(scope, row, req, ct);
        db.ResponsibilityItems.Add(row);
        await db.SaveChangesAsync(ct);
        Log(scope.UserId, req.CommunityId, row.Id, "Added");
        return await DtoAsync(scope, row, ct);
    }, ct);

    public Task<ResponsibilityDto> UpdateAsync(ClaimsPrincipal user, ResponsibilitySaveRequest req, CancellationToken ct) => LockedAsync(req.CommunityId, async () =>
    {
        var (scope, row) = await FindAsync(user, req, req.Version, ct);
        if (row.Status == ResponsibilityStatus.Accepted && !await CanDecideAsync(user, req.CommunityId, ScopeOperation.Write, ct))
            throw new DomainException("BOARD_MEMBER_REQUIRED", "This row is in use, so only a board member can change it.", StatusCodes.Status403Forbidden);
        await ApplyAsync(scope, row, req, ct);
        if (row.Status == ResponsibilityStatus.Accepted)
        {
            await RequireSourceAsync(scope, row, ct);
            (row.DecidedAt, row.DecidedByUserId) = (clock.GetUtcNow(), scope.UserId);
        }
        await SaveAsync(row, ct);
        Log(scope.UserId, req.CommunityId, row.Id, "Changed");
        return await DtoAsync(scope, row, ct);
    }, ct);

    public Task<ResponsibilityDto> DecideAsync(ClaimsPrincipal user, ResponsibilityDecisionRequest req, CancellationToken ct) => LockedAsync(req.CommunityId, async () =>
    {
        var (scope, row) = await FindAsync(user, req, req.Version, ct);
        if (req.Accept)
        {
            await RequireSourceAsync(scope, row, ct);
            // A rejected row's name may have been used again since.
            if (await IsTakenAsync(req.CommunityId, row.Id, row.Item, ct))
                throw new DomainException("ROW_EXISTS", "There is already a row with this name. Change that one, or give this one another name.", StatusCodes.Status409Conflict);
            // Accepting is the check that "Documented" was waiting for. A conflict stays one.
            if (row.Confidence == ResponsibilityConfidence.Documented)
                row.Confidence = ResponsibilityConfidence.Confirmed;
        }
        row.Status = req.Accept ? ResponsibilityStatus.Accepted : ResponsibilityStatus.Rejected;
        (row.DecidedAt, row.DecidedByUserId) = (clock.GetUtcNow(), scope.UserId);
        await SaveAsync(row, ct);
        Log(scope.UserId, req.CommunityId, row.Id, row.Status.ToString());
        return await DtoAsync(scope, row, ct);
    }, ct);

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

        if (document.Visibility == DocumentVisibility.Manager)
            throw BoardCantCheck();

        var pages = await db.DocumentPages.AsNoTracking().Where(p => p.DocumentId == document.Id).OrderBy(p => p.PageNumber)
            .Select(p => new KnowledgePage(p.PageNumber, p.Markdown)).ToListAsync(ct);
        var relevant = pages.Where(p => Relevant().IsMatch(p.Markdown)).ToList();
        var length = 0;
        var sent = relevant.TakeWhile(p => (length += p.Markdown.Length) <= MaxDraftCharacters).ToList();
        if (sent.Count == 0)
            return new ResponsibilityDraftResponse(0, 0, 0, relevant.Count, []);
        // Every part gets the pages that define the names, or the AI would take "the Association" for the document's own.
        var defining = pages.Where(p => Defining().IsMatch(p.Markdown)).ToList();
        length = 0;
        var definitions = defining.TakeWhile(p => (length += p.Markdown.Length) <= MaxDefinitionCharacters).ToList();

        var now = clock.GetUtcNow();
        var before = now - DraftPause;
        if (await db.HoaDocuments.Where(d => d.Id == document.Id && (d.ResponsibilitiesDraftedAt == null || d.ResponsibilitiesDraftedAt < before))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.ResponsibilitiesDraftedAt, now), ct) == 0)
            throw new DomainException("DRAFTED_RECENTLY", "Rows were just drafted from this document. Try again in ten minutes.", StatusCodes.Status409Conflict);

        var associations = await AssociationsAsync(req.CommunityId, ct);
        // Names the caller can't see aren't sent; the check when saving still catches those rows.
        var listed = await Readable(scope, req.CommunityId).Select(r => r.Item).ToListAsync(ct);
        using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
        time.CancelAfter(DraftTimeLimit);
        var parts = await Task.WhenAll(Parts(sent).Select(p => (IReadOnlyList<KnowledgePage>)p.Union(definitions).OrderBy(q => q.PageNumber).ToList()).Select(async part =>
        {
            try
            {
                var rows = await converter.DraftResponsibilitiesAsync(document.Name, part, associations.Select(a => a.Name).ToList(), listed, time.Token);
                return (Pages: part, Rows: rows, Error: (Exception?)null);
            }
            catch (Exception ex)
            {
                return (Pages: part, Rows: [], Error: ex);
            }
        }));
        ct.ThrowIfCancellationRequested();
        var failures = parts.Where(p => p.Error is not null).ToList();
        foreach (var failure in failures)
            // The type only: a message could quote the document.
            logger.LogWarning("ResponsibilityDraftFailed: Document={DocumentId} Pages={PageCount} Error={ErrorType}", document.Id, failure.Pages.Count, failure.Error!.GetType().Name);
        if (failures.Count == parts.Length)
        {
            // An answer that was cut off is paid for, so only a request the AI never worked on gives the turn back.
            var worked = failures.Any(f => f.Error is OperationCanceledException or InvalidOperationException or ConversionFailedException or JsonException or IOException);
            if (!worked)
                await db.HoaDocuments.Where(d => d.Id == document.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.ResponsibilitiesDraftedAt, document.ResponsibilitiesDraftedAt), CancellationToken.None);
            throw new DomainException("DRAFTING_FAILED", $"The rows couldn't be drafted. Try again{(worked ? " in ten minutes" : "")}, or add them yourself.", StatusCodes.Status502BadGateway);
        }

        // The person may leave now, but the answer is paid for, so it is kept.
        var (added, already, differing) = await LockedAsync(req.CommunityId, () => AddDraftsAsync(scope, document.Id, req.CommunityId, associations,
            parts.SelectMany(p => p.Rows.Select(r => (p.Pages, r))).ToList(), now), CancellationToken.None);
        logger.LogInformation("ResponsibilitiesDrafted: Actor={ActorId} Community={CommunityId} Document={DocumentId} Added={Added} At={UtcNow:o}",
            scope.UserId, req.CommunityId, document.Id, added, now);
        var read = parts.Where(p => p.Error is null).SelectMany(p => p.Pages).Distinct().Count();
        return new ResponsibilityDraftResponse(added, already, read, relevant.Union(defining).Count() - read, differing);
    }

    private static DomainException BoardCantCheck() => new("BOARD_CANT_CHECK",
        "Only managers can open this document, so the board couldn't check rows from it. Open it to the board first.", StatusCodes.Status409Conflict);

    private static List<IReadOnlyList<KnowledgePage>> Parts(IReadOnlyList<KnowledgePage> pages)
    {
        var parts = new List<List<KnowledgePage>>();
        var length = 0;
        foreach (var page in pages)
        {
            if (parts.Count == 0 || length + page.Markdown.Length > DraftPartCharacters)
            {
                parts.Add([]);
                length = 0;
            }
            parts[^1].Add(page);
            length += page.Markdown.Length;
        }
        return [.. parts];
    }

    private async Task<(int Added, int Already, IReadOnlyList<ResponsibilityDifferenceDto> Differing)> AddDraftsAsync(DocumentScope scope, Guid documentId, Guid communityId,
        List<AssociationDto> associations, IReadOnlyList<(IReadOnlyList<KnowledgePage> Pages, DraftedResponsibility Row)> drafted, DateTimeOffset now)
    {
        // Read now, not before the AI was asked: the document may have been closed or deleted, and rows added, while it worked.
        var visibility = await scope.Filter(db.HoaDocuments.AsNoTracking()).Where(d => d.CommunityId == communityId && d.Id == documentId)
            .Select(d => (DocumentVisibility?)d.Visibility).FirstOrDefaultAsync() ?? throw DocumentKnowledgeService.NotFound();
        if (visibility == DocumentVisibility.Manager)
            throw BoardCantCheck();
        var listed = (await db.ResponsibilityItems.AsNoTracking().Where(r => r.CommunityId == communityId).ToListAsync()).ToLookup(r => Key(r.Item));
        var found = new HashSet<string>(StringComparer.Ordinal);
        var differing = new SortedDictionary<string, SortedSet<int>>(StringComparer.OrdinalIgnoreCase);
        var mine = new Dictionary<string, ResponsibilityItem>(StringComparer.Ordinal);
        foreach (var (pages, draft) in drafted)
        {
            var text = pages.ToDictionary(p => p.PageNumber, p => Plain(p.Markdown));
            var sources = draft.Sources.Where(s => text.ContainsKey(s.PageNumber))
                .DistinctBy(s => (s.PageNumber, s.Section)).Take(MaxSources).ToList();
            if (sources.Count == 0 || Trimmed(draft.Item, 200) is not { } item)
                continue;
            Guid? Which(ResponsibleParty party, string? name) => party == ResponsibleParty.Community
                ? associations.FirstOrDefault(a => string.Equals(a.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase))?.Id : null;
            var row = new ResponsibilityItem
            {
                Id = Guid.NewGuid(), CommunityId = communityId, Item = item, Aliases = Names(draft.Aliases),
                Maintains = draft.Maintains, MaintainsCommunityId = Which(draft.Maintains, draft.MaintainsAssociation),
                Pays = draft.Pays, PaysCommunityId = Which(draft.Pays, draft.PaysAssociation),
                Insures = draft.Insures, InsuresCommunityId = Which(draft.Insures, draft.InsuresAssociation),
                // Only a board member's check makes a row Confirmed.
                Confidence = draft.Conflict ? ResponsibilityConfidence.Conflict : ResponsibilityConfidence.Documented,
                Notes = Trimmed(draft.Notes, 1000), Visibility = visibility, Drafted = true,
                CreatedAt = now.AddTicks(mine.Count * 10), CreatedByUserId = scope.UserId,
                Sources = sources.Select(s => new ResponsibilitySource
                {
                    Id = Guid.NewGuid(), DocumentId = documentId, PageNumber = s.PageNumber, Section = Trimmed(s.Section, 40),
                    // A quotation that isn't on the page is made up, so it isn't kept.
                    Excerpt = Trimmed(s.Excerpt, 300) is { } quote && text[s.PageNumber].Contains(Plain(quote), StringComparison.OrdinalIgnoreCase) ? quote : null,
                }).ToList(),
            };
            if (listed.Contains(Key(item)))
            {
                found.Add(Key(item));
                // Nothing is changed for them, but the board has to hear that this document says more or something else.
                foreach (var old in listed[Key(item)].Where(r => r.Status != ResponsibilityStatus.Rejected && scope.CanRead(communityId, r.Visibility) && SaysMore(r, row)))
                {
                    if (!differing.TryGetValue(old.Item, out var on))
                        differing[old.Item] = on = [];
                    on.UnionWith(sources.Select(s => s.PageNumber));
                }
                continue;
            }
            if (mine.TryAdd(Key(item), row))
                db.ResponsibilityItems.Add(row);
            else
                Merge(mine[Key(item)], row);
        }
        await db.SaveChangesAsync();
        return (mine.Count, found.Count, differing.Select(d => new ResponsibilityDifferenceDto(d.Key, [.. d.Value])).ToList());
    }

    private static (ResponsibleParty Party, Guid? Which)[] Parties(ResponsibilityItem r) =>
        [(r.Maintains, r.MaintainsCommunityId), (r.Pays, r.PaysCommunityId), (r.Insures, r.InsuresCommunityId)];

    private static bool Contradict((ResponsibleParty Party, Guid? Which) a, (ResponsibleParty Party, Guid? Which) b) =>
        a.Party != ResponsibleParty.Unknown && b.Party != ResponsibleParty.Unknown
        && (a.Party != b.Party || (a.Which is not null && b.Which is not null && a.Which != b.Which));

    /// <summary>True when <paramref name="read"/> names a party that the listed row leaves open, or another one.</summary>
    private static bool SaysMore(ResponsibilityItem row, ResponsibilityItem read) =>
        read.Confidence == ResponsibilityConfidence.Conflict && row.Confidence != ResponsibilityConfidence.Conflict
        || Parties(row).Zip(Parties(read)).Any(p => Contradict(p.First, p.Second)
            || (p.Second.Party != ResponsibleParty.Unknown && (p.First.Party == ResponsibleParty.Unknown || (p.First.Which is null && p.Second.Which is not null))));

    private const string PartsDiffer = "Parts of the document differ on this. Check every page listed.";

    /// <summary>The same thing found in two parts of a document is one row. What one part leaves open, the other fills; only two different answers are a disagreement.</summary>
    private static void Merge(ResponsibilityItem row, ResponsibilityItem other)
    {
        var contradict = Parties(row).Zip(Parties(other)).Any(p => Contradict(p.First, p.Second));
        static (ResponsibleParty, Guid?) Fill((ResponsibleParty Party, Guid? Which) a, (ResponsibleParty Party, Guid? Which) b) =>
            a.Party == ResponsibleParty.Unknown || (a.Party == b.Party && a.Which is null) ? b : a;
        var (mine, theirs) = (Parties(row), Parties(other));
        (row.Maintains, row.MaintainsCommunityId) = Fill(mine[0], theirs[0]);
        (row.Pays, row.PaysCommunityId) = Fill(mine[1], theirs[1]);
        (row.Insures, row.InsuresCommunityId) = Fill(mine[2], theirs[2]);
        if (contradict || other.Confidence == ResponsibilityConfidence.Conflict)
            row.Confidence = ResponsibilityConfidence.Conflict;
        // The warning goes first, so that long notes can't push it out.
        string?[] notes = [contradict ? PartsDiffer : null, row.Notes, other.Notes];
        row.Notes = Trimmed(notes.OfType<string>().Aggregate(string.Empty, (all, n) => all.Contains(n, StringComparison.OrdinalIgnoreCase) ? all : $"{all} {n}"), 1000);
        row.Aliases = Names([.. row.Aliases, .. other.Aliases]);
        foreach (var source in other.Sources.Take(MaxSources - row.Sources.Count).ToList())
            row.Sources.Add(source);
    }

    private Task<T> LockedAsync<T>(Guid communityId, Func<Task<T>> body, CancellationToken ct) => AdvisoryLock.RunAsync(db, LockKeySpace, communityId, body, ct);

    private Task<bool> IsTakenAsync(Guid communityId, Guid rowId, string item, CancellationToken ct) =>
        db.ResponsibilityItems.AnyAsync(r => r.CommunityId == communityId && r.Id != rowId
                                             && r.Item.ToLower() == item.ToLower() && r.Status != ResponsibilityStatus.Rejected, ct);

    /// <summary>Not Manager: a board member has to check every row, and can't open those.</summary>
    private static bool MayUse(DocumentScope scope, Guid communityId, DocumentVisibility visibility) =>
        visibility != DocumentVisibility.Manager && scope.CanRead(communityId, visibility);

    private async Task ApplyAsync(DocumentScope scope, ResponsibilityItem row, ResponsibilitySaveRequest req, CancellationToken ct)
    {
        var errors = new List<CompanyErrors.FieldError>();
        var item = req.Item?.Trim() ?? string.Empty;
        if (item.Length is 0 or > 200)
            errors.Add(new("item", item.Length == 0 ? "Say what this row is about." : "Use at most 200 characters."));
        else if (await IsTakenAsync(req.CommunityId, row.Id, item, ct))
            errors.Add(new("item", "There is already a row with this name."));
        var notes = req.Notes?.Trim();
        if (notes?.Length > 1000)
            errors.Add(new("notes", "Use at most 1,000 characters."));
        if (!Enum.TryParse<ResponsibilityConfidence>(req.Confidence, out var confidence) || !Enum.IsDefined(confidence))
            errors.Add(new("confidence", "Choose how sure this is."));
        if (!Enum.TryParse<DocumentVisibility>(req.Visibility, out var visibility) || !Enum.IsDefined(visibility) || !MayUse(scope, req.CommunityId, visibility))
            errors.Add(new("visibility", "Choose who can see this row."));

        // An association that the row already names stays a choice after the community has moved to another master.
        var associations = (await AssociationsAsync(req.CommunityId, ct)).Select(a => a.Id)
            .Concat(new[] { row.MaintainsCommunityId, row.PaysCommunityId, row.InsuresCommunityId }.OfType<Guid>()).ToHashSet();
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
        // What the person sees on the row stays valid, even when its document isn't one that a new source could cite.
        var visible = row.Sources.Count == 0 ? [] : await VisibleSourcesAsync(scope, row, ct);
        var ids = wanted.Select(s => s.DocumentId).ToHashSet();
        // A document that was never converted has no page count, so any page is taken on the person's word.
        var documents = await SourceDocuments(scope, req.CommunityId).Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.PageCount ?? int.MaxValue, ct);
        if (wanted.Count > MaxSources)
            errors.Add(new("sources", $"Use at most {MaxSources} sources."));
        else if (wanted.Where(w => !visible.Any(s => Same(w, s))).Any(s => !documents.TryGetValue(s.DocumentId, out var count) || s.PageNumber < 1 || s.PageNumber > count))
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

    /// <summary>Only a page the person can open counts: they are vouching for what it says.</summary>
    private async Task RequireSourceAsync(DocumentScope scope, ResponsibilityItem row, CancellationToken ct)
    {
        if (row.Confidence != ResponsibilityConfidence.Operational && (await VisibleSourcesAsync(scope, row, ct)).Count == 0)
            throw new DomainException("SOURCE_REQUIRED",
                "Add a page that says so and that you can open. If no document does, set how sure it is to “Common practice”.", StatusCodes.Status422UnprocessableEntity);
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
            Maintains = r.MaintainsCommunity!.CommunityName == "" ? r.MaintainsCommunity.LegalName : r.MaintainsCommunity.CommunityName,
            Pays = r.PaysCommunity!.CommunityName == "" ? r.PaysCommunity.LegalName : r.PaysCommunity.CommunityName,
            Insures = r.InsuresCommunity!.CommunityName == "" ? r.InsuresCommunity.LegalName : r.InsuresCommunity.CommunityName,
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

    /// <summary>Written once the change is committed, and once however often the lock retries.</summary>
    private void Log(string userId, Guid communityId, Guid itemId, string change)
    {
        var now = clock.GetUtcNow();
        PendingEvents.Write(() => logger.LogInformation("ResponsibilityChange: Actor={ActorId} Community={CommunityId} Row={RowId} Change={Change} At={UtcNow:o}",
            userId, communityId, itemId, change, now));
    }
}
