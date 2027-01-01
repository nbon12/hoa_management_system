using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Company;

namespace HOAManagementCompany.Tests.Integration.Homes;

/// <summary>A community with a manager, and the 038 routes.</summary>
public abstract class HomesTestBase(TestDatabaseFixture fixture) : CompanyTestBase(fixture)
{
    protected sealed record Setup(Guid CompanyId, Guid CommunityId, string Name, HttpClient Manager, string ManagerId);

    protected async Task<Setup> SetupAsync(CommunityStatus status = CommunityStatus.Active)
    {
        var companyId = await CreateCompanyAsync();
        var name = $"Willow Bend {Guid.NewGuid():N}";
        var community = await CreateCommunityInAsync(companyId, status, name);
        var (managerId, email) = await CreateManagerAsync(community);
        return new Setup(companyId, community, name, await ClientForAsync(email), managerId);
    }

    protected static string Homes(Guid communityId, string rest = "") => $"/api/v1/communities/{communityId}/homes{rest}";

    protected static object Home(string address = "12 Lantern Way", string owner = "Maya Ortiz", string? email = "maya@example.com",
        decimal dues = 185m, int dueDay = 15, string zip = "27513") =>
        new { address, city = "Cary", state = "NC", zip, ownerName = owner, ownerEmail = email, monthlyDues = dues, dueDay };

    protected static async Task<Guid> AddHomeAsync(HttpClient client, Guid communityId, object home)
    {
        var res = await client.PostAsJsonAsync(Homes(communityId), home);
        res.EnsureSuccessStatusCode();
        return (await JsonAsync(res)).GetProperty("homeId").GetGuid();
    }

    protected static async Task<JsonElement> ListAsync(HttpClient client, Guid communityId, string query = "")
    {
        var res = await client.GetAsync(Homes(communityId, query));
        res.EnsureSuccessStatusCode();
        return await JsonAsync(res);
    }

    protected static string[] Addresses(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(h => h.GetProperty("address").GetString()!).ToArray();

    /// <summary>current, noResident, invited, retired.</summary>
    protected static int[] Counts(JsonElement page) =>
        new[] { "current", "noResident", "invited", "retired" }.Select(k => page.GetProperty("counts").GetProperty(k).GetInt32()).ToArray();

    protected static async Task<string?> CodeAsync(HttpResponseMessage res) => (await JsonAsync(res)).GetProperty("code").GetString();

    protected static async Task<string?> MessageAsync(HttpResponseMessage res) => (await JsonAsync(res)).GetProperty("message").GetString();
}
