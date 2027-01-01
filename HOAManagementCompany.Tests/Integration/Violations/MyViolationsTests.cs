using System.Net;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Storage;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Violations;

/// <summary>041 user story 2, reading: a resident sees the violations of their own home, and nobody else's.</summary>
public class MyViolationsTests(TestDatabaseFixture fixture) : ViolationsTestBase(fixture)
{
    // US2-AS1
    [Fact]
    public async Task IReadMyHomesViolations_OpenOnesFirst_WithPhotosAndHistory()
    {
        var s = await SetupAsync();
        var next = await ResidentOfAsync(s.CommunityId);
        await RecordAsync(s.Manager, s.CommunityId, Violation(next.HomeId, "Next door"));
        await WithDbAsync(async db =>
        {
            db.Violations.Add(new Violation { Id = Guid.NewGuid(), CommunityId = s.CommunityId, PropertyId = s.HomeId, Title = "Old one", Status = ViolationStatus.Closed, IssuedDate = DateOnly.MaxValue });
            await db.SaveChangesAsync();
        });
        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId, fixBy: Day(0)), ("front.jpg", Jpeg));
        Clock.UtcNow = Clock.UtcNow.AddDays(1);

        var list = await GetJsonAsync(s.Resident, Mine());
        Assert.Equal(["Fence needs repair", "Old one"], list.GetProperty("items").EnumerateArray().Select(i => Text(i, "title")));
        Assert.Equal((1, 1), (list.GetProperty("openCount").GetInt32(), list.GetProperty("closedCount").GetInt32()));
        Assert.Equal([true, false], list.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("overdue").GetBoolean()));

        var seen = await GetJsonAsync(s.Resident, Mine($"/{Id(v)}"));
        Assert.Equal(("Maintenance", "CC&R 7.3, Fences", "Two panels are down.", "open", true, false),
            (Text(seen, "category"), Text(seen, "ruleCited"), Text(seen, "description"), Text(seen, "status"), seen.GetProperty("overdue").GetBoolean(), seen.GetProperty("canManage").GetBoolean()));
        Assert.Equal("recorded", Text(Assert.Single(Entries(seen)), "kind"));
        var photo = await s.Resident.GetAsync(Mine($"/{Id(v)}/photos/{Assert.Single(PhotoIds(seen))}"));
        Assert.Equal(Jpeg, await photo.Content.ReadAsByteArrayAsync());
    }

    // FR-013: "today" is the community's day, not UTC's.
    [Fact]
    public async Task FixByToday_IsntOverdue_UntilMidnightInTheCommunity()
    {
        var s = await SetupAsync();
        Clock.UtcNow = new DateTimeOffset(Clock.UtcNow.Year + 1, 1, 15, 17, 0, 0, TimeSpan.Zero);
        var resident = ClientWithToken(MintToken(s.ResidentId, s.HomeId, s.CommunityId));
        var manager = ClientWithToken(MintToken(s.ManagerId));
        var v = await RecordAsync(manager, s.CommunityId, Violation(s.HomeId, fixBy: Day(0)));
        async Task<bool> OverdueAsync() => (await GetJsonAsync(resident, Mine($"/{Id(v)}"))).GetProperty("overdue").GetBoolean();

        Clock.UtcNow = new DateTimeOffset(Clock.UtcNow.Year, 1, 16, 4, 59, 0, TimeSpan.Zero);   // 11:59 PM EST
        Assert.False(await OverdueAsync());
        Clock.UtcNow = Clock.UtcNow.AddMinutes(1);
        Assert.True(await OverdueAsync());
    }

    // US2-AS2, SC-002
    [Fact]
    public async Task ANeighborsViolation_IsRefusedLikeOneThatDoesntExist()
    {
        var s = await SetupAsync();
        var next = await ResidentOfAsync(s.CommunityId);
        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId), ("front.jpg", Jpeg));
        var own = await RecordAsync(s.Manager, s.CommunityId, Violation(next.HomeId));
        var photo = PhotoIds(v)[0];

        var missing = await next.Client.GetAsync(Mine($"/{Guid.NewGuid()}"));
        Assert.Equal("You do not have access to this violation.", Text(await JsonAsync(await next.Client.GetAsync(Mine($"/{Guid.NewGuid()}"))), "message"));
        foreach (var path in new[] { $"/{Id(v)}", $"/{Id(v)}/photos/{photo}", $"/{Id(own)}/photos/{photo}" })
        {
            var res = await next.Client.GetAsync(Mine(path));
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            Assert.Equal(await missing.Content.ReadAsStringAsync(), await res.Content.ReadAsStringAsync());
        }
        Assert.Equal(["Fence needs repair"], await TitlesAsync(next.Client, Mine()));
    }

    // US2-AS3
    [Fact]
    public async Task ALinkAboutMyOtherHome_Opens()
    {
        var s = await SetupAsync();
        var second = await CreatePropertyAsync(s.CommunityId, "22 Harbor Court");
        await LinkResidentAsync(s.ResidentId, second);
        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(second));

        Assert.Empty(await TitlesAsync(s.Resident, Mine()));
        Assert.Equal("22 Harbor Court", Text(await GetJsonAsync(s.Resident, Mine($"/{Id(v)}")), "address"));
    }

    // US2-AS8
    [Fact]
    public async Task OnceIAmNoLongerAResident_MyNextRequestIsRefused()
    {
        var s = await SetupAsync();
        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId), ("front.jpg", Jpeg));
        Assert.Equal(HttpStatusCode.OK, (await s.Resident.GetAsync(Mine($"/{Id(v)}"))).StatusCode);

        await WithDbAsync(async db => { await db.UserProperties.Where(up => up.UserId == s.ResidentId).ExecuteDeleteAsync(); });

        foreach (var (path, code) in new[] { ("", "PROPERTY_ACCESS_DENIED"), ($"/{Id(v)}", "FORBIDDEN"), ($"/{Id(v)}/photos/{PhotoIds(v)[0]}", "FORBIDDEN") })
            await RefusedAsync(await s.Resident.GetAsync(Mine(path)), HttpStatusCode.Forbidden, code);
    }

    // 030 FR-012a: the community's status applies to one violation as it does to the list.
    [Theory]
    [InlineData(CommunityStatus.Onboarding, "COMMUNITY_NOT_ACTIVE")]
    [InlineData(CommunityStatus.Archived, "COMMUNITY_ARCHIVED")]
    public async Task InACommunityThatIsntActive_NothingIsShown(CommunityStatus status, string code)
    {
        var s = await SetupAsync();
        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId), ("front.jpg", Jpeg));
        await SetStatusAsync(s.CommunityId, status);
        foreach (var path in new[] { "", $"/{Id(v)}", $"/{Id(v)}/photos/{PhotoIds(v)[0]}" })
            await RefusedAsync(await s.Resident.GetAsync(Mine(path)), HttpStatusCode.Conflict, code);
    }

    // Edge cases: from before this feature, and a photo that storage lost.
    [Fact]
    public async Task AnOldViolation_HasNoHistory_AndALostPhotoSaysSo()
    {
        var s = await SetupAsync();
        var old = Guid.NewGuid();
        await WithDbAsync(async db =>
        {
            db.Violations.Add(new Violation { Id = old, CommunityId = s.CommunityId, PropertyId = s.HomeId, Title = "Old one" });
            await db.SaveChangesAsync();
        });
        var seen = await GetJsonAsync(s.Manager, Staff(s.CommunityId, $"/{old}"));
        Assert.Equal((0, 0), (Entries(seen).Length, Version(seen)));

        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId), ("front.jpg", Jpeg));
        using (var scope = NewScope())
            await scope.ServiceProvider.GetRequiredService<IDocumentStorage>().DeleteAsync(Storage.Uploaded.Single());
        await RefusedAsync(await s.Resident.GetAsync(Mine($"/{Id(v)}/photos/{PhotoIds(v)[0]}")), HttpStatusCode.NotFound, "PHOTO_UNAVAILABLE");
    }
}
