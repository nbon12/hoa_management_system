using System.Net;
using System.Net.Http.Json;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Documents;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.RateLimiting;

/// <summary>033 FR-009: an open Documents page asks for conversion steps by itself, so they have a limit of their own.</summary>
public class ConversionStepsRateLimitTests(TestDatabaseFixture fixture) : DocumentTestBase(fixture)
{
    protected override IEnumerable<KeyValuePair<string, string?>> ExtraConfiguration() => new Dictionary<string, string?>
    {
        ["RateLimiting:ConversionStepsPermitsPerMinute"] = "2",
        ["RateLimiting:BoardWritesPermitsPerMinute"] = "1",
    };

    [Fact]
    public async Task Steps_AreLimited_WithoutUsingUpThePersonsWrites()
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var document = await AddDocumentAsync(community, DocumentVisibility.Board, "Pool rules.");
        var (managerId, _) = await CreateManagerAsync(community);
        using var manager = ClientWithToken(MintToken(managerId));
        var url = $"/api/v1/communities/{community}/library/{document.Id}";

        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync($"{url}/conversion/steps", null)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await manager.PostAsync($"{url}/conversion/steps", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"{url}/pages/1", new { markdown = "Pool rules, corrected.", version = 1 })).StatusCode);
    }
}
