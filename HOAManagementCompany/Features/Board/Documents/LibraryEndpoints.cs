using FastEndpoints;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Infrastructure.Configuration;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Board.Documents;

// 033 US2–US4: managing a community's documents. Every endpoint checks the community through
// ICommunityScopeResolver.DecideAsync, then LibraryService limits the query to what the caller may read.

/// <summary>GET /communities/{communityId}/library — the Documents page.</summary>
public class LibraryListEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<LibraryListRequest, LibraryListResponse>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/library");
        Description(x => x.WithName("LibraryList").WithTags("Documents"));
    }

    public override async Task HandleAsync(LibraryListRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewDocuments, ScopeOperation.Read, ct), ct))
            return;
        await SendOkAsync(await library.ListAsync(User, req, ct), ct);
    }
}

/// <summary>POST /communities/{communityId}/library — multipart: file, category, and optionally title and visibility.</summary>
public class LibraryUploadEndpoint(LibraryService library, ICommunityScopeResolver scope, IOptions<DocumentKnowledgeOptions> options)
    : EndpointWithoutRequest<LibraryDocumentDto>
{
    private const long MultipartOverheadBytes = 1024 * 1024;

    public override void Configure()
    {
        Post("/communities/{communityId:guid}/library");
        AllowFileUploads(dontAutoBindFormData: true);
        Description(x => x.WithName("LibraryUpload").WithTags("Documents").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var communityId = Route<Guid>("communityId");
        // Decided before the body is read, so an unauthorized upload costs nothing.
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, communityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;

        var size = HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (size is { IsReadOnly: false })
            size.MaxRequestBodySize = options.Value.MaxFileBytes + MultipartOverheadBytes;
        if (!HttpContext.Request.HasFormContentType)
            throw CompanyErrors.Validation(new CompanyErrors.FieldError("file", "Choose a PDF file."));
        IFormCollection form;
        try
        {
            form = await HttpContext.Request.ReadFormAsync(ct);
        }
        catch (Exception ex) when (ex is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } or InvalidDataException)
        {
            throw new DomainException("FILE_TOO_LARGE", $"The file must be at most {options.Value.MaxFileBytes / (1024 * 1024)} MB.",
                StatusCodes.Status422UnprocessableEntity);
        }
        var file = form.Files.GetFile("file")
                   ?? throw CompanyErrors.Validation(new CompanyErrors.FieldError("file", "Choose a PDF file."));
        var created = await library.UploadAsync(User, communityId, file, form["title"], form["category"], form["visibility"], ct);
        await SendAsync(created, StatusCodes.Status201Created, ct);
    }
}

/// <summary>GET …/library/{documentId} — the review screen's details.</summary>
public class LibraryDetailEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<LibraryDocumentRoute, LibraryDetailDto>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/library/{documentId}");
        Description(x => x.WithName("LibraryDetail").WithTags("Documents"));
    }

    public override async Task HandleAsync(LibraryDocumentRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewDocuments, ScopeOperation.Read, ct), ct))
            return;
        await SendOkAsync(await library.DetailAsync(User, req, ct), ct);
    }
}

/// <summary>PATCH …/library/{documentId} — title, category, authority, effective date, visibility, summary, replaces.</summary>
public class LibraryPatchEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<LibraryPatchRequest, LibraryDetailDto>
{
    public override void Configure()
    {
        Patch("/communities/{communityId}/library/{documentId}");
        Description(x => x.WithName("LibraryPatch").WithTags("Documents").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(LibraryPatchRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await library.PatchAsync(User, req, ct), ct);
    }
}

/// <summary>DELETE …/library/{documentId} — the document, its pages, its history and its file.</summary>
public class LibraryDeleteEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<LibraryDocumentRoute>
{
    public override void Configure()
    {
        Delete("/communities/{communityId}/library/{documentId}");
        Description(x => x.WithName("LibraryDelete").WithTags("Documents").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(LibraryDocumentRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await library.DeleteAsync(User, req, ct);
        await SendNoContentAsync(ct);
    }
}

/// <summary>GET …/library/{documentId}/file — the PDF itself, for the page preview.</summary>
public class LibraryFileEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<LibraryDocumentRoute>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/library/{documentId}/file");
        Description(x => x.WithName("LibraryFile").WithTags("Documents"));
    }

    public override async Task HandleAsync(LibraryDocumentRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewDocuments, ScopeOperation.Read, ct), ct))
            return;
        await SendBytesAsync(await library.FileAsync(User, req, ct), contentType: "application/pdf", cancellation: ct);
    }
}

