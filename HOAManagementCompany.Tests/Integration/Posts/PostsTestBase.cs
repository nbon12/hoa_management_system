using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Company;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Posts;

/// <summary>A community with a Community Manager, a Board Member and a resident, and the 040 routes.</summary>
public abstract class PostsTestBase(TestDatabaseFixture fixture) : CompanyTestBase(fixture)
{
    protected sealed record Setup(Guid CompanyId, Guid CommunityId, HttpClient Manager, string ManagerId, HttpClient Board, Guid HomeId, HttpClient Resident, string ResidentId);

    protected async Task<Setup> SetupAsync(string? name = null)
    {
        var companyId = await CreateCompanyAsync();
        var community = await CreateCommunityInAsync(companyId, name: name);
        var (managerId, email) = await CreateManagerAsync(community);
        var (_, boardEmail) = await CreateStaffAsync(community, CommunityRole.BoardMember);
        var (resident, residentId, home) = await ResidentOfAsync(community);
        return new Setup(companyId, community, await ClientForAsync(email), managerId, await ClientForAsync(boardEmail), home, resident, residentId);
    }

    protected async Task<(HttpClient Client, string UserId, Guid HomeId)> ResidentOfAsync(Guid communityId, string? address = null)
    {
        var home = await CreatePropertyAsync(communityId, address);
        var (userId, _) = await CreateResidentAsync(home);
        return (ClientWithToken(MintToken(userId, home, communityId)), userId, home);
    }

    protected static string Posts(Guid communityId, string rest = "") => $"/api/v1/communities/{communityId}/posts{rest}";

    /// <summary>Community-local text of a moment, in Eastern time, the default zone.</summary>
    protected static string Local(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, TimeZoneInfo.FindSystemTimeZoneById(CommunityArcSettings.DefaultTimeZoneId)).ToString("yyyy-MM-ddTHH:mm");

    /// <summary>Whole minutes, as the forms send them.</summary>
    protected DateTimeOffset In(TimeSpan time)
    {
        var at = Clock.UtcNow + time;
        return new DateTimeOffset(at.Year, at.Month, at.Day, at.Hour, at.Minute, 0, TimeSpan.Zero);
    }

    protected static Dictionary<string, object?> Announcement(string title = "Pool opens Saturday", string body = "The pool opens at 9:00 AM.",
        string publish = "now", string? publishAt = null, bool pinned = false, string category = "Events", int? version = null) => new()
    {
        ["title"] = title, ["body"] = body, ["category"] = category, ["pinned"] = pinned, ["publish"] = publish, ["publishAt"] = publishAt, ["version"] = version,
    };

    protected Dictionary<string, object?> Event(string title = "Annual meeting", string? startsAt = null, string publish = "now", string? publishAt = null,
        bool rsvp = true, string location = "Clubhouse", string description = "We vote on the budget.", int? version = null) => new()
    {
        ["title"] = title, ["startsAt"] = startsAt ?? Local(In(TimeSpan.FromDays(14))), ["category"] = "Board", ["location"] = location,
        ["description"] = description, ["rsvpEnabled"] = rsvp, ["publish"] = publish, ["publishAt"] = publishAt, ["version"] = version,
    };

    /// <summary><paramref name="kind"/> is "announcements" or "events".</summary>
    protected static async Task<JsonElement> AddAsync(HttpClient client, Guid communityId, string kind, object post)
    {
        var res = await client.PostAsJsonAsync(Posts(communityId, $"/{kind}"), post);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return await JsonAsync(res);
    }

    protected static Task<HttpResponseMessage> PutAsync(HttpClient client, Guid communityId, string kind, Guid id, object post) =>
        client.PutAsJsonAsync(Posts(communityId, $"/{kind}/{id}"), post);

    protected static Guid Id(JsonElement post) => post.GetProperty("id").GetGuid();
    protected static int Version(JsonElement post) => post.GetProperty("version").GetInt32();
    protected static string? Text(JsonElement e, string name) => e.GetProperty(name).GetString();

    protected static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        var res = await client.GetAsync(path);
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"{path}: {(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        return await JsonAsync(res);
    }

    protected static async Task<string?[]> TitlesAsync(HttpClient client, string path) =>
        (await GetJsonAsync(client, path)).GetProperty("items").EnumerateArray().Select(i => Text(i, "title")).ToArray();

    protected static Task<string?[]> FeedAsync(HttpClient resident) => TitlesAsync(resident, "/api/v1/community/announcements");
    protected static Task<string?[]> CalendarAsync(HttpClient resident) => TitlesAsync(resident, "/api/v1/community/events");

    protected static async Task RefusedAsync(HttpResponseMessage res, HttpStatusCode status, string code)
    {
        Assert.True(res.StatusCode == status, $"{(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        Assert.Equal(code, Text(await JsonAsync(res), "code"));
    }

    protected static async Task InvalidAsync(HttpResponseMessage res, params string[] fields)
    {
        Assert.True(res.StatusCode == HttpStatusCode.UnprocessableEntity, $"{(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        Assert.Equal(fields, (await JsonAsync(res)).GetProperty("errors").EnumerateArray().Select(e => Text(e, "field")));
    }

    protected Task<int> CountPostsAsync(Guid communityId) => WithDbAsync(async db =>
        await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(db.Announcements.Where(a => a.CommunityId == communityId))
        + await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(db.CalendarEvents.Where(a => a.CommunityId == communityId)));
}
