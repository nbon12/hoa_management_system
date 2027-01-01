using FastEndpoints;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Violations;

// 041 US1, US3 (specs/041-violations-management/contracts/violations.md). Reading needs ViewViolations, changing
// ManageViolations. A violation of another community gets the same 403 as a community the caller can't reach.

internal static class ViolationHttp
{
    public const string Base = "/communities/{communityId}/violations";
    public const string Tag = "Violations";

    /// <summary>Refuses an id that isn't a violation of this community.</summary>
    public static async Task RequireAsync(ApplicationDbContext db, ViolationRoute route, CancellationToken ct)
    {
        if (!await db.Violations.AnyAsync(v => v.Id == route.ViolationId && v.CommunityId == route.CommunityId, ct))
            throw CompanyErrors.Forbidden();
    }
}

/// <summary>GET /communities/{communityId}/violations — one page, with counts for the filters.</summary>
public class ViolationsListEndpoint(ViolationQueries queries, ICommunityScopeResolver scope, TimeProvider clock, ILogger<ViolationsListEndpoint> logger)
    : Endpoint<ViolationsQuery, ViolationsResponse>
{
    public override void Configure()
    {
        Get(ViolationHttp.Base);
        Description(x => x.WithName("CommunityViolations").WithTags(ViolationHttp.Tag));
    }

    public override async Task HandleAsync(ViolationsQuery req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewViolations, ScopeOperation.Read, ct), ct))
            return;
        var canManage = await scope.CanAccessAsync(User, req.CommunityId, CommunityCapability.ManageViolations, ct);
        var page = await queries.ListAsync(req, canManage, ct);
        CompanyLog.AssociationDataAccess(logger, HomeService.Actor(User), req.CommunityId, "communities/violations", clock.GetUtcNow());
        await SendOkAsync(page, ct);
    }
}

public class ViolationDetailEndpoint(ApplicationDbContext db, ViolationQueries queries, ICommunityScopeResolver scope, TimeProvider clock,
    ILogger<ViolationDetailEndpoint> logger) : Endpoint<ViolationRoute, ViolationDetailDto>
{
    public override void Configure()
    {
        Get(ViolationHttp.Base + "/{violationId}");
        Description(x => x.WithName("CommunityViolation").WithTags(ViolationHttp.Tag));
    }

    public override async Task HandleAsync(ViolationRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewViolations, ScopeOperation.Read, ct), ct))
            return;
        await ViolationHttp.RequireAsync(db, req, ct);
        var canManage = await scope.CanAccessAsync(User, req.CommunityId, CommunityCapability.ManageViolations, ct);
        CompanyLog.AssociationDataAccess(logger, HomeService.Actor(User), req.CommunityId, $"violation:{req.ViolationId}", clock.GetUtcNow());
        await SendOkAsync(await queries.DetailAsync(req.ViolationId, forStaff: true, canManage, ct), ct);
    }
}

/// <summary>POST /communities/{communityId}/violations — form data, with up to ten files named <c>photos</c>.</summary>
public class ViolationRecordEndpoint(ViolationService violations, ViolationQueries queries, ICommunityScopeResolver scope)
    : Endpoint<ViolationRoute, ViolationDetailDto>
{
    public override void Configure()
    {
        Post(ViolationHttp.Base);
        AllowFileUploads(dontAutoBindFormData: true);
        Description(x => x.WithName("RecordViolation").WithTags(ViolationHttp.Tag).RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(ViolationRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageViolations, ScopeOperation.Write, ct), ct))
            return;
        var form = await ViolationPhotoStore.ReadFormAsync(HttpContext, ct);
        var input = new ViolationInput(Guid.TryParse(form["id"], out var id) ? id : Guid.Empty, Guid.TryParse(form["homeId"], out var home) ? home : null,
            form["category"], form["title"], form["ruleCited"], form["description"], form["fixBy"]);
        var recorded = await violations.RecordAsync(User, req.CommunityId, input, form, ct);
        await SendAsync(await queries.DetailAsync(recorded, forStaff: true, canManage: true, ct), StatusCodes.Status201Created, ct);
    }
}