/// <summary>GET …/library/{documentId}/pages — converted pages in order.</summary>
public class LibraryPagesEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<LibraryPagesRequest, PagedResponse<LibraryPageDto>>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/library/{documentId}/pages");
        Description(x => x.WithName("LibraryPages").WithTags("Documents"));
    }

    public override async Task HandleAsync(LibraryPagesRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewDocuments, ScopeOperation.Read, ct), ct))
            return;
        await SendOkAsync(await library.PagesAsync(User, req, ct), ct);
    }
}

/// <summary>PUT …/library/{documentId}/pages/{pageNumber} — a human correction; 409 PAGE_CHANGED on a stale version.</summary>
public class LibraryPageEditEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<LibraryPageEditRequest, LibraryPageDto>
{
    public override void Configure()
    {
        Put("/communities/{communityId}/library/{documentId}/pages/{pageNumber}");
        Description(x => x.WithName("LibraryPageEdit").WithTags("Documents").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(LibraryPageEditRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await library.EditPageAsync(User, req, ct), ct);
    }
}

/// <summary>PUT …/library/{documentId}/review — mark Reviewed, or reopen as Draft.</summary>
public class LibraryReviewEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<ReviewRequest, LibraryDetailDto>
{
    public override void Configure()
    {
        Put("/communities/{communityId}/library/{documentId}/review");
        Description(x => x.WithName("LibraryReview").WithTags("Documents").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(ReviewRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await library.ReviewAsync(User, req, ct), ct);
    }
}

/// <summary>POST …/library/{documentId}/conversion — queue the document, or start it over.</summary>
public class LibraryConversionEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<ConversionRequest, LibraryDetailDto>
{
    public override void Configure()
    {
        Post("/communities/{communityId}/library/{documentId}/conversion");
        Description(x => x.WithName("LibraryConversion").WithTags("Documents").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(ConversionRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await library.RequestConversionAsync(User, req, ct), ct);
    }
}

/// <summary>POST …/library/{documentId}/conversion/steps — do the next few pages. The open page calls this until Done.</summary>
public class LibraryConversionStepEndpoint(LibraryService library, DocumentConversionService conversion, ICommunityScopeResolver scope)
    : EndpointWithoutRequest<ConversionStepResponse>
{
    public override void Configure()
    {
        Post("/communities/{communityId:guid}/library/{documentId:guid}/conversion/steps");
        Description(x => x.WithName("LibraryConversionStep").WithTags("Documents").RequireRateLimiting("conversion-steps"));
    }

    // The call has no body, so the ids come from the route.
    public override async Task HandleAsync(CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var req = new LibraryDocumentRoute { CommunityId = Route<Guid>("communityId"), DocumentId = Route<Guid>("documentId") };
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await library.RequireAsync(User, req, ct);
        var outcome = await conversion.RunStepAsync(req.DocumentId, ct);
        await SendOkAsync(new ConversionStepResponse(outcome.ToString(), await library.RequireAsync(User, req, ct)), ct);
    }
}

/// <summary>GET …/library-words — the community's word groups.</summary>
public class WordGroupListEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<WordGroupListRequest, PagedResponse<WordGroupDto>>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/library-words");
        Description(x => x.WithName("LibraryWords").WithTags("Documents"));
    }

    public override async Task HandleAsync(WordGroupListRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewDocuments, ScopeOperation.Read, ct), ct))
            return;
        await SendOkAsync(await library.WordGroupsAsync(req, ct), ct);
    }
}

/// <summary>POST …/library-words — add a group of words that mean the same thing.</summary>
public class WordGroupCreateEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<WordGroupCreateRequest, WordGroupDto>
{
    public override void Configure()
    {
        Post("/communities/{communityId}/library-words");
        Description(x => x.WithName("LibraryWordsAdd").WithTags("Documents").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(WordGroupCreateRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await SendAsync(await library.AddWordGroupAsync(User, req, ct), StatusCodes.Status201Created, ct);
    }
}

/// <summary>DELETE …/library-words/{groupId}.</summary>
public class WordGroupDeleteEndpoint(LibraryService library, ICommunityScopeResolver scope) : Endpoint<WordGroupRoute>
{
    public override void Configure()
    {
        Delete("/communities/{communityId}/library-words/{groupId}");
        Description(x => x.WithName("LibraryWordsDelete").WithTags("Documents").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(WordGroupRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await library.DeleteWordGroupAsync(req, ct);
        await SendNoContentAsync(ct);
    }
}
