using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Posts;
using HOAManagementCompany.Infrastructure.Storage;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Posts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Violations;

/// <summary>The people of <see cref="PostsTestBase"/> and the 041 routes, with storage that notes what is stored and can fail.</summary>
public abstract class ViolationsTestBase(TestDatabaseFixture fixture) : PostsTestBase(fixture)
{
    public sealed class StorageLog
    {
        public ConcurrentBag<string> Uploaded { get; } = [];

        /// <summary>Uploads that still work before storage goes down.</summary>
        public int WorksFor { get; set; } = int.MaxValue;
    }

    private sealed class NotingStorage(Amazon.S3.IAmazonS3 s3, IOptions<StorageOptions> options, StorageLog log) : S3DocumentStorage(s3, options), IDocumentStorage
    {
        async Task IDocumentStorage.UploadAsync(string storageKey, byte[] content, string contentType, CancellationToken ct)
        {
            if (log.WorksFor-- <= 0) throw new HttpRequestException("storage is down");
            await UploadAsync(storageKey, content, contentType, ct);
            log.Uploaded.Add(storageKey);
        }
    }

    protected StorageLog Storage { get; } = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.AddSingleton(Storage);
        services.RemoveAll<IDocumentStorage>();
        services.AddScoped<IDocumentStorage, NotingStorage>();
    }

    protected static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13];
    protected static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8, 9];

    protected static string Staff(Guid communityId, string rest = "") => $"/api/v1/communities/{communityId}/violations{rest}";
    protected static string Mine(string rest = "") => $"/api/v1/community/violations{rest}";

    /// <summary>A day counted from today in Eastern time, the default zone.</summary>
    protected string Day(int days) => new CommunityTime("America/New_York").Day(Clock.UtcNow).AddDays(days).ToString("yyyy-MM-dd");

    protected Dictionary<string, string?> Violation(Guid homeId, string title = "Fence needs repair", string? fixBy = null, Guid? id = null) => new()
    {
        ["id"] = (id ?? Guid.NewGuid()).ToString(), ["homeId"] = homeId.ToString(), ["category"] = "Maintenance", ["title"] = title,
        ["ruleCited"] = "CC&R 7.3, Fences", ["description"] = "Two panels are down.", ["fixBy"] = fixBy ?? Day(14),
    };

    protected static MultipartFormDataContent Form(Dictionary<string, string?> fields, params (string Name, byte[] Bytes)[] photos)
    {
        var form = new MultipartFormDataContent();
        foreach (var (key, value) in fields)
            if (value is not null) form.Add(new StringContent(value), key);
        foreach (var (name, bytes) in photos)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(file, "photos", name);
        }
        return form;
    }

    protected static Task<HttpResponseMessage> PostRecordAsync(HttpClient client, Guid communityId, Dictionary<string, string?> fields, params (string, byte[])[] photos) =>
        client.PostAsync(Staff(communityId), Form(fields, photos));

    protected static async Task<JsonElement> RecordAsync(HttpClient client, Guid communityId, Dictionary<string, string?> fields, params (string, byte[])[] photos)
    {
        var res = await PostRecordAsync(client, communityId, fields, photos);
        Assert.True(res.StatusCode == HttpStatusCode.Created, $"{(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        return await JsonAsync(res);
    }

    protected static JsonElement[] Entries(JsonElement violation) => [.. violation.GetProperty("entries").EnumerateArray()];
    protected static Guid[] PhotoIds(JsonElement violation) => [.. violation.GetProperty("photos").EnumerateArray().Select(Id)];

    /// <summary>The address on the home's owner record, as <c>CreatePropertyAsync</c> makes it.</summary>
    protected static string OwnerEmail(Guid homeId) => $"owner-{homeId:N}@nekohoa.dev";

    protected async Task<bool> StoredAsync(string key)
    {
        using var scope = NewScope();
        return await scope.ServiceProvider.GetRequiredService<IDocumentStorage>().ExistsAsync(key);
    }

    protected Task<int> CountAsync(Guid communityId) => WithDbAsync(db => db.Violations.CountAsync(v => v.CommunityId == communityId));

    protected async Task SetStatusAsync(Guid communityId, CommunityStatus status) =>
        await WithDbAsync(async db => { await db.Communities.Where(c => c.Id == communityId).ExecuteUpdateAsync(u => u.SetProperty(c => c.Status, status)); });
}
