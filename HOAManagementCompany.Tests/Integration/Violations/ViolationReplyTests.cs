using System.Net;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Violations;

/// <summary>041 user story 2, answering: a resident of the home replies with a message, photos or both.</summary>
public class ViolationReplyTests(TestDatabaseFixture fixture) : ViolationsTestBase(fixture)
{
    private readonly BeforeTakingTheLock _lock = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.ConfigureDbContext<ApplicationDbContext>(o => o.AddInterceptors(_lock));
    }

    private static Dictionary<string, string?> Reply(string? message = "Both panels are back up.", bool isFixed = false, Guid? id = null) =>
        new() { ["id"] = (id ?? Guid.NewGuid()).ToString(), ["message"] = message, ["fixed"] = isFixed ? "true" : "false" };

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, Guid id, Dictionary<string, string?> reply, params (string, byte[])[] photos) =>
        client.PostAsync(Mine($"/{id}/replies"), Form(reply, photos));

    private static async Task<JsonElement> RepliedAsync(HttpClient client, Guid id, Dictionary<string, string?> reply, params (string, byte[])[] photos)
    {
        var res = await SendAsync(client, id, reply, photos);
        Assert.True(res.StatusCode == HttpStatusCode.Created, $"{(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        return await JsonAsync(res);
    }

    private async Task<(Setup S, Guid Id)> RecordedAsync()
    {
        var s = await SetupAsync();
        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId));
        Email.Sent.Clear();
        return (s, Id(v));
    }

    private Task<int> RepliesAsync(Guid id) => WithDbAsync(db => db.ViolationEvents.CountAsync(e => e.ViolationId == id && e.Kind == ViolationEventKind.Replied));

    // US2-AS4
    [Theory]
    [InlineData("The contractor comes Friday.", 0)]
    [InlineData(null, 1)]
    [InlineData("Here it is.", 2)]
    public async Task AReply_IsInTheHistoryWithMyName_AndEachManagerGetsOneEmail(string? message, int photos)
    {
        var (s, id) = await RecordedAsync();
        var (_, secondManager) = await CreateManagerAsync(s.CommunityId);
        await CreateManagerAsync(s.CommunityId, endDate: DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2));
        await WithDbAsync(async db => { await db.Users.Where(u => u.Id == s.ResidentId).ExecuteUpdateAsync(u => u.SetProperty(x => x.FirstName, "Juniper").SetProperty(x => x.LastName, "Hale")); });
        var reply = Reply(message);
        var files = Enumerable.Range(1, photos).Select(n => ($"{n}.jpg", Jpeg)).ToArray();

        await RepliedAsync(s.Resident, id, reply, files);
        await RepliedAsync(s.Resident, id, reply, files);

        var seen = await GetJsonAsync(s.Manager, Staff(s.CommunityId, $"/{id}"));
        Assert.Equal(2, Entries(seen).Length);
        var entry = Entries(seen)[0];
        Assert.Equal(("replied", "Juniper Hale", message, false), (Text(entry, "kind"), Text(entry, "authorName"), Text(entry, "text"), entry.GetProperty("saysFixed").GetBoolean()));
        Assert.Equal(photos, seen.GetProperty("photos").EnumerateArray().Count(p => p.GetProperty("entryId").GetGuid() == Id(entry)));
        foreach (var photo in PhotoIds(seen))
            Assert.Equal(Jpeg, await (await s.Manager.GetAsync(Staff(s.CommunityId, $"/{id}/photos/{photo}"))).Content.ReadAsByteArrayAsync());
        Assert.Equal(new[] { EmailOf(s.ManagerId), secondManager }.Order(), Email.Sent.Select(m => m.Target).Order());
        Assert.All(Email.Sent, m => Assert.Contains($"/app/board/violations/{id}", m.Body));
    }

    // US2-AS4: the first answer was lost, and by now storage is down or the violation is closed.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARetry_IsToldItWasSent_WhateverHappenedSince(bool closed)
    {
        var (s, id) = await RecordedAsync();
        var reply = Reply();
        await RepliedAsync(s.Resident, id, reply, ("a.jpg", Jpeg));
        if (closed)
            (await System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(s.Manager, Staff(s.CommunityId, $"/{id}/close"), new { version = 2 })).EnsureSuccessStatusCode();
        Storage.WorksFor = 0;

        await RepliedAsync(s.Resident, id, reply, ("a.jpg", Jpeg));

        Assert.Equal(1, await RepliesAsync(id));
    }

    // US2-AS5
    [Fact]
    public async Task SayingItIsFixed_ShowsToTheManager_AndLeavesItOpen_UntilALaterNotYet()
    {
        var (s, id) = await RecordedAsync();
        async Task<(bool, bool, string?)> SignAsync()
        {
            var row = (await GetJsonAsync(s.Manager, Staff(s.CommunityId))).GetProperty("items")[0];
            var detail = await GetJsonAsync(s.Manager, Staff(s.CommunityId, $"/{id}"));
            return (row.GetProperty("ownerSaysFixed").GetBoolean(), detail.GetProperty("ownerSaysFixed").GetBoolean(), Text(detail, "status"));
        }

        await RepliedAsync(s.Resident, id, Reply(isFixed: true));
        Assert.Equal((true, true, "open"), await SignAsync());
        Assert.Contains("says it is fixed", Assert.Single(Email.Sent).Body);

        await RepliedAsync(s.Resident, id, Reply("It fell down again."));
        Assert.Equal((false, false, "open"), await SignAsync());
    }

    // US2-AS6
    [Fact]
    public async Task AClosedViolation_TakesNoReply()
    {
        var (s, id) = await RecordedAsync();
        await CloseAsync(s, id);
        var seen = await GetJsonAsync(s.Resident, Mine($"/{id}"));
        Assert.Equal(("closed", Day(0)), (Text(seen, "status"), Text(seen, "closedOn")));

        await RefusedAsync(await SendAsync(s.Resident, id, Reply(), ("a.jpg", Jpeg)), HttpStatusCode.Conflict, "VIOLATION_CLOSED");

        Assert.Equal(0, await RepliesAsync(id));
        Assert.False(await StoredAsync(Assert.Single(Storage.Uploaded)));
    }

    // US2-AS7
    [Fact]
    public async Task AnEmptyTooLongOrWrongReply_IsNamed_AndNotSaved()
    {
        var (s, id) = await RecordedAsync();
        await InvalidAsync(await SendAsync(s.Resident, id, Reply("  ", isFixed: true)), "message");
        await InvalidAsync(await SendAsync(s.Resident, id, Reply(new string('a', 2001))), "message");
        await InvalidAsync(await SendAsync(s.Resident, id, Reply(), [.. Enumerable.Range(1, 6).Select(n => ($"{n}.jpg", Jpeg))]), "photos");
        await InvalidAsync(await SendAsync(s.Resident, id, Reply(), ("plan.pdf", "%PDF-1.7 and more"u8.ToArray())), "photos");
        await InvalidAsync(await SendAsync(s.Resident, id, Reply(id: Guid.Empty)), "id");
        Assert.Equal(0, await RepliesAsync(id));
        Assert.Empty(Email.Sent);
        Assert.Empty(Storage.Uploaded);
    }

    // US2-AS2
    [Fact]
    public async Task ANeighbor_CantReply_AndIsToldTheSameAsForOneThatDoesntExist()
    {
        var (s, id) = await RecordedAsync();
        var next = await ResidentOfAsync(s.CommunityId);
        var refused = await SendAsync(next.Client, id, Reply());
        var missing = await SendAsync(next.Client, Guid.NewGuid(), Reply());
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (refused.StatusCode, missing.StatusCode));
        Assert.Equal(await missing.Content.ReadAsStringAsync(), await refused.Content.ReadAsStringAsync());
        Assert.Equal(0, await RepliesAsync(id));
    }

    // US2-AS8: removed while the reply waited for the lock.
    [Fact]
    public async Task SomeoneRemovedWhileReplying_IsRefused()
    {
        var (s, id) = await RecordedAsync();
        _lock.Once = () => WithDbAsync(async db => { await db.UserProperties.Where(up => up.UserId == s.ResidentId).ExecuteDeleteAsync(); });
        await RefusedAsync(await SendAsync(s.Resident, id, Reply()), HttpStatusCode.Forbidden, "PROPERTY_ACCESS_DENIED");
        Assert.Equal(0, await RepliesAsync(id));
    }

    // Edge cases: a retired home, and a community without a manager.
    [Fact]
    public async Task ARetiredHome_StillAnswers_AndWithoutAManagerNobodyIsEmailed()
    {
        var (s, id) = await RecordedAsync();
        await WithDbAsync(async db =>
        {
            await db.Properties.Where(p => p.Id == s.HomeId).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired));
            await db.CommunityMemberships.Where(m => m.UserId == s.ManagerId).ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, MembershipStatus.Inactive));
        });
        await RepliedAsync(s.Resident, id, Reply());
        Assert.Equal(1, await RepliesAsync(id));
        Assert.Empty(Email.Sent);
    }

    // Security: at most 100 photos on one violation.
    [Fact]
    public async Task PhotosOnOneViolation_HaveALimit()
    {
        var (s, id) = await RecordedAsync();
        await WithDbAsync(async db =>
        {
            var entry = await db.ViolationEvents.Where(e => e.ViolationId == id).Select(e => e.Id).SingleAsync();
            db.ViolationPhotos.AddRange(Enumerable.Range(0, 99).Select(n => new ViolationPhoto { Id = Guid.NewGuid(), ViolationId = id, EventId = entry, Position = n }));
            await db.SaveChangesAsync();
        });
        await InvalidAsync(await SendAsync(s.Resident, id, Reply(), ("a.jpg", Jpeg), ("b.jpg", Jpeg)), "photos");
        await RepliedAsync(s.Resident, id, Reply(), ("a.jpg", Jpeg));
    }

    private static async Task CloseAsync(Setup s, Guid id) =>
        (await System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(s.Manager, Staff(s.CommunityId, $"/{id}/close"), new { version = 1 })).EnsureSuccessStatusCode();
}
