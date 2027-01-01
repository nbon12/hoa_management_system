using FastEndpoints;
using HOAManagementCompany.Features.Board;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Board.Violations;
using HOAManagementCompany.Features.Residents;

namespace HOAManagementCompany.Features.Community.Violations;

// 041 US2 (specs/041-violations-management/contracts/violations.md): one violation, as a resident of its home. An
// email can be about a home that isn't the selected one, so the check is on the violation's own home.

public sealed class ResidentViolationRoute
{
    public Guid ViolationId { get; set; }
    public Guid PhotoId { get; set; }
}

public class MyViolationEndpoint(ResidentAccess access, ViolationQueries queries) : Endpoint<ResidentViolationRoute, ViolationDetailDto>
{
    public override void Configure()
    {
        Get("/community/violations/{violationId}");
        Description(x => x.WithName("GetViolation").WithTags("Community"));
    }

    public override async Task HandleAsync(ResidentViolationRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        await access.RequireForViolationAsync(User, req.ViolationId, ResidentOperation.Read, ct);
        await SendOkAsync(await queries.DetailAsync(req.ViolationId, forStaff: false, canManage: false, ct), ct);
    }
}

public class MyViolationPhotoEndpoint(ResidentAccess access, ViolationPhotoStore photos, TimeProvider clock) : Endpoint<ResidentViolationRoute>
{
    public override void Configure()
    {
        Get("/community/violations/{violationId}/photos/{photoId}");
        Description(x => x.WithName("GetViolationPhoto").WithTags("Community"));
    }

    public override async Task HandleAsync(ResidentViolationRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        await access.RequireForViolationAsync(User, req.ViolationId, ResidentOperation.Read, ct);
        await photos.SendAsync(HttpContext, HomeService.Actor(User), req.ViolationId, req.PhotoId, clock.GetUtcNow(), ResidentAccess.ViolationDenied, ct);
    }
}

/// <summary>POST /community/violations/{violationId}/replies — form data, with up to five files named <c>photos</c> (US2).</summary>
public class MyViolationReplyEndpoint(ResidentAccess access, ViolationService violations, ViolationQueries queries) : Endpoint<ResidentViolationRoute, ViolationDetailDto>
{
    public override void Configure()
    {
        Post("/community/violations/{violationId}/replies");
        AllowFileUploads(dontAutoBindFormData: true);
        Description(x => x.WithName("ReplyToViolation").WithTags("Community").RequireRateLimiting("resident-writes"));
    }

    public override async Task HandleAsync(ResidentViolationRoute req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var home = await access.RequireForViolationAsync(User, req.ViolationId, ResidentOperation.Write, ct);
        var form = await ViolationPhotoStore.ReadFormAsync(HttpContext, ct);
        await violations.ReplyAsync(home, req.ViolationId, Guid.TryParse(form["id"], out var id) ? id : Guid.Empty, form["message"],
            bool.TryParse(form["fixed"], out var isFixed) && isFixed, form, ct);
        await SendAsync(await queries.DetailAsync(req.ViolationId, forStaff: false, canManage: false, ct), StatusCodes.Status201Created, ct);
    }
}
