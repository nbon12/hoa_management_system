using HOAManagementCompany.Features.Board.Home;

namespace HOAManagementCompany.Features.Board;

/// <summary>
/// One number of a metric surface (025 FR-029; 044 FR-003). The tiles, the tables and the definitions are all drawn
/// from one collection of these, resolved as IEnumerable&lt;MetricDescriptor&gt; (025 FR-030), so adding or retiring a
/// number only changes that collection: <see cref="HomeMetrics"/>.
/// </summary>
/// <param name="Id">Stable, for example "late-30".</param>
/// <param name="DefinitionText">What it counts. The definitions panel shows exactly this (025 FR-034).</param>
/// <param name="RequiredCapability">The number is left out for a caller without it (025 FR-035).</param>
/// <param name="Link">Where the records behind it are, as an address in the app.</param>
public sealed record MetricDescriptor(
    string Id,
    MetricSurface Surface,
    string Label,
    string DefinitionText,
    Func<MetricContext, Task<MetricValue>> Resolve,
    MetricEmphasis Emphasis = MetricEmphasis.Normal,
    CommunityCapability RequiredCapability = CommunityCapability.ViewAssociationData,
    MetricLink? Link = null);

public sealed record MetricLink(string Label, string Path);

// Which page/section a descriptor routes to. Sibling specs extend this set.
public enum MetricSurface
{
    CommunityHomeHero,
    CommunityMetrics,
    WorkProcessed
}

public enum MetricEmphasis
{
    Normal,
    Highlight
}

public enum MetricStatus
{
    Ok,
    Watch,
    Unavailable
}

// The resolved value of one metric for one request.
public sealed record MetricValue(string Value, string? Detail, MetricStatus Status)
{
    public static MetricValue Ok(string value, string? detail = null) => new(value, detail, MetricStatus.Ok);

    /// <param name="reason">Shown under the number, in plain words.</param>
    public static MetricValue Unavailable(string reason) => new("Not available", reason, MetricStatus.Unavailable);
}

/// <summary>What a number needs to work itself out for one request.</summary>
public sealed record MetricContext(Guid CommunityId, CommunityFigures Figures, CancellationToken Ct);
