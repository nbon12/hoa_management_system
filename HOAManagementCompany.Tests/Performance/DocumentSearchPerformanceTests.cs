using System.Diagnostics;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Documents;
using Xunit;

namespace HOAManagementCompany.Tests.Performance;

/// <summary>
/// 033 SC-002: "A search over 5,000 pages returns in under 300 ms at the database." 25 documents of 200
/// pages, about 250 words a page; one page in ten matches. Median of 5, all queries of a search included.
/// </summary>
public class DocumentSearchPerformanceTests(TestDatabaseFixture fixture) : DocumentTestBase(fixture)
{
    [Fact]
    public async Task Search_Over5000Pages_IsUnder300Ms()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var (userId, _) = await CreateManagerAsync(community);
        string[] words = ["assessment", "association", "board", "owner", "common", "element", "meeting", "notice", "repair", "roof",
            "insurance", "budget", "vote", "quorum", "lien", "easement", "parking", "vehicle", "tenant", "lease"];
        var random = new Random(33);
        for (var d = 0; d < 25; d++)
            await AddDocumentAsync(community, DocumentVisibility.Owner, Enumerable.Range(0, 200).Select(n =>
                string.Join(' ', Enumerable.Range(0, 250).Select(_ => words[random.Next(words.Length)])) + (n % 10 == 0 ? " fence height" : "")).ToArray());

        Task<KnowledgeSearchResult> Search() =>
            KnowledgeAsync(k => k.SearchAsync(userId, KnowledgeClient.Portal, "fence height", null, null, 8, 0));
        Assert.Equal(500, (await Search()).Total); // warm-up, and the pages really match

        var times = new List<long>();
        for (var i = 0; i < 5; i++)
        {
            var sw = Stopwatch.StartNew();
            await Search();
            times.Add(sw.ElapsedMilliseconds);
        }
        times.Sort();
        Assert.True(times[2] < 300, $"median search time {times[2]}ms (threshold 300ms)");
    }
}
