using System.Security.Claims;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Board.Documents;

// <!-- REPOWISE:START domain=document-knowledge -->
// Managing one community's documents (033 US2–US4). Endpoints first pass the community check
// (CommunityScopeResolver); every query here then also goes through DocumentScope, so a board member
// never sees or changes a Manager document. Log lines carry ids only.
// <!-- REPOWISE:END -->
public sealed class LibraryService(
    ApplicationDbContext db,
    DocumentScopeResolver scopes,
    IDocumentStorage storage,
    IDocumentConverter converter,
    IOptions<DocumentKnowledgeOptions> options,
    TimeProvider clock,
    ILogger<LibraryService> logger)
{
    public const string StoragePrefix = "community-documents/";
    private const int MaxSummary = 4000;
    private const int MaxPageCharacters = 200_000;

    /// <summary>Serializes page edits with starting a document over (key space after CommunityLocks and CompanyLocks).</summary>
    private const int DocumentLock = 33_001;
    private const int MaxWordGroups = 200;

    public static string UserId(ClaimsPrincipal user) =>
        user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? user.FindFirst("sub")?.Value ?? string.Empty;

    public async Task<LibraryListResponse> ListAsync(ClaimsPrincipal user, LibraryListRequest req, CancellationToken ct)
    {
        var (limit, offset) = Paging.Normalize(req.Limit, req.Offset);
        var scope = await scopes.ResolveAsync(UserId(user), ct);
        var all = Readable(scope, req.CommunityId);
        var needsReview = all.Where(d => d.ConversionStatus == DocumentConversionStatus.Converted
                                         && d.ReviewStatus == DocumentReviewStatus.Draft);
        var failed = all.Where(d => d.ConversionStatus == DocumentConversionStatus.Failed);
        var counts = new LibraryCounts(await all.CountAsync(ct), await needsReview.CountAsync(ct), await failed.CountAsync(ct));

        var (query, total) = req.Filter switch
        {
            "needsReview" => (needsReview, counts.NeedsReview),
            "failed" => (failed, counts.Failed),
            _ => (all, counts.All),
        };
        var items = await query
            .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Name).ThenBy(d => d.Id)
            .Skip(offset).Take(limit)
            .Select(ToDto)
            .ToListAsync(ct);
        return new LibraryListResponse(items, total, limit, offset, counts, Allowed(scope, req.CommunityId),
            converter.IsAvailable, options.Value.MaxFileBytes);
    }

    public async Task<LibraryDetailDto> DetailAsync(ClaimsPrincipal user, LibraryDocumentRoute req, CancellationToken ct)
    {
        var scope = await scopes.ResolveAsync(UserId(user), ct);
        return await DetailAsync(scope, req, ct);
    }

    private async Task<LibraryDetailDto> DetailAsync(DocumentScope scope, LibraryDocumentRoute req, CancellationToken ct)
    {
        var readable = Readable(scope, req.CommunityId);
        var row = await readable.Where(d => d.Id == req.DocumentId)
                      .Select(d => new { d.Summary, d.SuggestedCategory, d.SuggestedVisibility, d.SupersedesDocumentId, d.ReviewedByUserId, d.ReviewedAt })
                      .FirstOrDefaultAsync(ct)
                  ?? throw DocumentKnowledgeService.NotFound();
        var document = await readable.Where(d => d.Id == req.DocumentId).Select(ToDto).FirstAsync(ct);
        var supersedes = row.SupersedesDocumentId is { } oldId
            ? await readable.Where(d => d.Id == oldId).Select(d => new LibraryReference(d.Id, d.ReferenceNumber, d.Name)).FirstOrDefaultAsync(ct)
            : null;
        var supersededBy = await readable.Where(d => d.SupersedesDocumentId == req.DocumentId)
            .OrderByDescending(d => d.EffectiveDate)
            .Select(d => new LibraryReference(d.Id, d.ReferenceNumber, d.Name)).FirstOrDefaultAsync(ct);
        var reviewer = row.ReviewedByUserId is null ? null : (await NamesAsync([row.ReviewedByUserId], ct)).GetValueOrDefault(row.ReviewedByUserId);
        var emptyPages = await db.DocumentPages.AsNoTracking().Where(p => p.DocumentId == req.DocumentId && p.Markdown.Trim() == "")
            .OrderBy(p => p.PageNumber).Select(p => p.PageNumber).ToListAsync(ct);
        return new LibraryDetailDto(document, row.Summary, row.SuggestedCategory?.ToString(), row.SuggestedVisibility?.ToString(),
            supersedes, supersededBy, reviewer, row.ReviewedAt, Allowed(scope, req.CommunityId), converter.IsAvailable, emptyPages);
    }

    public async Task<LibraryDocumentDto> UploadAsync(ClaimsPrincipal user, Guid communityId, IFormFile file, string? title,
        string? category, string? visibility, CancellationToken ct)
    {
        var errors = new List<CompanyErrors.FieldError>();
        if (!TryParse<DocumentCategory>(category, out var chosenCategory))
            errors.Add(new("category", "Choose a category."));
        var chosenVisibility = DocumentVisibility.Board;
        if (!string.IsNullOrWhiteSpace(visibility) && !TryParse(visibility, out chosenVisibility))
            errors.Add(new("visibility", "Choose who can see this document."));
        title = title?.Trim();
        if (title?.Length > 200)
            errors.Add(new("title", "Use at most 200 characters."));
        if (errors.Count > 0)
            throw CompanyErrors.Validation([.. errors]);

        var scope = await scopes.ResolveAsync(UserId(user), ct);
        RequireOwnReach(scope, communityId, chosenVisibility);

        if (file.Length > options.Value.MaxFileBytes)
            throw Refused("FILE_TOO_LARGE", $"The file must be at most {options.Value.MaxFileBytes / (1024 * 1024)} MB.");
        using var buffer = new MemoryStream();
        await using (var stream = file.OpenReadStream())
            await stream.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();

        int pageCount;
        try
        {
            using var pdf = PdfFile.Open(bytes);
            pageCount = pdf.PageCount;
        }
        catch (UnusablePdfException ex)
        {
            throw Refused("UNUSABLE_FILE", ex.Message);
        }
        if (pageCount > options.Value.MaxPages)
            throw Refused("TOO_MANY_PAGES", $"The document has {pageCount} pages. The most is {options.Value.MaxPages}. Split it and add the parts.");

        var now = clock.GetUtcNow();
        var fileName = Path.GetFileName(file.FileName);
        fileName = fileName.Length > 260 ? fileName[^260..] : fileName;
        var id = Guid.NewGuid();
        var document = new HoaDocument
        {
            Id = id,
            CommunityId = communityId,
            Name = string.IsNullOrEmpty(title) ? DocumentConversionService.TitleFromFileName(fileName) ?? "Untitled document" : title,
            OriginalFileName = fileName,
            Category = chosenCategory,
            Authority = DocumentConversionService.DefaultAuthority(chosenCategory),
            Visibility = chosenVisibility,
            EffectiveDate = DateOnly.FromDateTime(now.UtcDateTime),
            FileSizeLabel = SizeLabel(bytes.LongLength),
            PageCount = pageCount,
            StorageKey = $"{StoragePrefix}{communityId}/{id}.pdf",
            ConversionStatus = DocumentConversionStatus.Pending,
            CreatedAt = now,
            CreatedByUserId = scope.UserId,
        };
        await storage.UploadAsync(document.StorageKey, bytes, "application/pdf", ct);
        db.HoaDocuments.Add(document);
        await db.SaveChangesAsync(ct);
        Log(scope.UserId, communityId, id, "Added");
        return await Readable(scope, communityId).Where(d => d.Id == id).Select(ToDto).FirstAsync(ct);
    }

    public async Task<LibraryDetailDto> PatchAsync(ClaimsPrincipal user, LibraryPatchRequest req, CancellationToken ct)
    {
        var (scope, document) = await FindAsync(user, req, ct);
        var errors = new List<CompanyErrors.FieldError>();
        var changed = new List<string>();

        if (req.Title is not null)
        {
            var title = req.Title.Trim();
            if (title.Length is 0 or > 200)
                errors.Add(new("title", "Enter a title of at most 200 characters."));
            else if (title != document.Name)
                (document.Name, _) = (title, Changed("Title"));
        }
        if (req.Category is not null)
        {
            if (!TryParse<DocumentCategory>(req.Category, out var category))
                errors.Add(new("category", "Choose a category."));
            else if (category != document.Category || document.SuggestedCategory is not null)
            {
                if (category != document.Category) Changed("Category");
                // The kind of document followed from the category, so it still does.
                if (document.Authority == DocumentConversionService.DefaultAuthority(document.Category))
                    document.Authority = DocumentConversionService.DefaultAuthority(category);
                (document.Category, document.SuggestedCategory) = (category, null);
            }
        }
        if (req.Authority is not null)
        {
            if (!TryParse<DocumentAuthority>(req.Authority, out var authority))
                errors.Add(new("authority", "Choose what kind of document this is."));
            else if (authority != document.Authority)
                (document.Authority, _) = (authority, Changed("Authority"));
        }
        if (req.EffectiveDate is { } date && date != document.EffectiveDate)
            (document.EffectiveDate, _) = (date, Changed("EffectiveDate"));
        if (req.Summary.ValueKind is JsonValueKind.String or JsonValueKind.Null)
        {
            var summary = req.Summary.GetString()?.Trim();
            summary = string.IsNullOrEmpty(summary) ? null : summary;
            if (summary?.Length > MaxSummary)
                errors.Add(new("summary", $"Use at most {MaxSummary} characters."));
            else if (summary != document.Summary)
                (document.Summary, document.SummaryIsDrafted, _) = (summary, false, Changed("Summary"));
        }
        if (req.SupersedesDocumentId.ValueKind is JsonValueKind.String or JsonValueKind.Null)
        {
            Guid? older = req.SupersedesDocumentId.ValueKind == JsonValueKind.String
                && Guid.TryParse(req.SupersedesDocumentId.GetString(), out var parsed) ? parsed : null;
            if (req.SupersedesDocumentId.ValueKind == JsonValueKind.String
                && (older is null || older == document.Id || !await Readable(scope, req.CommunityId).AnyAsync(d => d.Id == older, ct)))
                errors.Add(new("supersedesDocumentId", "Choose another document of this community."));
            else if (older != document.SupersedesDocumentId)
                (document.SupersedesDocumentId, _) = (older, Changed("Supersedes"));
        }
        if (req.Visibility is not null)
        {
            if (!TryParse<DocumentVisibility>(req.Visibility, out var visibility))
                errors.Add(new("visibility", "Choose who can see this document."));
            else
            {
                RequireOwnReach(scope, req.CommunityId, visibility);
                if (visibility != document.Visibility)
                    Changed($"Visibility:{document.Visibility}>{visibility}");
                (document.Visibility, document.SuggestedVisibility) = (visibility, null);
            }
        }
        if (errors.Count > 0)
            throw CompanyErrors.Validation([.. errors]);

        await db.SaveChangesAsync(ct);
        if (changed.Count > 0)
            Log(scope.UserId, req.CommunityId, document.Id, "Edited", string.Join(',', changed));
        return await DetailAsync(scope, req, ct);

        bool Changed(string field)
        {
            changed.Add(field);
            return true;
        }
    }

    public async Task DeleteAsync(ClaimsPrincipal user, LibraryDocumentRoute req, CancellationToken ct)
    {
        var (scope, document) = await FindAsync(user, req, ct);
        var key = document.StorageKey;
        db.HoaDocuments.Remove(document);
        await db.SaveChangesAsync(ct);
        Log(scope.UserId, req.CommunityId, document.Id, "Deleted");
        // The row is gone, so nobody can reach the file; a failed delete only leaves an orphan object.
        try
        {
            await storage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning("LibraryFileNotDeleted: Document={DocumentId} Error={ErrorType}", document.Id, ex.GetType().Name);
        }
    }

    public async Task<byte[]> FileAsync(ClaimsPrincipal user, LibraryDocumentRoute req, CancellationToken ct)
    {
        var scope = await scopes.ResolveAsync(UserId(user), ct);
        var key = await Readable(scope, req.CommunityId).Where(d => d.Id == req.DocumentId).Select(d => d.StorageKey).FirstOrDefaultAsync(ct)
                  ?? throw DocumentKnowledgeService.NotFound();
        return await storage.DownloadAsync(key, ct)
               ?? throw new DomainException("FILE_UNAVAILABLE", "This document's file is unavailable.", StatusCodes.Status404NotFound);
    }

    public async Task<PagedResponse<LibraryPageDto>> PagesAsync(ClaimsPrincipal user, LibraryPagesRequest req, CancellationToken ct)
    {
        var (limit, offset) = Paging.Normalize(req.Limit, req.Offset);
        var scope = await scopes.ResolveAsync(UserId(user), ct);
        if (!await Readable(scope, req.CommunityId).AnyAsync(d => d.Id == req.DocumentId, ct))
            throw DocumentKnowledgeService.NotFound();
        var query = db.DocumentPages.AsNoTracking().Where(p => p.DocumentId == req.DocumentId);
        var total = await query.CountAsync(ct);
        var pages = await query.OrderBy(p => p.PageNumber).Skip(offset).Take(limit)
            .Select(p => new { p.PageNumber, p.Markdown, p.Version }).ToListAsync(ct);
        return new PagedResponse<LibraryPageDto>(
            await WithEditorsAsync(req.DocumentId, pages.Select(p => (p.PageNumber, p.Markdown, p.Version)).ToList(), ct), total, limit, offset);
    }

    public async Task<LibraryPageDto> EditPageAsync(ClaimsPrincipal user, LibraryPageEditRequest req, CancellationToken ct)
    {
        var (scope, document) = await FindAsync(user, req, ct);
        var markdown = (req.Markdown ?? string.Empty).Replace("\0", string.Empty).ReplaceLineEndings("\n").TrimEnd();
        if (markdown.Length > MaxPageCharacters)
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("markdown", "This page is too long."));
        var page = await db.DocumentPages.AsNoTracking()
                       .FirstOrDefaultAsync(p => p.DocumentId == document.Id && p.PageNumber == req.PageNumber, ct)
                   ?? throw DocumentKnowledgeService.NotFound();
        if (page.Version == req.Version && page.Markdown == markdown)
            return (await WithEditorsAsync(document.Id, [(page.PageNumber, page.Markdown, page.Version)], ct))[0];

        // The version check and the history row commit together, so a lost edit is impossible. The lock keeps
        // the edit from slipping in while the document is being queued to start over.
        var saved = await AdvisoryLock.RunAsync(db, DocumentLock, document.Id, async () =>
        {
            db.ChangeTracker.Clear();
            var updated = await db.DocumentPages
                .Where(p => p.Id == page.Id && p.Version == req.Version
                            // Text that is about to be replaced can't be corrected.
                            && !db.HoaDocuments.Any(d => d.Id == p.DocumentId && p.Version < d.FirstPageVersion
                                                         && (d.ConversionStatus == DocumentConversionStatus.Pending
                                                             || d.ConversionStatus == DocumentConversionStatus.Converting)))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Markdown, markdown).SetProperty(p => p.Version, p => p.Version + 1), ct);
            if (updated == 0)
                return false;
            db.DocumentPageRevisions.Add(new DocumentPageRevision
            {
                Id = Guid.NewGuid(), DocumentId = document.Id, PageNumber = page.PageNumber, Version = req.Version,
                PreviousMarkdown = page.Markdown, EditedByUserId = scope.UserId, EditedAt = clock.GetUtcNow(),
            });
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
        if (!saved)
            throw new DomainException("PAGE_CHANGED", "Someone else changed this page after you opened it.", StatusCodes.Status409Conflict);
        Log(scope.UserId, req.CommunityId, document.Id, "PageEdited", $"Page:{page.PageNumber}");
        return (await WithEditorsAsync(document.Id, [(page.PageNumber, markdown, req.Version + 1)], ct))[0];
    }

    public async Task<LibraryDetailDto> ReviewAsync(ClaimsPrincipal user, ReviewRequest req, CancellationToken ct)
    {
        var (scope, document) = await FindAsync(user, req, ct);
        if (req.Reviewed && document.ConversionStatus != DocumentConversionStatus.Converted)
            throw new DomainException("NOT_CONVERTED", "This document can be marked reviewed once all its pages are converted.",
                StatusCodes.Status409Conflict);
        document.ReviewStatus = req.Reviewed ? DocumentReviewStatus.Reviewed : DocumentReviewStatus.Draft;
        document.ReviewedByUserId = req.Reviewed ? scope.UserId : null;
        document.ReviewedAt = req.Reviewed ? clock.GetUtcNow() : null;
        await db.SaveChangesAsync(ct);
        Log(scope.UserId, req.CommunityId, document.Id, req.Reviewed ? "Reviewed" : "Reopened");
        return await DetailAsync(scope, req, ct);
    }

    /// <summary>Queues a document that isn't converted yet, or, with StartOver, one that is.</summary>
    public async Task<LibraryDetailDto> RequestConversionAsync(ClaimsPrincipal user, ConversionRequest req, CancellationToken ct)
    {
        var scope = await scopes.ResolveAsync(UserId(user), ct);
        var changed = await AdvisoryLock.RunAsync(db, DocumentLock, req.DocumentId, async () =>
        {
            var (_, document) = await FindAsync(user, req, ct);
            var queued = document.ConversionStatus is DocumentConversionStatus.Pending or DocumentConversionStatus.Converting;
            if (queued || (!req.StartOver && document.ConversionStatus == DocumentConversionStatus.Converted))
                return false;
            if (req.StartOver)
            {
                var highest = await db.DocumentPages.Where(p => p.DocumentId == document.Id).MaxAsync(p => (int?)p.Version, ct) ?? 0;
                // Nothing is deleted here: each page keeps its text until the new text replaces it.
                document.FirstPageVersion = Math.Max(document.FirstPageVersion, highest + 1);
            }
            document.ConversionStatus = DocumentConversionStatus.Pending;
            document.ConversionError = null;
            document.ConversionAttempts = 0;
            document.ConversionRetryAt = null;
            document.ReviewStatus = DocumentReviewStatus.Draft;
            document.ReviewedByUserId = null;
            document.ReviewedAt = null;
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
        if (changed)
            Log(scope.UserId, req.CommunityId, req.DocumentId, req.StartOver ? "ConversionRestarted" : "ConversionRequested");
        return await DetailAsync(scope, req, ct);
    }

    /// <summary>404 unless the caller may see the document; used before running a conversion step.</summary>
    public async Task<LibraryDocumentDto> RequireAsync(ClaimsPrincipal user, LibraryDocumentRoute req, CancellationToken ct)
    {
        var scope = await scopes.ResolveAsync(UserId(user), ct);
        return await Readable(scope, req.CommunityId).Where(d => d.Id == req.DocumentId).Select(ToDto).FirstOrDefaultAsync(ct)
               ?? throw DocumentKnowledgeService.NotFound();
    }

    // ── Words that mean the same thing (US4) ────────────────────────────────

    public async Task<PagedResponse<WordGroupDto>> WordGroupsAsync(WordGroupListRequest req, CancellationToken ct)
    {
        var (limit, offset) = Paging.Normalize(req.Limit, req.Offset);
        var query = db.KnowledgeAliases.AsNoTracking().Where(a => a.CommunityId == req.CommunityId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).Skip(offset).Take(limit)
            .Select(a => new WordGroupDto(a.Id, a.Terms)).ToListAsync(ct);
        return new PagedResponse<WordGroupDto>(items, total, limit, offset);
    }

    public async Task<WordGroupDto> AddWordGroupAsync(ClaimsPrincipal user, WordGroupCreateRequest req, CancellationToken ct)
    {
        var terms = (req.Terms ?? [])
            .Select(t => string.Join(' ', KnowledgeQuery.Words(t ?? string.Empty)))
            .Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        if (terms.Length < 2)
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("terms", "Enter at least two different words, separated by commas."));
        if (terms.Length > 10 || terms.Any(t => t.Length > 60))
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("terms", "Use at most 10 words or short phrases of up to 60 characters."));
        if (await db.KnowledgeAliases.CountAsync(a => a.CommunityId == req.CommunityId, ct) >= MaxWordGroups)
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("terms", $"A community can have at most {MaxWordGroups} groups."));

        var group = new KnowledgeAlias
        {
            Id = Guid.NewGuid(), CommunityId = req.CommunityId, Terms = terms, CreatedByUserId = UserId(user), CreatedAt = clock.GetUtcNow(),
        };
        db.KnowledgeAliases.Add(group);
        await db.SaveChangesAsync(ct);
        return new WordGroupDto(group.Id, terms);
    }

    public Task DeleteWordGroupAsync(WordGroupRoute req, CancellationToken ct) =>
        db.KnowledgeAliases.Where(a => a.Id == req.GroupId && a.CommunityId == req.CommunityId).ExecuteDeleteAsync(ct);

    // ── Shared ──────────────────────────────────────────────────────────────

    private IQueryable<HoaDocument> Readable(DocumentScope scope, Guid communityId) =>
        scope.Filter(db.HoaDocuments.AsNoTracking()).Where(d => d.CommunityId == communityId);

    private async Task<(DocumentScope Scope, HoaDocument Document)> FindAsync(ClaimsPrincipal user, LibraryDocumentRoute req, CancellationToken ct)
    {
        var scope = await scopes.ResolveAsync(UserId(user), ct);
        var document = await scope.Filter(db.HoaDocuments)
                           .FirstOrDefaultAsync(d => d.CommunityId == req.CommunityId && d.Id == req.DocumentId, ct)
                       ?? throw DocumentKnowledgeService.NotFound();
        return (scope, document);
    }

    private static List<string> Allowed(DocumentScope scope, Guid communityId) =>
        Enum.GetValues<DocumentVisibility>().Where(v => scope.CanRead(communityId, v)).Select(v => v.ToString()).ToList();

    private static void RequireOwnReach(DocumentScope scope, Guid communityId, DocumentVisibility visibility)
    {
        if (!scope.CanRead(communityId, visibility))
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("visibility",
                "You can't choose this, because you couldn't open the document yourself."));
    }

    private static DomainException Refused(string code, string message) =>
        new(code, message, StatusCodes.Status422UnprocessableEntity);

    private static bool TryParse<T>(string? text, out T value) where T : struct, Enum =>
        Enum.TryParse(text, ignoreCase: true, out value) && Enum.IsDefined(value) && !int.TryParse(text, out _);

    private static string SizeLabel(long bytes) =>
        bytes >= 1_048_576 ? $"{bytes / 1_048_576.0:F1} MB" : $"{Math.Max(1, bytes / 1024)} KB";

    private static readonly System.Linq.Expressions.Expression<Func<HoaDocument, LibraryDocumentDto>> ToDto = d =>
        new LibraryDocumentDto(d.Id, d.ReferenceNumber, d.Name, d.Category.ToString(), d.Authority.ToString(), d.Visibility.ToString(),
            d.EffectiveDate, d.FileSizeLabel, d.PageCount, d.Pages.Count(p => p.Version >= d.FirstPageVersion),
            d.ConversionStatus.ToString(), d.ConversionError, d.ConversionRetryAt, d.ReviewStatus.ToString(), d.CreatedAt);

    private async Task<List<LibraryPageDto>> WithEditorsAsync(Guid documentId, List<(int Number, string Markdown, int Version)> pages, CancellationToken ct)
    {
        var numbers = pages.Where(p => p.Version > 1).Select(p => p.Number).ToArray();
        var edits = numbers.Length == 0 ? [] : await db.DocumentPageRevisions.AsNoTracking()
            .Where(r => r.DocumentId == documentId && numbers.Contains(r.PageNumber))
            .Select(r => new { r.PageNumber, r.Version, r.EditedAt, r.EditedByUserId }).ToListAsync(ct);
        var names = await NamesAsync(edits.Select(e => e.EditedByUserId).Distinct().ToArray(), ct);
        return pages.Select(p =>
        {
            var edit = edits.FirstOrDefault(e => e.PageNumber == p.Number && e.Version == p.Version - 1);
            return new LibraryPageDto(p.Number, p.Markdown, p.Version, edit?.EditedAt, edit is null ? null : names.GetValueOrDefault(edit.EditedByUserId));
        }).ToList();
    }

    private async Task<Dictionary<string, string>> NamesAsync(string[] userIds, CancellationToken ct) =>
        userIds.Length == 0 ? [] : await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => (u.FirstName + " " + u.LastName).Trim(), ct);

    private void Log(string userId, Guid communityId, Guid documentId, string change, string? detail = null) =>
        logger.LogInformation("LibraryChange: Actor={ActorId} Community={CommunityId} Document={DocumentId} Change={Change} Detail={Detail} At={UtcNow:o}",
            userId, communityId, documentId, change, detail, clock.GetUtcNow());
}
