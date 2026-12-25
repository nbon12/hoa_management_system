using System.Security.Cryptography;
using System.Text;
using FastEndpoints;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board;
using HOAManagementCompany.Features.Board.Documents;
using HOAManagementCompany.Features.Payments;
using HOAManagementCompany.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Documents;

public sealed class DocumentSearchRequest
{
    public string? Q { get; set; }
    public string? Community { get; set; }
    public string? Category { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

public sealed record DocumentSearchResponse(IReadOnlyList<KnowledgeHit> Items, int Total, int Limit, int Offset);

/// <summary>
/// POST /documents/search — search inside every document the caller may read (033 US1). A POST, because the
/// words would otherwise be in the address, which browser traces and proxies record (FR-008). Self-scoped:
/// DocumentScopeResolver decides from the caller alone, so there is no community to authorize first.
/// </summary>
public class DocumentSearchEndpoint(DocumentKnowledgeService knowledge) : Endpoint<DocumentSearchRequest, DocumentSearchResponse>
{
    public override void Configure()
    {
        Post("/documents/search");
        Description(x => x.WithName("DocumentSearch").WithTags("Documents").RequireRateLimiting("document-reads"));
    }

    public override async Task HandleAsync(DocumentSearchRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var limit = Math.Clamp(req.Limit ?? DocumentKnowledgeService.DefaultSearchLimit, 1, DocumentKnowledgeService.MaxSearchLimit);
        var offset = Math.Max(0, req.Offset ?? 0);
        DocumentCategory? category = Enum.TryParse<DocumentCategory>(req.Category, true, out var parsed) && Enum.IsDefined(parsed) ? parsed : null;
        var result = await knowledge.SearchAsync(LibraryService.UserId(User), KnowledgeClient.Portal, req.Q, req.Community, category, limit, offset, ct);
        await SendOkAsync(new DocumentSearchResponse(result.Items, result.Total, limit, offset), ct);
    }
}

public sealed class DocumentLinkRequest
{
    public string Reference { get; set; } = string.Empty;
}

public sealed record DocumentLinkResponse(string Url, DateTimeOffset ExpiresAt);

/// <summary>GET /documents/{reference}/link — a five-minute link to the PDF of a document the caller may read. Citations open it at a page.</summary>
public class DocumentLinkEndpoint(DocumentKnowledgeService knowledge, IDocumentStorage storage, TimeProvider clock)
    : Endpoint<DocumentLinkRequest, DocumentLinkResponse>
{
    public override void Configure()
    {
        Get("/documents/{reference}/link");
        Description(x => x.WithName("DocumentLink").WithTags("Documents").RequireRateLimiting("document-reads"));
    }

    public override async Task HandleAsync(DocumentLinkRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var key = await knowledge.FindStorageKeyAsync(LibraryService.UserId(User), KnowledgeClient.Portal, req.Reference, ct)
                  ?? throw DocumentKnowledgeService.NotFound();
        await SendOkAsync(new DocumentLinkResponse(await storage.GetPreSignedUrlAsync(key, ct), clock.GetUtcNow().AddMinutes(5)), ct);
    }
}

public sealed record ConversionJobResult(int Steps);

/// <summary>
/// POST /documents/jobs/convert — hourly Cloud Scheduler call that continues documents nobody is watching
/// (033 US2-S9). Authenticated by the shared X-Scheduler-Secret header. Safe to repeat.
/// </summary>
public class DocumentConversionJobEndpoint(DocumentConversionService conversion, IOptions<JobsOptions> jobs)
    : EndpointWithoutRequest<ConversionJobResult>
{
    /// <summary>Cloud Run ends a request after 300 seconds, so no step starts late and none runs past the deadline.</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(270);

    public override void Configure()
    {
        Post("/documents/jobs/convert");
        AllowAnonymous();
        // 019-C: a scheduler-secret system path — never in the global default limiter.
        Description(x => x.WithName("RunDocumentConversion").WithTags("Documents").DisableRateLimiting());
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var expected = jobs.Value.SchedulerSharedSecret;
        var provided = HttpContext.Request.Headers["X-Scheduler-Secret"].FirstOrDefault();
        if (string.IsNullOrEmpty(expected) || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided ?? string.Empty)))
        {
            await SendUnauthorizedAsync(ct);
            return;
        }

        var steps = await conversion.RunQueueAsync(Budget, Deadline, ct);
        Logger.LogInformation("audit documents.jobs.convert steps {Steps}", steps);
        await SendOkAsync(new ConversionJobResult(steps), ct);
    }
}
