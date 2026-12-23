using FastEndpoints;

namespace HOAManagementCompany.Features.Board.Responsibilities;

// 036: the "Who's responsible" page. Each endpoint checks the community through ICommunityScopeResolver;
// ResponsibilityService then limits every query to the rows and documents the caller may read.

/// <summary>GET /communities/{communityId}/responsibilities</summary>
public class ResponsibilityListEndpoint(ResponsibilityService service, ICommunityScopeResolver scope)
    : Endpoint<ResponsibilityListRequest, ResponsibilityListResponse>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/responsibilities");
        Description(x => x.WithName("ResponsibilityList").WithTags("Responsibilities"));
    }

    public override async Task HandleAsync(ResponsibilityListRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewDocuments, ScopeOperation.Read, ct), ct))
            return;
        await SendOkAsync(await service.ListAsync(User, req, ct), ct);
    }
}

/// <summary>GET …/responsibilities/documents — what a row may cite: this community's documents and its master's.</summary>
public class CitableDocumentsEndpoint(ResponsibilityService service, ICommunityScopeResolver scope)
    : Endpoint<CitableDocumentsRequest, CitableDocumentsResponse>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/responsibilities/documents");
        Description(x => x.WithName("ResponsibilityDocuments").WithTags("Responsibilities"));
    }

    public override async Task HandleAsync(CitableDocumentsRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewDocuments, ScopeOperation.Read, ct), ct))
            return;
        await SendOkAsync(await service.CitableAsync(User, req, ct), ct);
    }
}

/// <summary>POST …/responsibilities — add a row for a board member to check.</summary>
public class ResponsibilityCreateEndpoint(ResponsibilityService service, ICommunityScopeResolver scope)
    : Endpoint<ResponsibilitySaveRequest, ResponsibilityDto>
{
    public override void Configure()
    {
        Post("/communities/{communityId}/responsibilities");
        Description(x => x.WithName("ResponsibilityCreate").WithTags("Responsibilities").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(ResponsibilitySaveRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await SendAsync(await service.CreateAsync(User, req, ct), StatusCodes.Status201Created, ct);
    }
}

/// <summary>PUT …/responsibilities/{itemId} — change a row. One that is in use takes a board member.</summary>
public class ResponsibilityUpdateEndpoint(ResponsibilityService service, ICommunityScopeResolver scope)
    : Endpoint<ResponsibilitySaveRequest, ResponsibilityDto>
{
    public override void Configure()
    {
        Put("/communities/{communityId}/responsibilities/{itemId}");
        Description(x => x.WithName("ResponsibilityUpdate").WithTags("Responsibilities").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(ResponsibilitySaveRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await service.UpdateAsync(User, req, ct), ct);
    }
}

/// <summary>POST …/responsibilities/{itemId}/decision — accept or reject. Board members only.</summary>
public class ResponsibilityDecisionEndpoint(ResponsibilityService service, ICommunityScopeResolver scope)
    : Endpoint<ResponsibilityDecisionRequest, ResponsibilityDto>
{
    public override void Configure()
    {
        Post("/communities/{communityId}/responsibilities/{itemId}/decision");
        Description(x => x.WithName("ResponsibilityDecision").WithTags("Responsibilities").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(ResponsibilityDecisionRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ConfirmResponsibilities, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await service.DecideAsync(User, req, ct), ct);
    }
}

/// <summary>POST …/responsibilities/drafts — have the AI propose rows from one document.</summary>
public class ResponsibilityDraftEndpoint(ResponsibilityService service, ICommunityScopeResolver scope)
    : Endpoint<ResponsibilityDraftRequest, ResponsibilityDraftResponse>
{
    public override void Configure()
    {
        Post("/communities/{communityId}/responsibilities/drafts");
        Description(x => x.WithName("ResponsibilityDraft").WithTags("Responsibilities").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(ResponsibilityDraftRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDocuments, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await service.DraftAsync(User, req, ct), ct);
    }
}
