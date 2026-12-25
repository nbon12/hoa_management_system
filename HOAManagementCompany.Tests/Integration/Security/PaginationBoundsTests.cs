using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Features.Common;
using HOAManagementCompany.Tests.Fixtures;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Security;

// 019-C FR-C2 / T049 / T095 (US2 scenario 1): list endpoints clamp out-of-range paging to safe
// bounds — no server error, no full-table read — and echo the applied bound; `limit`/`offset` is the
// contract, `page`/`pageSize` the deprecated alias clamped the same way.
public class PaginationBoundsTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly string[] CommunityLists =
    [
        "/api/v1/community/announcements",
        "/api/v1/community/violations",
        "/api/v1/community/events",
        "/api/v1/community/documents",
    ];

    private async Task SignInAsync()
    {
        var res = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = "resident@nekohoa.dev", password = "Password1!" });
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
    }

    private async Task<JsonElement> GetOkAsync(string url)
    {
        var res = await Client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static TheoryData<string, int, int> OutOfRange() => new()
    {
        // query, expected limit, expected offset
        { "pageSize=1000000", PageWindow.MaxLimit, 0 },
        { "pageSize=0", 1, 0 },
        { "pageSize=-5&page=-9", 1, 0 },
        { "page=2147483647&pageSize=100", PageWindow.MaxLimit, int.MaxValue },
        { "limit=1000000", PageWindow.MaxLimit, 0 },
        { "limit=0&offset=-10", 1, 0 },
        { "limit=2147483647&offset=2147483647", PageWindow.MaxLimit, int.MaxValue },
    };

    [Theory]
    [MemberData(nameof(OutOfRange))]
    public async Task OutOfRangePaging_IsClamped_WithoutServerError(string query, int limit, int offset)
    {
        await SignInAsync();
        foreach (var list in CommunityLists)
        {
            var body = await GetOkAsync($"{list}?{query}");
            Assert.Equal(limit, body.GetProperty("limit").GetInt32());
            Assert.Equal(offset, body.GetProperty("offset").GetInt32());
            Assert.Equal(limit, body.GetProperty("pageSize").GetInt32());
            Assert.True(body.GetProperty("items").GetArrayLength() <= limit);
        }
    }

    [Fact]
    public async Task LimitOffset_SelectsTheWindow_AndWinsOverPageAlias()
    {
        await SignInAsync();
        var all = await GetOkAsync("/api/v1/community/announcements?limit=100");
        var total = all.GetProperty("totalCount").GetInt32();
        Assert.True(total >= 2, "seed data has at least two announcements");
        var ids = all.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()).ToList();

        var second = await GetOkAsync("/api/v1/community/announcements?limit=1&offset=1&page=7&pageSize=40");
        Assert.Equal(1, second.GetProperty("limit").GetInt32());
        Assert.Equal(1, second.GetProperty("offset").GetInt32());
        Assert.Equal(2, second.GetProperty("page").GetInt32());
        Assert.Equal(ids[1], second.GetProperty("items")[0].GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("/api/v1/community/announcements")]
    [InlineData("/api/v1/community/violations")]
    [InlineData("/api/v1/community/events")]
    [InlineData("/api/v1/community/documents")]
    public async Task PagingOneAtATime_VisitsEveryItemExactlyOnce(string list)
    {
        // Review on #102: tied sort keys need a unique tie-breaker, or offset windows can repeat
        // or skip rows. Walking a list one item at a time must reproduce the single-call list.
        await SignInAsync();
        var all = await GetOkAsync($"{list}?limit=100");
        var expected = all.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()).ToList();

        var walked = new List<string?>();
        for (var offset = 0; offset < expected.Count; offset++)
        {
            var page = await GetOkAsync($"{list}?limit=1&offset={offset}");
            walked.AddRange(page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()));
        }

        Assert.Equal(expected, walked);
    }

    [Fact]
    public async Task DefaultWindow_IsFiftyFromZero()
    {
        await SignInAsync();
        var body = await GetOkAsync("/api/v1/community/announcements");
        Assert.Equal(PageWindow.DefaultLimit, body.GetProperty("limit").GetInt32());
        Assert.Equal(0, body.GetProperty("offset").GetInt32());
        Assert.Equal(1, body.GetProperty("page").GetInt32());
    }

    [Fact]
    public async Task Ledger_HugePage_DoesNotOverflow()
    {
        await SignInAsync();
        var res = await Client.GetAsync("/api/v1/payments/ledger?page=2147483647&pageSize=200");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, body.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Ledger_PageSizeAboveMax_IsRejectedNotServerError()
    {
        await SignInAsync();
        var res = await Client.GetAsync("/api/v1/payments/ledger?pageSize=1000000");
        Assert.Equal((HttpStatusCode)422, res.StatusCode);
    }

    [Theory]
    [InlineData(null, null, null, null, 50, 0)]
    [InlineData(null, null, 3, 20, 20, 40)]
    [InlineData(null, null, int.MaxValue, 100, 100, int.MaxValue)]
    [InlineData(10, null, 5, 5, 10, 0)]
    [InlineData(500, 7, null, null, 100, 7)]
    public void PageWindow_Resolve(int? limit, int? offset, int? page, int? pageSize, int expectedLimit, int expectedOffset)
    {
        var window = PageWindow.Resolve(limit, offset, page, pageSize);
        Assert.Equal(expectedLimit, window.Limit);
        Assert.Equal(expectedOffset, window.Offset);
    }
}
