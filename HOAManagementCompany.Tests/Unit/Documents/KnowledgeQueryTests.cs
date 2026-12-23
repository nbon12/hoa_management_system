using HOAManagementCompany.Features.Documents;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Documents;

public class KnowledgeQueryTests
{
    [Fact]
    public void CommonWords_AreDropped_AndEachRemainingWordIsQuoted()
    {
        var query = KnowledgeQuery.Parse("What is the quorum for a meeting?", [])!;

        Assert.Contains("'quorum'", query.AnyOf);
        Assert.Contains("'meeting'", query.AnyOf);
        Assert.DoesNotContain("'the'", query.AnyOf);
        Assert.DoesNotContain("'what'", query.AnyOf);
        Assert.Contains("&", query.AllOf);
        Assert.DoesNotContain("&", query.AnyOf);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("the of and")]
    [InlineData("!!! && ||")]
    public void NothingToLookFor_IsNull(string? text) => Assert.Null(KnowledgeQuery.Parse(text, []));

    [Fact]
    public void WordGroups_WidenAWord_BuiltInAndCommunity()
    {
        Assert.Contains("'garbage'", KnowledgeQuery.Parse("trash", [])!.AnyOf);
        // 036: a plural finds the group of its singular.
        Assert.Contains("'roof'", KnowledgeQuery.Parse("shingles", [])!.AnyOf);
        Assert.DoesNotContain("'assessment'", KnowledgeQuery.Parse("due process hearing", [])!.AnyOf);
        Assert.DoesNotContain("'natatorium'", KnowledgeQuery.Parse("pool", [])!.AnyOf);
        Assert.Contains("'natatorium'", KnowledgeQuery.Parse("pool", [["pool", "natatorium"]])!.AnyOf);
    }

    [Fact]
    public void Quotes_AndOperators_NeverSurvive()
    {
        var query = KnowledgeQuery.Parse("o'brien \\ zebra:* | !x", [])!;

        Assert.DoesNotContain(":*", query.AnyOf);
        Assert.DoesNotContain("!", query.AnyOf);
        Assert.DoesNotContain("\\", query.AnyOf);
    }

    [Fact]
    public void VeryLongInput_IsCut() =>
        Assert.True(KnowledgeQuery.Parse(string.Join(' ', Enumerable.Range(1, 5000).Select(n => $"word{n}")), [])!.AnyOf.Split('|').Length <= 16);

    [Theory]
    [InlineData("3-5,9", new[] { 3, 4, 5, 9 })]
    [InlineData("9, 3", new[] { 3, 9 })]
    [InlineData("2,2-3", new[] { 2, 3 })]
    [InlineData("5-3", new[] { 3, 4, 5 })]
    [InlineData("8-40", new[] { 8, 9, 10 })]
    public void PageRanges_AreSortedUniqueAndInsideTheDocument(string text, int[] expected) =>
        Assert.Equal(expected, PageRanges.Parse(text, 10, 15));

    [Theory]
    [InlineData("x")]
    [InlineData("3-")]
    [InlineData("-1")]
    [InlineData("0")]
    public void PageRanges_RefuseWhatIsNotAPageList(string text) => Assert.Null(PageRanges.Parse(text, 10, 15));

    [Fact]
    public void PageRanges_StopAtTheMost() => Assert.Equal(15, PageRanges.Parse("1-300", 300, 15)!.Count);
}
