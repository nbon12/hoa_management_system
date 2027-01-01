using System.Security.Claims;
using FastEndpoints;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Home;

public sealed class OverviewRequest
{
    public Guid CommunityId { get; set; }
}

/// <param name="Homes">Homes that aren't retired.</param>
public sealed record OverviewDto(
    Guid Id, string CommunityName, string? LegalName, string? County, DateOnly? FormationDate, DateOnly? ManagementStartDate,
    string? Description, string Status, int Homes, int RetiredHomes);

/// <summary>GET /communities/{communityId}/overview: what the community is, for everyone who serves in it (044 US3).</summary>
public class OverviewEndpoint(ApplicationDbContext db, ICommunityScopeResolver scope, CommunityFigures figures, ILogger<OverviewEndpoint> logger)
    : Endpoint<OverviewRequest, OverviewDto>
{
    public override void Configure()
    {
        Get("/communities/{communityId}/overview");
        Description(x => x.WithName("CommunityOverview").WithTags("Board"));
    }

    public override async Task HandleAsync(OverviewRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        if (await BoardHttp.SendDecisionAsync(HttpContext,
                await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewAssociationData, ScopeOperation.Read, ct), ct))
            return;

        logger.LogInformation("BoardAssociationDataAccess: Actor={ActorId} Community={CommunityId} Resource={Resource} At={UtcNow:o}",
            User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value, req.CommunityId, "overview", DateTimeOffset.UtcNow);

        var c = await db.Communities.AsNoTracking().SingleAsync(x => x.Id == req.CommunityId, ct);
        var homes = await figures.CurrentHomes(c.Id).CountAsync(ct);
        var retired = await db.Properties.CountAsync(p => p.CommunityId == c.Id && p.Status == PropertyStatuses.Retired, ct);
        await SendOkAsync(new OverviewDto(c.Id, c.CommunityName, Text(c.LegalName), Text(c.County), c.FormationDate, c.ManagementStartDate,
            Text(c.Description), c.Status.ToString(), homes, retired), ct);
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
