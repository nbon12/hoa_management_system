using HOAManagementCompany.Features.Board;
using HOAManagementCompany.Features.Board.Home;
using Xunit;

namespace HOAManagementCompany.Tests.Unit;

public class CommunityFiguresTests
{
    // 044 edge case: a share never says none or all when it isn't.
    [Theory]
    [InlineData(0, 142, "0%")]
    [InlineData(1, 201, "Under 1%")]
    [InlineData(1, 200, "1%")]
    [InlineData(1, 3, "33%")]
    [InlineData(5, 8, "63%")]
    [InlineData(199, 200, "Over 99%")]
    [InlineData(99, 100, "99%")]
    [InlineData(142, 142, "100%")]
    public void Share_RoundsToAWholePercentage(int part, int whole, string expected) => Assert.Equal(expected, CommunityFigures.Share(part, whole));

    // FR-003
    [Fact]
    public void EveryNumber_IsDescribedOnce()
    {
        Assert.Equal(HomeMetrics.All.Count, HomeMetrics.All.Select(m => m.Id).Distinct().Count());
        Assert.All(HomeMetrics.All, m => Assert.EndsWith(".", m.DefinitionText));
        Assert.Equal([MetricSurface.CommunityHomeHero, MetricSurface.CommunityMetrics, MetricSurface.WorkProcessed], HomeMetrics.All.Select(m => m.Surface).Distinct());
    }
}