/// <summary>GET …/{violationId}/photos/{photoId} — the image itself, never a storage link (FR-006).</summary>
public class ViolationPhotoEndpoint(ApplicationDbContext db, ViolationPhotoStore photos, ICommunityScopeResolver scope, TimeProvider clock) : Endpoint<ViolationRoute>
{
    public override void Configure()
    {
        Get(ViolationHttp.Base + "/{violationId}/photos/{photoId}");
        Description(x => x.WithName("CommunityViolationPhoto").WithTags(ViolationHttp.Tag));
    }

    public override async Task HandleAsync(ViolationRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewViolations, ScopeOperation.Read, ct), ct))
            return;
        await ViolationHttp.RequireAsync(db, req, ct);
        await photos.SendAsync(HttpContext, HomeService.Actor(User), req.ViolationId, req.PhotoId, clock.GetUtcNow(), CompanyErrors.Forbidden, ct);
    }
}

/// <summary>POST …/{violationId}/messages — write to the owner (US3).</summary>
public class ViolationMessageEndpoint(ViolationService violations, ViolationQueries queries, ICommunityScopeResolver scope)
    : Endpoint<ViolationMessageInput, ViolationDetailDto>
{
    public override void Configure()
    {
        Post(ViolationHttp.Base + "/{violationId}/messages");
        Description(x => x.WithName("SendViolationMessage").WithTags(ViolationHttp.Tag).RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(ViolationMessageInput req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageViolations, ScopeOperation.Write, ct), ct))
            return;
        await violations.MessageAsync(User, req, ct);
        await SendOkAsync(await queries.DetailAsync(req.ViolationId, forStaff: true, canManage: true, ct), ct);
    }
}

/// <summary>POST …/{violationId}/fix-by — change the date (US3).</summary>
public class ViolationFixByEndpoint(ViolationService violations, ViolationQueries queries, ICommunityScopeResolver scope)
    : Endpoint<FixByInput, ViolationDetailDto>
{
    public override void Configure()
    {
        Post(ViolationHttp.Base + "/{violationId}/fix-by");
        Description(x => x.WithName("ChangeViolationFixBy").WithTags(ViolationHttp.Tag).RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(FixByInput req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageViolations, ScopeOperation.Write, ct), ct))
            return;
        await violations.ChangeFixByAsync(User, req, ct);
        await SendOkAsync(await queries.DetailAsync(req.ViolationId, forStaff: true, canManage: true, ct), ct);
    }
}

/// <summary>POST …/{violationId}/close — close it (US3).</summary>
public class ViolationCloseEndpoint(ViolationService violations, ViolationQueries queries, ICommunityScopeResolver scope)
    : Endpoint<CloseInput, ViolationDetailDto>
{
    public override void Configure()
    {
        Post(ViolationHttp.Base + "/{violationId}/close");
        Description(x => x.WithName("CloseViolation").WithTags(ViolationHttp.Tag).RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(CloseInput req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageViolations, ScopeOperation.Write, ct), ct))
            return;
        await violations.CloseAsync(User, req, ct);
        await SendOkAsync(await queries.DetailAsync(req.ViolationId, forStaff: true, canManage: true, ct), ct);
    }
}

/// <summary>POST …/{violationId}/reopen — open it again (US3).</summary>
public class ViolationReopenEndpoint(ViolationService violations, ViolationQueries queries, ICommunityScopeResolver scope)
    : Endpoint<ReopenInput, ViolationDetailDto>
{
    public override void Configure()
    {
        Post(ViolationHttp.Base + "/{violationId}/reopen");
        Description(x => x.WithName("ReopenViolation").WithTags(ViolationHttp.Tag).RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(ReopenInput req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageViolations, ScopeOperation.Write, ct), ct))
            return;
        await violations.ReopenAsync(User, req, ct);
        await SendOkAsync(await queries.DetailAsync(req.ViolationId, forStaff: true, canManage: true, ct), ct);
    }
}
