using System.Text.Json.Serialization;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace HOAManagementCompany.Features.Documents;

// <!-- REPOWISE:START domain=document-knowledge -->
// The one way to read document text (033 FR-002). The portal, the MCP server (034) and the chat (035)
// all call this service, so there is one place where access is enforced: each query starts from
// DocumentScope.Filter, before anything is ranked, counted or selected. A document outside the scope
// is indistinguishable from one that doesn't exist. Every call writes one KnowledgeRead log line with
// ids and document numbers only — never the query, a title or any text (FR-008).
// <!-- REPOWISE:END -->

/// <summary>Which front door a read came through, for the audit log.</summary>
public enum KnowledgeClient
{
    Portal,
    Mcp,
    Chat
}

public sealed record KnowledgeDocument(
    Guid Id, int Number, Guid CommunityId, string CommunityName, string Title, DocumentCategory Category,
    DocumentAuthority Authority, DocumentVisibility Visibility, DateOnly EffectiveDate, int? PageCount,
    DocumentReviewStatus ReviewStatus, DocumentConversionStatus ConversionStatus, string? Summary, int ConvertedPages);

public sealed record KnowledgeCatalog(
    IReadOnlyList<KnowledgeDocument> Items, int Total, IReadOnlyList<ReadableCommunity> Communities);

/// <summary>A piece of a snippet; <paramref name="Match"/> marks the words that matched.</summary>
public sealed record SnippetPart(string Text, bool Match);

public sealed record KnowledgeHit(
    Guid DocumentId, int Number, int PageNumber, Guid CommunityId, string CommunityName, string Title,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] DocumentReviewStatus ReviewStatus,
    IReadOnlyList<SnippetPart> Snippet);

public sealed record KnowledgeSearchResult(IReadOnlyList<KnowledgeHit> Items, int Total);

/// <summary>The best rows, and how many match in all.</summary>
public sealed record KnowledgeResponsibilities(IReadOnlyList<KnowledgeResponsibility> Items, int Total);

/// <summary>One row of the responsibility list (036), with the sources the reader may open.</summary>
public sealed record KnowledgeResponsibility(
    string Item, string CommunityName, string Maintains, string Pays, string Insures, ResponsibilityConfidence Confidence, string? Notes,
    IReadOnlyList<KnowledgeCitation> Sources);

public sealed record KnowledgeCitation(int Number, int PageNumber, string? Section);

public sealed record KnowledgePage(int PageNumber, string Markdown);

/// <summary><c>Unconverted</c>: pages that were asked for and whose text isn't there yet.</summary>
public sealed record KnowledgeReadResult(
    KnowledgeDocument Document, IReadOnlyList<KnowledgePage> Pages, bool MorePages, int? SupersededByNumber, IReadOnlyList<int> Unconverted);

