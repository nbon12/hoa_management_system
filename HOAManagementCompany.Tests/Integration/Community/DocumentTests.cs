using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Community;

public class DocumentTests(TestDatabaseFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly Guid CcrDocumentId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000003");

    private async Task<T> WithDbAsync<T>(Func<ApplicationDbContext, Task<T>> f)
    {
        using var scope = Services.CreateScope();
        return await f(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private async Task SetAuthHeaderAsync()
    {
        var res = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = "resident@nekohoa.dev", password = "Password1!" });
        var body = await res.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body!["token"]!.ToString()!);
    }

    [Fact]
    public async Task GetDocuments_Returns200WithPinnedFirst()
    {
        await SetAuthHeaderAsync();
        // Given: the seeded Owner documents (pinned 2026 Budget and 2005 CC&R, unpinned 2024 Rules)
        // plus a second unpinned Owner document with an older effective date.
        var olderUnpinned = new HoaDocument
        {
            Id = Guid.NewGuid(), CommunityId = TestDataSeeder.SakuraCommunityId, Name = "Pool Rules (order test)",
            Category = DocumentCategory.Rules, EffectiveDate = new DateOnly(2019, 3, 1), FileSizeLabel = "0.1 MB",
            Pinned = false, StorageKey = "documents/rules/pool-order-test.pdf", Visibility = DocumentVisibility.Owner,
        };
        await WithDbAsync(async db => { db.HoaDocuments.Add(olderUnpinned); return await db.SaveChangesAsync(); });
        try
        {
            var response = await Client.GetAsync("/api/v1/community/documents");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var items = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray()
                .Select(d => (Pinned: d.GetProperty("pinned").GetBoolean(),
                              Date: DateOnly.Parse(d.GetProperty("effectiveDate").GetString()!),
                              Id: d.GetProperty("id").GetGuid()))
                .ToList();

            // Then: pinned first, and by effective date descending within each group.
            var expected = items.OrderByDescending(i => i.Pinned).ThenByDescending(i => i.Date).ToList();
            Assert.Equal(expected, items);
            Assert.Contains(items, i => i.Pinned);
            Assert.True(items.Count(i => !i.Pinned) >= 2);

            var ids = items.Select(i => i.Id).ToList();
            Assert.True(ids.IndexOf(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001"))
                        < ids.IndexOf(CcrDocumentId));                                     // pinned 2026 before pinned 2005
            Assert.True(ids.IndexOf(CcrDocumentId)
                        < ids.IndexOf(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"))); // pinned 2005 before unpinned 2024
            Assert.True(ids.IndexOf(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"))
                        < ids.IndexOf(olderUnpinned.Id));                                  // unpinned 2024 before unpinned 2019
        }
        finally
        {
            await WithDbAsync(db => db.HoaDocuments.Where(d => d.Id == olderUnpinned.Id).ExecuteDeleteAsync());
        }
    }

    // 003 FR-036: optional pinned filter.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetDocuments_PinnedFilter_ReturnsOnlyMatchingDocuments(bool pinned)
    {
        await SetAuthHeaderAsync();
        var response = await Client.GetAsync($"/api/v1/community/documents?pinned={pinned.ToString().ToLowerInvariant()}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var items = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.All(items, d => Assert.Equal(pinned, d.GetProperty("pinned").GetBoolean()));
    }

    [Fact]
    public async Task GetDocumentDownload_UnknownId_Returns404()
    {
        await SetAuthHeaderAsync();
        var response = await Client.GetAsync($"/api/v1/community/documents/{Guid.NewGuid()}/download");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetDocumentDownload_KnownDocument_ReturnsPresignedUrl()
    {
        await EnsureTestDocumentsInStorageAsync();
        await SetAuthHeaderAsync();

        var response = await Client.GetAsync($"/api/v1/community/documents/{CcrDocumentId}/download");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var url = body.GetProperty("url").GetString();
        var expiresAt = body.GetProperty("expiresAt").GetString();

        Assert.False(string.IsNullOrWhiteSpace(url));
        Assert.False(string.IsNullOrWhiteSpace(expiresAt));
        Assert.Contains("hoa-documents", url, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ccr-declaration.pdf", url, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetDocumentDownload_PresignedUrl_ReturnsPdfFromMinio()
    {
        await EnsureTestDocumentsInStorageAsync();
        await SetAuthHeaderAsync();

        var response = await Client.GetAsync($"/api/v1/community/documents/{CcrDocumentId}/download");
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var presignedUrl = body.GetProperty("url").GetString()!;

        // Testcontainers MinIO is HTTP-only; rewrite host to mapped localhost if needed
        var fetchUrl = presignedUrl;
        if (fetchUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            fetchUrl = "http://" + fetchUrl["https://".Length..];
        var minioHost = new Uri(Fixture.MinioEndpoint).Authority;
        var urlHost = new Uri(fetchUrl).Authority;
        if (urlHost != minioHost)
            fetchUrl = fetchUrl.Replace(urlHost, minioHost);

        // Simulate a browser fetching the object directly from MinIO via the presigned URL
        using var fileClient = new HttpClient();
        var fileResponse = await fileClient.GetAsync(fetchUrl);
        Assert.Equal(HttpStatusCode.OK, fileResponse.StatusCode);

        var content = await fileResponse.Content.ReadAsStringAsync();
        Assert.StartsWith("%PDF", content);
    }
}
