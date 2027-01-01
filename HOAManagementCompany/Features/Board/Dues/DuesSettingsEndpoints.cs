using FastEndpoints;

namespace HOAManagementCompany.Features.Board.Dues;

/// <summary>GET /communities/{communityId}/dues — the late fee rule and the monthly total (specs/039-assessments-and-charges/contracts/dues.md).</summary>
public class DuesSettingsGetEndpoint(DuesSettingsService dues, ICommunityScopeResolver scope) : EndpointWithoutRequest<DuesSettingsDto>
{
    public override void Configure()
    {
        Get("/communities/{communityId:guid}/dues");
        Description(x => x.WithName("DuesSettings").WithTags("Community settings"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var communityId = Route<Guid>("communityId");
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, communityId, CommunityCapability.ManageDues, ScopeOperation.Read, ct), ct))
            return;
        await SendOkAsync(await dues.GetAsync(User, communityId, ct), ct);
    }
}

/// <summary>PUT /communities/{communityId}/dues — turns the late fee on, changes it or turns it off.</summary>
public class DuesSettingsPutEndpoint(DuesSettingsService dues, ICommunityScopeResolver scope) : Endpoint<LateFeeRequest, DuesSettingsDto>
{
    public override void Configure()
    {
        Put("/communities/{communityId}/dues");
        Description(x => x.WithName("SaveDuesSettings").WithTags("Community settings").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(LateFeeRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ManageDues, ScopeOperation.Write, ct), ct))
            return;
        await dues.SaveAsync(User, req, ct);
        await SendOkAsync(await dues.GetAsync(User, req.CommunityId, ct), ct);
    }
}
