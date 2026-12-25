using System.Net.Http.Json;
using HOAManagementCompany.Infrastructure.Security;
using HOAManagementCompany.Tests.Fixtures;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Security;

// 019-C FR-C7 / T052 (US3 scenario 3): every API response carries the hardened header baseline —
// success, auth failure, validation failure and the health probe alike.
public class SecurityHeadersTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    public static TheoryData<string, string> Responses() => new()
    {
        { "GET", "/health" },
        { "GET", "/api/v1/property" },            // 401
        { "POST", "/api/v1/auth/login" },         // 401 (bad credentials)
        { "GET", "/api/v1/does-not-exist" },      // 404
    };

    [Theory]
    [MemberData(nameof(Responses))]
    public async Task Response_CarriesSecurityHeaderBaseline(string method, string url)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method == "POST")
            request.Content = JsonContent.Create(new { email = "nobody@nekohoa.dev", password = "Wrong1!" });
        var response = await Client.SendAsync(request);

        string Header(string name) => string.Join(",", response.Headers.GetValues(name));
        Assert.Equal("nosniff", Header("X-Content-Type-Options"));
        Assert.Equal("DENY", Header("X-Frame-Options"));
        Assert.Equal("no-referrer", Header("Referrer-Policy"));
        Assert.Equal(SecurityHeadersMiddleware.ApiContentSecurityPolicy, Header("Content-Security-Policy"));
        // The Test host is not local Development, so HSTS is sent (it is withheld only locally).
        Assert.Equal(SecurityHeadersMiddleware.Hsts, Header("Strict-Transport-Security"));
        Assert.Single(response.Headers.GetValues("X-Content-Type-Options"));
    }
}
