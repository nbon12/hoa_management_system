using FastEndpoints;

namespace HOAManagementCompany.Features.Board.Homes;

public sealed class InviteOwnersRequest
{
    public Guid CommunityId { get; set; }

    /// <summary>The <c>next</c> of the previous answer. Left out in the first request.</summary>
    public Guid? After { get; set; }
}

/// <summary>GET /communities/{communityId}/homes/owner-invitations — how many owners would be invited, before anyone is.</summary>
public class OwnerInvitationsPreviewEndpoint(HomeService homes, ICommunityScopeResolver scope) : EndpointWithoutRequest<OwnerInvitationsPreview>
{
    public override void Configure()
    {
        Get("/communities/{communityId:guid}/homes/owner-invitations");
        Description(x => x.WithName("OwnerInvitationsPreview").WithTags("Community settings"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var communityId = Route<Guid>("communityId");
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, communityId, CommunityCapability.ManageHomes, ScopeOperation.Read, ct), ct))
            return;
        await SendOkAsync(await homes.OwnerInvitationsAsync(communityId, ct), ct);
    }
}

/// <summary>POST /communities/{communityId}/homes/owner-invitations — invites up to 50 owners (038 FR-009). Each invitation is 030's.</summary>
public class InviteOwnersEndpoint(HomeService homes, ICommunityScopeResolver scope) : Endpoint<InviteOwnersRequest, OwnerInvitationsResult>
{
    public override void Configure()
    {
        Post("/communities/{communityId}/homes/owner-invitations");
        Description(x => x.WithName("InviteOwners").WithTags("Community settings").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(InviteOwnersRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        foreach (var capability in new[] { CommunityCapability.ManageHomes, CommunityCapability.ManageResidents })
            if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, capability, ScopeOperation.Write, ct), ct))
                return;
        await SendOkAsync(await homes.InviteOwnersAsync(User, req.CommunityId, req.After, ct), ct);
    }
}