public sealed class DocumentKnowledgeService(
    ApplicationDbContext db,
    DocumentScopeResolver scopes,
    TimeProvider clock,
    ILogger<DocumentKnowledgeService> logger)
{
    public const int MaxSearchLimit = 25;
    public const int DefaultSearchLimit = 8;

    /// <summary>Most pages one read returns, so an answer can't be drowned in a whole declaration.</summary>
    public const int MaxPagesPerRead = 15;

    private const int MaxResponsibilities = 6;

    // Private-use characters can't occur in converted text, so they mark matches unambiguously.
    private const char MatchStart = '\uE000';
    private const char MatchEnd = '\uE001';

    // Splits "3.2" and "pool/spa" for the highlighter as the index does, and disappears again afterwards.
    private const string Splitter = "\u0001";
    private static readonly string HeadlineOptions =
        $"StartSel={MatchStart}, StopSel={MatchEnd}, MaxFragments=2, MaxWords=28, MinWords=12, FragmentDelimiter=\" … \"";

    public async Task<KnowledgeCatalog> CatalogAsync(string userId, KnowledgeClient client, string? community = null,
        DocumentCategory? category = null, int limit = 200, int offset = 0, CancellationToken ct = default)
    {
        var scope = await ScopeAsync(userId, community, ct);
        var query = Readable(scope, category);
        var total = await query.CountAsync(ct);
        var items = await Project(query
                .OrderBy(d => d.Community.CommunityName).ThenBy(d => d.Category).ThenBy(d => d.Name).ThenBy(d => d.Id)
                .Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, 200)))
            .ToListAsync(ct);
        Log(scope, client, "catalog", items.Select(d => d.Number));
        return new KnowledgeCatalog(items, total, scope.Communities);
    }

    public async Task<KnowledgeSearchResult> SearchAsync(string userId, KnowledgeClient client, string? text,
        string? community = null, DocumentCategory? category = null, int limit = DefaultSearchLimit, int offset = 0,
        CancellationToken ct = default)
    {
        var scope = await ScopeAsync(userId, community, ct);
        var communityIds = scope.Communities.Select(c => c.Id).ToArray();
        var groups = await db.KnowledgeAliases.AsNoTracking()
            .Where(a => communityIds.Contains(a.CommunityId))
            .Select(a => a.Terms)
            .ToListAsync(ct);

        var query = KnowledgeQuery.Parse(text, groups);
        if (query is null || communityIds.Length == 0)
        {
            Log(scope, client, "search", []);
            return new KnowledgeSearchResult([], 0);
        }

        var (anyOf, allOf) = (query.AnyOf, query.AllOf);
        // Joined to the scoped documents, so a page outside the scope is never matched or counted.
        var matches =
            from page in db.DocumentPages.AsNoTracking()
            join document in Readable(scope, category) on page.DocumentId equals document.Id
            where page.SearchVector.Matches(EF.Functions.ToTsQuery("english", anyOf))
            select new { page, document };

        var total = await matches.CountAsync(ct);
        var ranked = await matches
            .Select(m => new
            {
                m.page.Id,
                m.page.PageNumber,
                DocumentId = m.document.Id,
                m.document.ReferenceNumber,
                HasAll = m.page.SearchVector.Matches(EF.Functions.ToTsQuery("english", allOf)),
                // Length-normalized, with a nudge for documents whose own title is about the question.
                Rank = m.page.SearchVector.Rank(EF.Functions.ToTsQuery("english", anyOf), NpgsqlTsRankingNormalization.DivideBy1PlusLogLength)
                       + 0.3f * EF.Functions.ToTsVector("english", m.document.Name).Rank(EF.Functions.ToTsQuery("english", anyOf)),
            })
            .OrderByDescending(m => m.HasAll).ThenByDescending(m => m.Rank)
            .ThenBy(m => m.ReferenceNumber).ThenBy(m => m.PageNumber)
            .Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, MaxSearchLimit))
            .ToListAsync(ct);

        // Snippets are costly to build, so only for the pages being returned.
        var pageIds = ranked.Select(r => r.Id).ToArray();
        var details = await db.DocumentPages.AsNoTracking()
            .Where(p => pageIds.Contains(p.Id))
            .Select(p => new
            {
                p.Id, p.CommunityId, CommunityName = p.Document.Community.CommunityName == "" ? p.Document.Community.LegalName : p.Document.Community.CommunityName, p.Document.Name, p.Document.ReviewStatus,
                Headline = EF.Functions.ToTsQuery("english", anyOf).GetResultHeadline("english",
                    p.Markdown.Replace(".", Splitter + "." + Splitter).Replace("/", Splitter + "/" + Splitter), HeadlineOptions),
            })
            .ToDictionaryAsync(p => p.Id, ct);

        var hits = ranked.Where(r => details.ContainsKey(r.Id)).Select(r =>
        {
            var d = details[r.Id];
            return new KnowledgeHit(r.DocumentId, r.ReferenceNumber, r.PageNumber, d.CommunityId, d.CommunityName, d.Name,
                d.ReviewStatus, Snippet(d.Headline));
        }).ToList();
        Log(scope, client, "search", hits.Select(h => h.Number));
        return new KnowledgeSearchResult(hits, total);
    }

    /// <summary>
    /// Who maintains, pays for and insures something: the best rows of the responsibility list that a board
    /// member has accepted (036). A source the caller can't read is left out of its row.
    /// </summary>
    public async Task<KnowledgeResponsibilities> WhoIsResponsibleAsync(string userId, KnowledgeClient client, string? item,
        string? community = null, CancellationToken ct = default)
    {
        var scope = await ScopeAsync(userId, community, ct);
        var communityIds = scope.Communities.Select(c => c.Id).ToArray();
        var groups = await db.KnowledgeAliases.AsNoTracking().Where(a => communityIds.Contains(a.CommunityId)).Select(a => a.Terms).ToListAsync(ct);
        if (KnowledgeQuery.Parse(item, groups) is not { } query)
        {
            Log(scope, client, "responsibility", []);
            return new KnowledgeResponsibilities([], 0);
        }

        var (anyOf, allOf) = (query.AnyOf, query.AllOf);
        // Naming a community narrows the rows, not their sources: a row can cite its master's documents.
        var documents = Readable(string.IsNullOrWhiteSpace(community) ? scope : await ScopeAsync(userId, null, ct), null);
        // Without its punctuation, as pages are searched: Postgres takes "Roofs/siding" for a file name.
        var matching = scope.Filter(db.ResponsibilityItems.AsNoTracking())
            .Where(r => r.Status == ResponsibilityStatus.Accepted)
            .Select(r => new { Row = r, Words = EF.Functions.ToTsVector("english", ApplicationDbContext.RegexpReplace(r.Item + " " + string.Join(" ", r.Aliases), "[^[:alnum:]]+", " ", "g")) })
            .Where(r => r.Words.Matches(EF.Functions.ToTsQuery("english", anyOf)));
        var rows = await matching
            .OrderByDescending(r => r.Words.Matches(EF.Functions.ToTsQuery("english", allOf)))
            .ThenByDescending(r => r.Words.Rank(EF.Functions.ToTsQuery("english", anyOf), NpgsqlTsRankingNormalization.DivideBy1PlusLogLength))
            .ThenBy(r => r.Row.Item).ThenBy(r => r.Row.Id)
            .Take(MaxResponsibilities)
            .Select(r => new
            {
                r.Row.Item, CommunityName = r.Row.Community.CommunityName == "" ? r.Row.Community.LegalName : r.Row.Community.CommunityName, r.Row.Maintains, r.Row.Pays, r.Row.Insures, r.Row.Confidence, r.Row.Notes,
                MaintainsName = r.Row.MaintainsCommunity!.CommunityName == "" ? r.Row.MaintainsCommunity.LegalName : r.Row.MaintainsCommunity.CommunityName,
                PaysName = r.Row.PaysCommunity!.CommunityName == "" ? r.Row.PaysCommunity.LegalName : r.Row.PaysCommunity.CommunityName,
                InsuresName = r.Row.InsuresCommunity!.CommunityName == "" ? r.Row.InsuresCommunity.LegalName : r.Row.InsuresCommunity.CommunityName,
                Sources = r.Row.Sources.Join(documents, s => s.DocumentId, d => d.Id, (s, d) => new KnowledgeCitation(d.ReferenceNumber, s.PageNumber, s.Section)).ToList(),
            })
            .ToListAsync(ct);
        var total = rows.Count < MaxResponsibilities ? rows.Count : await matching.CountAsync(ct);
        Log(scope, client, "responsibility", rows.SelectMany(r => r.Sources).Select(s => s.Number));
        return new KnowledgeResponsibilities(rows.Select(r => new KnowledgeResponsibility(r.Item, r.CommunityName, KnowledgeText.Party(r.Maintains, r.MaintainsName),
            KnowledgeText.Party(r.Pays, r.PaysName), KnowledgeText.Party(r.Insures, r.InsuresName), r.Confidence, r.Notes,
            r.Sources.OrderBy(s => s.Number).ThenBy(s => s.PageNumber).ToList())).ToList(), total);
    }

    /// <summary>
    /// Reads a document's pages. <paramref name="document"/> is a citation number ("D12" or "12") or an id;
    /// <paramref name="pages"/> is a list such as "3-5,9", or null for the start of the document.
    /// </summary>
    public async Task<KnowledgeReadResult> ReadAsync(string userId, KnowledgeClient client, string document,
        string? pages = null, CancellationToken ct = default)
    {
        var scope = await ScopeAsync(userId, null, ct);
        var match = await Project(ByReference(Readable(scope, null), document)).FirstOrDefaultAsync(ct);
        if (match is null)
        {
            Log(scope, client, "read", []);
            throw NotFound();
        }

        var pageCount = match.PageCount ?? 0;
        IReadOnlyList<int> wanted = string.IsNullOrWhiteSpace(pages)
            ? Enumerable.Range(1, Math.Min(pageCount, MaxPagesPerRead)).ToList()
            : PageRanges.Parse(pages, pageCount, MaxPagesPerRead)
              ?? throw new DomainException("INVALID_PAGES", "Give pages as a list such as \"3-5,9\".",
                  StatusCodes.Status422UnprocessableEntity);

        var found = await db.DocumentPages.AsNoTracking()
            .Where(p => p.DocumentId == match.Id && wanted.Contains(p.PageNumber))
            .OrderBy(p => p.PageNumber)
            .Select(p => new KnowledgePage(p.PageNumber, p.Markdown))
            .ToListAsync(ct);

        // The replacement is named only when the caller may read it too.
        var supersededBy = await Readable(scope, null)
            .Where(d => d.SupersedesDocumentId == match.Id)
            .OrderByDescending(d => d.EffectiveDate)
            .Select(d => (int?)d.ReferenceNumber)
            .FirstOrDefaultAsync(ct);

        Log(scope, client, "read", [match.Number]);
        return new KnowledgeReadResult(match, found, wanted.Count > 0 && wanted[^1] < pageCount, supersededBy,
            wanted.Except(found.Select(p => p.PageNumber)).ToList());
    }

    /// <summary>The storage key of a document the caller may read, for a signed link; null otherwise.</summary>
    public async Task<string?> FindStorageKeyAsync(string userId, KnowledgeClient client, string document, CancellationToken ct = default)
    {
        var scope = await ScopeAsync(userId, null, ct);
        var match = await ByReference(Readable(scope, null), document)
            .Select(d => new { d.StorageKey, d.ReferenceNumber }).FirstOrDefaultAsync(ct);
        Log(scope, client, "open", match is null ? [] : [match.ReferenceNumber]);
        return match?.StorageKey;
    }

    public static DomainException NotFound() =>
        new("DOCUMENT_NOT_FOUND", "There is no document with that number that you can read.", StatusCodes.Status404NotFound);

    private async Task<DocumentScope> ScopeAsync(string userId, string? community, CancellationToken ct)
    {
        var scope = (await scopes.ResolveAsync(userId, ct)).Narrow(community);
        if (scope.Communities.Count == 0 && !string.IsNullOrWhiteSpace(community))
            throw new DomainException("COMMUNITY_NOT_FOUND", "None of the communities you can read match that name.",
                StatusCodes.Status404NotFound);
        return scope;
    }

    private IQueryable<HoaDocument> Readable(DocumentScope scope, DocumentCategory? category)
    {
        var query = scope.Filter(db.HoaDocuments.AsNoTracking());
        return category is { } c ? query.Where(d => d.Category == c) : query;
    }

    private static IQueryable<HoaDocument> ByReference(IQueryable<HoaDocument> documents, string? reference)
    {
        var text = (reference ?? string.Empty).Trim().Trim('[', ']');
        if (Guid.TryParse(text, out var id))
            return documents.Where(d => d.Id == id);
        if (text.StartsWith('D') || text.StartsWith('d'))
            text = text[1..];
        return int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)
            ? documents.Where(d => d.ReferenceNumber == number)
            : documents.Where(_ => false);
    }

    private static IQueryable<KnowledgeDocument> Project(IQueryable<HoaDocument> documents) =>
        documents.Select(d => new KnowledgeDocument(d.Id, d.ReferenceNumber, d.CommunityId, d.Community.CommunityName == "" ? d.Community.LegalName : d.Community.CommunityName, d.Name,
            d.Category, d.Authority, d.Visibility, d.EffectiveDate, d.PageCount, d.ReviewStatus, d.ConversionStatus, d.Summary, d.Pages.Count));

    /// <summary>Splits a marked headline into plain and matching parts, without Markdown table and heading marks.</summary>
    internal static IReadOnlyList<SnippetPart> Snippet(string headline)
    {
        var clean = System.Text.RegularExpressions.Regex.Replace(headline.Replace(Splitter, string.Empty), @"[\s|#*_>`]+", " ").Trim();
        var parts = new List<SnippetPart>();
        var match = false;
        foreach (var piece in clean.Split(MatchStart, MatchEnd))
        {
            if (piece.Length > 0)
                parts.Add(new SnippetPart(piece, match));
            match = !match;
        }
        return parts;
    }

    private void Log(DocumentScope scope, KnowledgeClient client, string operation, IEnumerable<int> documents) =>
        logger.LogInformation(
            "KnowledgeRead: User={UserId} Client={Client} Operation={Operation} Communities={Communities} Documents={Documents} At={UtcNow:o}",
            scope.UserId, client, operation, string.Join(',', scope.Communities.Select(c => c.Id)),
            string.Join(',', documents.Distinct().Order()), clock.GetUtcNow());
}
