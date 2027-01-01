using FastEndpoints;
using HOAManagementCompany.Features.Company;

namespace HOAManagementCompany.Features.Board.Homes;

// 038 US1 (specs/038-properties-and-owners/contracts/homes.md). Every route needs ManageHomes in the
// community. A home of another community gets the same 403 as a community the caller can't reach.

public sealed class HomesQuery
{
    public Guid CommunityId { get; set; }
    public string? Search { get; set; }
    public string? Filter { get; set; }
    public string? Sort { get; set; }
    public string? Dir { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

public sealed class HomeRoute
{
    public Guid CommunityId { get; set; }
    public Guid HomeId { get; set; }
}

/// <summary>The body of POST and PATCH. <see cref="HomeId"/> is empty when adding.</summary>
public sealed record HomeRequest : HomeFields
{
    public Guid CommunityId { get; init; }
    public Guid HomeId { get; init; }
}

/// <summary>GET /communities/{communityId}/homes — one page of homes, with counts for the filters (default 25, at most 100).</summary>
public class HomesListEndpoint(HomeService homes, ICommunityScopeResolver scope, TimeProvider clock, ILogger<HomesListEndpoint> logger)
    : Endpoint<HomesQuery, HomesResponse>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/homes");
        Description(x => x.WithName("CommunityHomes").WithTags("Community settings"));
    }

    public override async Task HandleAsync(HomesQuery req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageHomes, ScopeOperation.Read, ct), ct))
            return;
        var canWrite = await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageHomes, ScopeOperation.Write, ct) == ScopeDecision.Allowed;
        var page = await homes.ListAsync(req, canWrite, ct);
        CompanyLog.AssociationDataAccess(logger, HomeService.Actor(User), req.CommunityId, "communities/homes", clock.GetUtcNow());
        await SendOkAsync(page, ct);
    }
}

/// <summary>GET /communities/{communityId}/homes/{homeId}</summary>
public class HomeDetailEndpoint(HomeService homes, ICommunityScopeResolver scope, TimeProvider clock, ILogger<HomeDetailEndpoint> logger)
    : Endpoint<HomeRoute, HomeDetailDto>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/homes/{homeId}");
        Description(x => x.WithName("CommunityHome").WithTags("Community settings"));
    }

    public override async Task HandleAsync(HomeRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageHomes, ScopeOperation.Read, ct), ct))
            return;
        if (await homes.DetailAsync(User, req.CommunityId, req.HomeId, ct) is not { } home)
        {
            await BoardHttp.ForbiddenAsync(HttpContext, ct);
            return;
        }
        CompanyLog.AssociationDataAccess(logger, HomeService.Actor(User), req.CommunityId, "communities/homes/home", clock.GetUtcNow());
        await SendOkAsync(home, ct);
    }
}

/// <summary>POST /communities/{communityId}/homes — add one home with its owner.</summary>
public class HomeAddEndpoint(HomeService homes, ICommunityScopeResolver scope) : Endpoint<HomeRequest, HomeDto>
{
    public override void Configure()
    {
        Post("/communities/{communityId}/homes");
        Description(x => x.WithName("AddHome").WithTags("Community settings").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(HomeRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageHomes, ScopeOperation.Write, ct), ct))
            return;
        await SendAsync(await homes.AddAsync(User, req.CommunityId, req, ct), StatusCodes.Status201Created, ct);
    }
}

/// <summary>PATCH /communities/{communityId}/homes/{homeId} — changes only the fields that were sent.</summary>
public class HomeEditEndpoint(HomeService homes, ICommunityScopeResolver scope) : Endpoint<HomeRequest, HomeDto>
{
    public override void Configure()
    {
        Patch("/communities/{communityId}/homes/{homeId}");
        Description(x => x.WithName("EditHome").WithTags("Community settings").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(HomeRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageHomes, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await homes.EditAsync(User, req.CommunityId, req.HomeId, req, ct), ct);
    }
}

/// <summary>POST …/homes/{homeId}/retire — ends its dues, autopay and open invitations; its history stays (FR-010). Repeating it changes nothing.</summary>
public class HomeRetireEndpoint(HomeService homes, ICommunityScopeResolver scope, Payments.Alerts.OutboxDispatcher dispatcher)
    : EndpointWithoutRequest<HomeDto>
{
    public override void Configure()
    {
        Post("/communities/{communityId:guid}/homes/{homeId:guid}/retire");
        Description(x => x.WithName("RetireHome").WithTags("Community settings").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var communityId = Route<Guid>("communityId");
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, communityId, CommunityCapability.ManageHomes, ScopeOperation.Write, ct), ct))
            return;
        var home = await homes.RetireAsync(User, communityId, Route<Guid>("homeId"), ct);
        // The emails were committed with the change; send them now (the reconcile sweep is the backstop).
        await dispatcher.DispatchPendingAsync(ct);
        await SendOkAsync(home, ct);
    }
}

/// <summary>POST …/homes/{homeId}/restore — brings a retired home back. Repeating it changes nothing.</summary>
public class HomeRestoreEndpoint(HomeService homes, ICommunityScopeResolver scope) : EndpointWithoutRequest<HomeDto>
{
    public override void Configure()
    {
        Post("/communities/{communityId:guid}/homes/{homeId:guid}/restore");
        Description(x => x.WithName("RestoreHome").WithTags("Community settings").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var communityId = Route<Guid>("communityId");
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, communityId, CommunityCapability.ManageHomes, ScopeOperation.Write, ct), ct))
            return;
        await SendOkAsync(await homes.RestoreAsync(User, communityId, Route<Guid>("homeId"), ct), ct);
    }
}
