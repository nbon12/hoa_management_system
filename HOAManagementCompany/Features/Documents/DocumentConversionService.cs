using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace HOAManagementCompany.Features.Documents;

// <!-- REPOWISE:START domain=document-knowledge -->
// Turns an uploaded PDF into searchable pages, one short step at a time (033 FR-006). Cloud Run only runs
// during a request and scales to zero, so there is no background worker: the open Documents page asks
// for the next step until the document is done, and an hourly job continues whatever was left. A step
// takes a lease, converts the first few missing pages, saves them and lets go, so work resumes where it
// stopped, two callers can't do the same pages, and a lost step costs a few pages at most.
// <!-- REPOWISE:END -->

public enum ConversionStepOutcome
{
    /// <summary>Pages were added and more remain, or a failed step will be tried again.</summary>
    Progress,

    /// <summary>The document is converted.</summary>
    Done,

    /// <summary>Gave up; the document says why.</summary>
    Failed,

    /// <summary>Another request is working on it, the deployment is at its limit, or a failed step is waiting to be retried. Ask again shortly.</summary>
    Busy,

    /// <summary>The document isn't waiting for conversion.</summary>
    NotQueued
}

public sealed class DocumentConversionService(
    IDbContextFactory<ApplicationDbContext> contexts,
    IDocumentStorage storage,
    IDocumentConverter converter,
    IOptions<DocumentKnowledgeOptions> options,
    TimeProvider clock,
    ILogger<DocumentConversionService> logger)
{
    private const string TextOnlyScan =
        "This PDF is a scan, or has scanned pages, with no text in them. Converting scans needs AI conversion, which is switched off here.";

    private const string GenericFailure = "The conversion failed several times. Try again later.";

    /// <summary>Runs one step. The work isn't tied to the caller's request, so leaving the page doesn't waste it.</summary>
    public async Task<ConversionStepOutcome> RunStepAsync(Guid documentId, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        if (!await TryLeaseAsync(db, documentId, ct))
            return await db.HoaDocuments.AnyAsync(d => d.Id == documentId
                                                       && (d.ConversionStatus == DocumentConversionStatus.Pending
                                                           || d.ConversionStatus == DocumentConversionStatus.Converting), ct)
                ? ConversionStepOutcome.Busy
                : ConversionStepOutcome.NotQueued;

        // Stop before the lease runs out, so a slow step never overlaps the next one.
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Max(10, options.Value.StepLeaseSeconds - 20)));
        try
        {
            return await ConvertNextAsync(db, documentId, time.Token);
        }
        catch (Exception ex) when (ex is ConversionFailedException or UnusablePdfException)
        {
            await FailAsync(documentId, ex.Message);
            return ConversionStepOutcome.Failed;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Someone else saved these pages after our lease ran out. Theirs stand.
            return ConversionStepOutcome.Progress;
        }
        catch (Exception ex)
        {
            // The type only: a message could quote the document.
            logger.LogWarning("DocumentConversionStepFailed: Document={DocumentId} Error={ErrorType}", documentId, ex.GetType().Name);
            return await RetryOrFailAsync(documentId);
        }
    }

    /// <summary>Continues waiting documents until none is left or <paramref name="budget"/> is spent. Returns the steps run.</summary>
    public async Task<int> RunQueueAsync(TimeSpan budget, CancellationToken ct = default)
    {
        var stopAt = clock.GetUtcNow() + budget;
        var steps = 0;
        var skip = new HashSet<Guid>();
        while (clock.GetUtcNow() < stopAt && !ct.IsCancellationRequested)
        {
            await using var db = await contexts.CreateDbContextAsync(ct);
            var now = clock.GetUtcNow();
            var next = await db.HoaDocuments
                .Where(d => (d.ConversionStatus == DocumentConversionStatus.Pending || d.ConversionStatus == DocumentConversionStatus.Converting)
                            && (d.ConversionLeaseUntil == null || d.ConversionLeaseUntil < now)
                            && (d.ConversionRetryAt == null || d.ConversionRetryAt <= now)
                            && !skip.Contains(d.Id))
                .OrderBy(d => d.CreatedAt).ThenBy(d => d.Id)
                .Select(d => (Guid?)d.Id)
                .FirstOrDefaultAsync(ct);
            if (next is not { } id)
                break;
            if (await RunStepAsync(id, ct) is ConversionStepOutcome.Busy or ConversionStepOutcome.NotQueued)
                skip.Add(id);
            else
                steps++;
        }
        return steps;
    }

    private async Task<bool> TryLeaseAsync(ApplicationDbContext db, Guid documentId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var until = now.AddSeconds(options.Value.StepLeaseSeconds);
        var limit = options.Value.MaxConcurrentConversions;
        return await db.HoaDocuments
            .Where(d => d.Id == documentId
                        && (d.ConversionStatus == DocumentConversionStatus.Pending || d.ConversionStatus == DocumentConversionStatus.Converting)
                        && (d.ConversionLeaseUntil == null || d.ConversionLeaseUntil < now)
                        && (d.ConversionRetryAt == null || d.ConversionRetryAt <= now)
                        && db.HoaDocuments.Count(o => o.ConversionLeaseUntil != null && o.ConversionLeaseUntil >= now) < limit)
            .ExecuteUpdateAsync(s => s
                .SetProperty(d => d.ConversionLeaseUntil, until)
                .SetProperty(d => d.ConversionStatus, DocumentConversionStatus.Converting), ct) == 1;
    }

    private async Task<ConversionStepOutcome> ConvertNextAsync(ApplicationDbContext db, Guid documentId, CancellationToken ct)
    {
        var document = await db.HoaDocuments.FirstAsync(d => d.Id == documentId, ct);
        var bytes = await storage.DownloadAsync(document.StorageKey, ct)
                    ?? throw new ConversionFailedException("The file is missing from storage. Delete this document and add it again.");
        using var pdf = PdfFile.Open(bytes);
        document.PageCount = pdf.PageCount;

        var done = (await db.DocumentPages.Where(p => p.DocumentId == documentId).Select(p => p.PageNumber).ToListAsync(ct)).ToHashSet();
        var missing = Enumerable.Range(1, pdf.PageCount).Where(n => !done.Contains(n)).ToList();
        var useAi = converter.IsAvailable;

        if (missing.Count > 0)
        {
            // Reading the text layer is quick, so without AI one step does the whole document.
            var numbers = useAi ? missing.Take(options.Value.PagesPerStep).ToList() : missing;
            var texts = useAi
                ? await converter.ConvertPagesAsync(pdf.Extract(numbers), numbers.Count, ct)
                : numbers.Select(pdf.Text).ToList();
            if (!useAi && texts.All(string.IsNullOrWhiteSpace))
                throw new ConversionFailedException(TextOnlyScan);

            for (var i = 0; i < numbers.Count; i++)
                db.DocumentPages.Add(new DocumentPage
                {
                    Id = Guid.NewGuid(), DocumentId = documentId, CommunityId = document.CommunityId,
                    PageNumber = numbers[i], Markdown = texts[i], Version = document.FirstPageVersion,
                });
            document.ConversionAttempts = 0;
            document.ConversionError = null;
            document.ConversionRetryAt = null;
            document.ConversionLeaseUntil = null;
            if (useAi || numbers.Count < missing.Count)
            {
                await db.SaveChangesAsync(ct);
                return ConversionStepOutcome.Progress;
            }
        }

        // Every page is in: draft the details, then the document is ready to check.
        if (useAi)
        {
            var pages = await db.DocumentPages.AsNoTracking().Where(p => p.DocumentId == documentId).OrderBy(p => p.PageNumber)
                .Select(p => new KnowledgePage(p.PageNumber, p.Markdown)).ToListAsync(ct);
            var draft = await DraftAsync(document, pages, ct);
            // The call takes a while and the review page stays editable, so look at the details as they are now.
            await db.Entry(document).ReloadAsync(CancellationToken.None);
            if (db.Entry(document).State == EntityState.Detached)
                return ConversionStepOutcome.NotQueued; // deleted meanwhile
            document.PageCount = pdf.PageCount;
            if (draft is not null)
                Apply(document, draft);
        }

        document.ConversionStatus = DocumentConversionStatus.Converted;
        document.ReviewStatus = DocumentReviewStatus.Draft;
        document.ConversionAttempts = 0;
        document.ConversionError = null;
        document.ConversionRetryAt = null;
        document.ConversionLeaseUntil = null;
        // Not the step's token: when drafting used up its time, the finished pages still count.
        await db.SaveChangesAsync(CancellationToken.None);
        logger.LogInformation("DocumentConverted: Document={DocumentId} Community={CommunityId} Pages={Pages} Ai={Ai}",
            document.Id, document.CommunityId, document.PageCount, useAi);
        return ConversionStepOutcome.Done;
    }

    /// <summary>The details are a convenience: a document whose pages all converted isn't failed for lack of them.</summary>
    private async Task<DocumentDraft?> DraftAsync(HoaDocument document, IReadOnlyList<KnowledgePage> pages, CancellationToken ct)
    {
        try
        {
            return await converter.DraftAsync(pages, ct);
        }
        catch (ConversionFailedException)
        {
            return null;
        }
        catch (Exception ex) when (document.ConversionAttempts + 1 >= options.Value.MaxStepAttempts)
        {
            logger.LogWarning("DocumentDraftSkipped: Document={DocumentId} Error={ErrorType}", document.Id, ex.GetType().Name);
            return null;
        }
    }

    /// <summary>Fills in only what nobody has set. Who can see the document is never changed by a draft.</summary>
    private static void Apply(HoaDocument document, DocumentDraft draft)
    {
        if (draft.Title is not null && document.Name == TitleFromFileName(document.OriginalFileName))
            document.Name = draft.Title;
        document.Summary ??= draft.Summary;
        if (draft.Authority is { } authority && document.Authority == DefaultAuthority(document.Category))
            document.Authority = authority;
        if (draft.EffectiveDate is { } date && document.EffectiveDate == DateOnly.FromDateTime(document.CreatedAt.UtcDateTime))
            document.EffectiveDate = date;
        document.SuggestedCategory = draft.Category == document.Category ? null : draft.Category;
        document.SuggestedVisibility = draft.Visibility == document.Visibility ? null : draft.Visibility;
    }

    /// <summary>"bylaws_2019-final.pdf" becomes "bylaws 2019 final". The add dialog suggests the same title.</summary>
    public static string? TitleFromFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return null;
        var stem = string.Join(' ', Path.GetFileNameWithoutExtension(fileName)
            .Split(['_', '-', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries));
        return stem.Length == 0 ? null : stem.Length > 200 ? stem[..200] : stem;
    }

    public static DocumentAuthority DefaultAuthority(DocumentCategory category) => category switch
    {
        DocumentCategory.Rules => DocumentAuthority.Rules,
        DocumentCategory.Budgets => DocumentAuthority.Budget,
        DocumentCategory.Contracts => DocumentAuthority.Contract,
        _ => DocumentAuthority.Other
    };

    /// <summary>2, 10, then 50 minutes, so an outage of the AI service doesn't use up every document's attempts.</summary>
    private static TimeSpan RetryDelay(int attempts) => TimeSpan.FromMinutes(2 * Math.Pow(5, Math.Min(attempts, 4) - 1));

    private async Task<ConversionStepOutcome> RetryOrFailAsync(Guid documentId)
    {
        await using var db = await contexts.CreateDbContextAsync();
        await db.HoaDocuments.Where(d => d.Id == documentId).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.ConversionAttempts, d => d.ConversionAttempts + 1));
        var attempts = await db.HoaDocuments.Where(d => d.Id == documentId).Select(d => d.ConversionAttempts).FirstOrDefaultAsync();
        if (attempts < options.Value.MaxStepAttempts)
        {
            var retryAt = clock.GetUtcNow() + RetryDelay(attempts);
            await db.HoaDocuments.Where(d => d.Id == documentId).ExecuteUpdateAsync(s => s
                .SetProperty(d => d.ConversionRetryAt, retryAt)
                .SetProperty(d => d.ConversionLeaseUntil, (DateTimeOffset?)null));
            return ConversionStepOutcome.Busy;
        }
        await FailAsync(documentId, GenericFailure);
        return ConversionStepOutcome.Failed;
    }

    private async Task FailAsync(Guid documentId, string reason)
    {
        await using var db = await contexts.CreateDbContextAsync();
        await db.HoaDocuments.Where(d => d.Id == documentId).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.ConversionStatus, DocumentConversionStatus.Failed)
            .SetProperty(d => d.ConversionError, reason)
            .SetProperty(d => d.ConversionLeaseUntil, (DateTimeOffset?)null));
        logger.LogWarning("DocumentConversionFailed: Document={DocumentId}", documentId);
    }
}
