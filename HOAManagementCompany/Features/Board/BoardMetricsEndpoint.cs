using System.Security.Claims;
using FastEndpoints;
using HOAManagementCompany.Features.Board.Home;

namespace HOAManagementCompany.Features.Board;

// GET /api/v1/board/metrics — serves the MetricDescriptor registry for a surface
// (User Story 4). Requires an active board-side membership in the community; each
// descriptor is additionally filtered per its RequiredCapability (FR-035). A single
// failing descriptor renders unavailable without blanking its siblings (FR-036). 044 fills
// the registry (HomeMetrics).
public class BoardMetricsEndpoint(
    ICommunityScopeResolver scope,
    IEnumerable<MetricDescriptor> registry,
    CommunityFigures figures,
    ILogger<BoardMetricsEndpoint> logger)
    : Endpoint<BoardMetricsQuery, PagedResponse<MetricRowDto>>
{
    public override void Configure()
    {
        Get("/board/metrics");
        Description(x => x.WithName("BoardMetrics").WithTags("Board"));
    }

    public override async Task HandleAsync(BoardMetricsQuery req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        // 030 FR-004a: forbidden, archived or allowed, decided in one place.
        if (await BoardHttp.SendDecisionAsync(HttpContext,
                await scope.DecideAsync(User, req.CommunityId, CommunityCapability.ViewAssociationData, ScopeOperation.Read, ct), ct))
            return;

        // FR-017: record association-wide (financial) data access — actor, community,
        // resource, UTC timestamp — as a structured sensitive event (constitution §7).
        logger.LogInformation(
            "BoardAssociationDataAccess: Actor={ActorId} Community={CommunityId} Resource={Resource} At={UtcNow:o}",
            ActorId(), req.CommunityId, $"board/metrics/{req.Surface}", DateTimeOffset.UtcNow);

        var rows = new List<MetricRowDto>();
        var allowed = new Dictionary<CommunityCapability, bool>();
        foreach (var d in registry.Where(d => d.Surface == req.Surface))
        {
            // FR-035: silently omit descriptors the caller lacks the capability for.
            if (!allowed.TryGetValue(d.RequiredCapability, out var may))
                allowed[d.RequiredCapability] = may = await scope.CanAccessAsync(User, req.CommunityId, d.RequiredCapability, ct);
            if (!may)
                continue;

            MetricValue value;
            try
            {
                value = await d.Resolve(new MetricContext(req.CommunityId, figures, ct));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // FR-036: one failing metric must not blank the page.
                logger.LogError(ex, "Metric {MetricId} failed to resolve for community {CommunityId}", d.Id, req.CommunityId);
                value = MetricValue.Unavailable("Something went wrong. Try again later.");
            }

            rows.Add(new MetricRowDto(
                d.Id, d.Label, d.DefinitionText, value.Value, value.Detail,
                value.Status.ToString(), d.Emphasis.ToString(), d.Link));
        }

        var (limit, offset) = Paging.Normalize(req.Limit, req.Offset);
        var page = rows.Skip(offset).Take(limit).ToList();
        await SendOkAsync(new PagedResponse<MetricRowDto>(page, rows.Count, limit, offset), ct);
    }

    private string ActorId() =>
        User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value ?? "unknown";
}
