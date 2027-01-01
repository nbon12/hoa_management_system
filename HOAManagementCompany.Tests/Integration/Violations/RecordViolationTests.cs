using System.Net;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Violations;

/// <summary>041 user story 1: record a violation, and find it in the list.</summary>
public class RecordViolationTests(TestDatabaseFixture fixture) : ViolationsTestBase(fixture)
{
    private readonly BeforeTakingTheLock _lock = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.ConfigureDbContext<ApplicationDbContext>(o => o.AddInterceptors(_lock));
    }

    // US1-AS1
    [Fact]
    public async Task Recording_SavesIt_StartsTheHistory_AndEmailsTheOwnerOnce()
    {
        var s = await SetupAsync("Willow Bend");
        await WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Id == s.ManagerId).ExecuteUpdateAsync(u => u.SetProperty(x => x.FirstName, "Rosa").SetProperty(x => x.LastName, "Valdez"));
            await db.Properties.Where(p => p.Id == s.HomeId).ExecuteUpdateAsync(u => u.SetProperty(x => x.Address, "3 Harbor Court"));
        });

        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId, fixBy: Day(14)));

        Assert.Equal(("Fence needs repair", "Maintenance", "CC&R 7.3, Fences", "Two panels are down.", "3 Harbor Court", "Pat Owner", "open", Day(14), Day(0)),
            (Text(v, "title"), Text(v, "category"), Text(v, "ruleCited"), Text(v, "description"), Text(v, "address"), Text(v, "ownerName"), Text(v, "status"),
                Text(v, "fixBy"), Text(v, "recordedOn")));
        Assert.True(v.GetProperty("canManage").GetBoolean());
        var entry = Assert.Single(Entries(v));
        Assert.Equal(("recorded", "Rosa Valdez", "sent", Day(14)), (Text(entry, "kind"), Text(entry, "authorName"), Text(entry, "email"), Text(entry, "fixBy")));
        Assert.Equal(Clock.UtcNow, entry.GetProperty("at").GetDateTimeOffset());
        Assert.Equal(s.ManagerId, await WithDbAsync(db => db.ViolationEvents.Where(e => e.ViolationId == Id(v)).Select(e => e.AuthorUserId).SingleAsync()));

        var mail = Assert.Single(Email.Sent);
        Assert.Equal(OwnerEmail(s.HomeId), mail.Target);
        foreach (var part in new[] { "Willow Bend", "3 Harbor Court", "Fence needs repair", "CC&R 7.3, Fences", "Two panels are down.",
                     DateOnly.Parse(Day(14)).ToString("MMMM d, yyyy"), $"/app/community/violations/{Id(v)}" })
            Assert.Contains(part, mail.Body);
    }

    // US1-AS2
    [Fact]
    public async Task Photos_AreKeptInStorage_AndServedOnlyByTheApi()
    {
        var s = await SetupAsync();

        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId), ("front.jpg", Jpeg), ("side.png", Png));

        Assert.Equal(2, Storage.Uploaded.Count);
        Assert.All(Storage.Uploaded, key => Assert.StartsWith($"violations/{s.CommunityId}/{Id(v)}/", key));
        Assert.DoesNotContain("violations/", v.GetProperty("photos").GetRawText());
        foreach (var (photo, bytes, type) in new[] { (PhotoIds(v)[0], Jpeg, "image/jpeg"), (PhotoIds(v)[1], Png, "image/png") })
        {
            var res = await s.Manager.GetAsync(Staff(s.CommunityId, $"/{Id(v)}/photos/{photo}"));
            Assert.Equal((HttpStatusCode.OK, type, "no-store", "nosniff"), (res.StatusCode, res.Content.Headers.ContentType!.MediaType,
                res.Headers.CacheControl!.ToString(), res.Headers.GetValues("X-Content-Type-Options").Single()));
            Assert.Equal(bytes, await res.Content.ReadAsByteArrayAsync());
        }
    }

    public enum BadFile { Pdf, TooLarge, Eleventh, TooMuchTogether }

    // US1-AS2
    [Theory]
    [InlineData(BadFile.Pdf, "“plan.jpg” isn't a JPG or PNG photo.")]
    [InlineData(BadFile.TooLarge, "“big.jpg” is larger than 10 MB.")]
    [InlineData(BadFile.Eleventh, "Add at most 10 photos.")]
    [InlineData(BadFile.TooMuchTogether, "These photos are too large together. Send at most 25 MB at once.")]
    public async Task OneBadFile_RefusesTheWholeRequest(BadFile bad, string message)
    {
        var s = await SetupAsync();
        byte[] Sized(int bytes) => [.. Jpeg, .. new byte[bytes - Jpeg.Length]];
        (string, byte[])[] files = bad switch
        {
            BadFile.Pdf => [("front.jpg", Jpeg), ("plan.jpg", "%PDF-1.7 and more"u8.ToArray())],
            BadFile.TooLarge => [("front.jpg", Jpeg), ("big.jpg", Sized(10 * 1024 * 1024 + 1))],
            BadFile.Eleventh => [.. Enumerable.Range(1, 11).Select(n => ($"{n}.jpg", Jpeg))],
            _ => [.. Enumerable.Range(1, 3).Select(n => ($"{n}.jpg", Sized(9 * 1024 * 1024)))],
        };

        var res = await PostRecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId), files);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var problem = Assert.Single((await JsonAsync(res)).GetProperty("errors").EnumerateArray());
        Assert.Equal(("photos", message), (Text(problem, "field"), Text(problem, "message")));
        Assert.Equal(0, await CountAsync(s.CommunityId));
        Assert.Empty(Storage.Uploaded);
        Assert.Empty(Email.Sent);
    }

    // Edge case "Storage is down", FR-006
    [Fact]
    public async Task WhenStorageFailsHalfway_NothingIsSaved_SentOrLeftBehind()
    {
        var s = await SetupAsync();
        Storage.WorksFor = 1;

        var res = await PostRecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId), ("front.jpg", Jpeg), ("side.png", Png));

        await RefusedAsync(res, HttpStatusCode.ServiceUnavailable, "STORAGE_UNAVAILABLE");
        Assert.Equal(0, await CountAsync(s.CommunityId));
        Assert.Empty(Email.Sent);
        Assert.False(await StoredAsync(Assert.Single(Storage.Uploaded)));
    }

    // US1-AS3
    [Fact]
    public async Task EachProblemIsNamedAtItsField_AndNothingIsSaved()
    {
        var s = await SetupAsync();
        var elsewhere = await CreatePropertyAsync(await CreateCommunityInAsync(s.CompanyId));
        var empty = new Dictionary<string, string?> { ["id"] = Guid.NewGuid().ToString() };

        await InvalidAsync(await PostRecordAsync(s.Manager, s.CommunityId, empty), "homeId", "category", "title", "ruleCited", "description", "fixBy");
        await InvalidAsync(await PostRecordAsync(s.Manager, s.CommunityId, Violation(elsewhere)), "homeId");
        await InvalidAsync(await PostRecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId, fixBy: Day(-1))), "fixBy");
        await InvalidAsync(await PostRecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId, fixBy: Day(367))), "fixBy");
        await InvalidAsync(await PostRecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId, title: new string('a', 151))), "title");

        Assert.Equal(0, await CountAsync(s.CommunityId));
        Assert.Empty(Email.Sent);
    }

    // US1-AS4, SC-004
    [Fact]
    public async Task TheSameRequestTwice_RecordsOneViolation_AndSendsOneEmail()
    {
        var s = await SetupAsync();
        var fields = Violation(s.HomeId);

        var first = await RecordAsync(s.Manager, s.CommunityId, fields, ("front.jpg", Jpeg));
        var again = await RecordAsync(s.Manager, s.CommunityId, fields, ("front.jpg", Jpeg));

        Assert.Equal((Id(first), 1), (Id(again), Version(again)));
        Assert.Equal(PhotoIds(first), PhotoIds(again));
        Assert.Equal(1, await CountAsync(s.CommunityId));
        Assert.Single(Email.Sent);
        Assert.Single(Storage.Uploaded);
        // Its id is no way into another community.
        var other = await SetupAsync();
        await RefusedAsync(await PostRecordAsync(other.Manager, other.CommunityId, Violation(other.HomeId, id: Id(first))), HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    // US1-AS4: the first answer was lost, and by now the same request couldn't be saved any more.
    [Fact]
    public async Task ARetry_IsToldItWasRecorded_EvenIfTheDatePassedOrStorageIsDown()
    {
        var s = await SetupAsync();
        var fields = Violation(s.HomeId, fixBy: Day(0));
        var first = await RecordAsync(s.Manager, s.CommunityId, fields, ("front.jpg", Jpeg));

        Clock.UtcNow = Clock.UtcNow.AddDays(1);
        Storage.WorksFor = 0;
        var again = await RecordAsync(ClientWithToken(MintToken(s.ManagerId)), s.CommunityId, fields, ("front.jpg", Jpeg));

        Assert.Equal((Id(first), 1), (Id(again), await CountAsync(s.CommunityId)));
        Assert.Single(Email.Sent);
    }

    // US1-AS4: both copies arrive together.
    [Fact]
    public async Task TheSameRequestTwiceAtOnce_RecordsItOnce_AndLeavesNoPhotoBehind()
    {
        var s = await SetupAsync();
        var fields = Violation(s.HomeId);
        _lock.WaitForBoth();

        var both = await Task.WhenAll(RecordAsync(s.Manager, s.CommunityId, fields, ("front.jpg", Jpeg)), RecordAsync(s.Manager, s.CommunityId, fields, ("front.jpg", Jpeg)));

        Assert.True(_lock.BothArrived);
        Assert.Equal(PhotoIds(both[0]), PhotoIds(both[1]));
        Assert.Equal(1, await CountAsync(s.CommunityId));
        Assert.Single(Email.Sent);
        var stored = await Task.WhenAll(Storage.Uploaded.Select(StoredAsync));
        Assert.Equal((2, 1), (stored.Length, stored.Count(x => x)));
    }

    // US1-AS5 and US3-AS8
    [Theory]
    [InlineData(false, "noAddress")]
    [InlineData(true, "failed")]
    public async Task AnEmailThatDidntReachTheOwner_IsShown(bool hasAddress, string state)
    {
        var s = await SetupAsync();
        Email.RejectSends = true;
        if (!hasAddress)
            await WithDbAsync(async db => { await db.Owners.Where(o => o.PropertyId == s.HomeId).ExecuteUpdateAsync(u => u.SetProperty(o => o.Email, "")); });

        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId));

        Assert.Equal(state, Text(Entries(v)[0], "email"));
        Assert.Empty(Email.Sent);
        // What became of an email is the managers' business (FR-011).
        var seen = await GetJsonAsync(s.Resident, Mine($"/{Id(v)}"));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, Entries(seen)[0].GetProperty("email").ValueKind);
    }

    /// <summary>Four violations: one overdue, one the owner says is fixed, one open and one closed.</summary>
    private async Task<(Setup S, Guid Second)> ListedAsync()
    {
        var s = await SetupAsync();
        var second = await CreatePropertyAsync(s.CommunityId, "22 Harbor Court");
        await WithDbAsync(async db =>
        {
            await db.Properties.Where(p => p.Id == s.HomeId).ExecuteUpdateAsync(u => u.SetProperty(x => x.Address, "3 Harbor Court"));
            await db.Owners.Where(o => o.PropertyId == second).ExecuteUpdateAsync(u => u.SetProperty(o => o.FirstName, "Devon").SetProperty(o => o.LastName, "Achebe"));
        });
        await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId, "Trash bins", Day(0)));
        var boat = await RecordAsync(s.Manager, s.CommunityId, Violation(second, "Boat in driveway", Day(5)));
        await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId, "Fence", Day(9)));
        var closed = await RecordAsync(s.Manager, s.CommunityId, Violation(second, "Hedge", Day(3)));
        await WithDbAsync(async db =>
        {
            await db.Violations.Where(v => v.Id == Id(closed)).ExecuteUpdateAsync(u => u.SetProperty(v => v.Status, ViolationStatus.Closed));
            db.ViolationEvents.Add(new ViolationEvent
            {
                Id = Guid.NewGuid(), ViolationId = Id(boat), Number = 2, Kind = ViolationEventKind.Replied, AuthorUserId = s.ResidentId, AuthorName = "Devon",
                SaysFixed = true, CreatedAt = Clock.UtcNow,
            });
            await db.SaveChangesAsync();
        });
        Clock.UtcNow = Clock.UtcNow.AddDays(1);
        return (s, second);
    }

    // US1-AS6
    [Fact]
    public async Task TheList_ShowsOpenOnesSoonestFirst_WithSignsAndCounts()
    {
        var (s, _) = await ListedAsync();

        var list = await GetJsonAsync(s.Manager, Staff(s.CommunityId));

        var rows = list.GetProperty("items").EnumerateArray().Select(r => (Text(r, "title"), Text(r, "address"), Text(r, "ownerName"), Text(r, "status"),
            r.GetProperty("overdue").GetBoolean(), r.GetProperty("ownerSaysFixed").GetBoolean(), Text(r.GetProperty("lastEntry"), "kind")));
        Assert.Equal([
            ("Trash bins", "3 Harbor Court", "Pat Owner", "open", true, false, "recorded"),
            ("Boat in driveway", "22 Harbor Court", "Devon Achebe", "open", false, true, "replied"),
            ("Fence", "3 Harbor Court", "Pat Owner", "open", false, false, "recorded")], rows);
        var counts = list.GetProperty("counts");
        Assert.Equal((3, 1, 1, 1, 4), (counts.GetProperty("open").GetInt32(), counts.GetProperty("overdue").GetInt32(), counts.GetProperty("saysFixed").GetInt32(),
            counts.GetProperty("closed").GetInt32(), counts.GetProperty("all").GetInt32()));
    }

    // US1-AS6
    [Theory]
    [InlineData("filter=overdue", "Trash bins")]
    [InlineData("filter=saysFixed", "Boat in driveway")]
    [InlineData("filter=closed", "Hedge")]
    [InlineData("filter=all&sort=title", "Boat in driveway", "Fence", "Hedge", "Trash bins")]
    [InlineData("filter=open&sort=title&dir=desc", "Trash bins", "Fence", "Boat in driveway")]
    [InlineData("filter=all&dir=desc", "Fence", "Boat in driveway", "Hedge", "Trash bins")]
    [InlineData("filter=saysFixed&search=22 harbor", "Boat in driveway")]
    [InlineData("search=ACHEBE", "Boat in driveway")]
    [InlineData("search=fences&limit=1&offset=1", "Boat in driveway")]
    [InlineData("search=nothing")]
    public async Task TheList_FiltersSearchesSortsAndPages(string query, params string[] titles)
    {
        var (s, _) = await ListedAsync();
        Assert.Equal(titles, await TitlesAsync(s.Manager, Staff(s.CommunityId, $"?{query}")));
    }

    // US1-AS6
    [Fact]
    public async Task TheList_SortsByHome_TheWayPeopleCount_AndShows25AtATime()
    {
        var (s, _) = await ListedAsync();
        var homes = (await GetJsonAsync(s.Manager, Staff(s.CommunityId, "?sort=home"))).GetProperty("items").EnumerateArray().Select(r => Text(r, "address"));
        Assert.Equal(["3 Harbor Court", "3 Harbor Court", "22 Harbor Court"], homes);

        await WithDbAsync(async db =>
        {
            db.Violations.AddRange(Enumerable.Range(0, 30).Select(n => new Violation { Id = Guid.NewGuid(), CommunityId = s.CommunityId, PropertyId = s.HomeId, Title = $"Old {n}" }));
            await db.SaveChangesAsync();
        });
        var page = await GetJsonAsync(s.Manager, Staff(s.CommunityId));
        Assert.Equal((25, 33), (page.GetProperty("items").GetArrayLength(), page.GetProperty("total").GetInt32()));
        foreach (var bad in new[] { "filter=x", "sort=x", "dir=x", $"search={new string('a', 101)}" })
            await InvalidAsync(await s.Manager.GetAsync(Staff(s.CommunityId, $"?{bad}")), bad.Split('=')[0]);
    }

    // US1-AS7
    [Fact]
    public async Task ABoardMember_ReadsEverything_AndRecordsNothing()
    {
        var s = await SetupAsync();
        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId), ("front.jpg", Jpeg));

        var list = await GetJsonAsync(s.Board, Staff(s.CommunityId));
        Assert.Equal(("Fence needs repair", false), (Text(list.GetProperty("items")[0], "title"), list.GetProperty("canManage").GetBoolean()));
        Assert.True((await GetJsonAsync(s.Manager, Staff(s.CommunityId))).GetProperty("canManage").GetBoolean());
        var seen = await GetJsonAsync(s.Board, Staff(s.CommunityId, $"/{Id(v)}"));
        Assert.Equal((false, "sent"), (seen.GetProperty("canManage").GetBoolean(), Text(Entries(seen)[0], "email")));
        Assert.Equal(HttpStatusCode.OK, (await s.Board.GetAsync(Staff(s.CommunityId, $"/{Id(v)}/photos/{PhotoIds(v)[0]}"))).StatusCode);

        await RefusedAsync(await PostRecordAsync(s.Board, s.CommunityId, Violation(s.HomeId)), HttpStatusCode.Forbidden, "FORBIDDEN");
        Assert.Equal(1, await CountAsync(s.CommunityId));
    }

    public enum Outsider { Accountant, CompanyAdministrator, Resident, ManagerElsewhere }

    // US1-AS8, SC-002
    [Theory]
    [InlineData(Outsider.Accountant)]
    [InlineData(Outsider.CompanyAdministrator)]
    [InlineData(Outsider.Resident)]
    [InlineData(Outsider.ManagerElsewhere)]
    public async Task NobodyElse_MayListReadRecordOrOpenAPhoto(Outsider who)
    {
        var s = await SetupAsync();
        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId), ("front.jpg", Jpeg));
        var elsewhere = await SetupAsync();
        var client = who switch
        {
            Outsider.Accountant => await ClientForAsync((await CreateStaffAsync(s.CommunityId, CommunityRole.Accountant)).Email),
            Outsider.CompanyAdministrator => await ClientForAsync((await CreateCompanyAdminAsync(s.CompanyId)).Email),
            Outsider.Resident => s.Resident,
            _ => elsewhere.Manager,
        };

        foreach (var path in new[] { "", $"/{Id(v)}", $"/{Id(v)}/photos/{PhotoIds(v)[0]}" })
            await RefusedAsync(await client.GetAsync(Staff(s.CommunityId, path)), HttpStatusCode.Forbidden, "FORBIDDEN");
        await RefusedAsync(await PostRecordAsync(client, s.CommunityId, Violation(s.HomeId)), HttpStatusCode.Forbidden, "FORBIDDEN");
        Assert.Equal(1, await CountAsync(s.CommunityId));
    }

    // US1-AS8
    [Fact]
    public async Task AnotherCommunitysViolationOrPhoto_UnderMyOwnAddress_IsRefusedTheSameWay()
    {
        var s = await SetupAsync();
        var other = await SetupAsync();
        var mine = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId), ("front.jpg", Jpeg));
        var theirs = await RecordAsync(other.Manager, other.CommunityId, Violation(other.HomeId), ("front.jpg", Jpeg));

        foreach (var path in new[] { $"/{Id(theirs)}", $"/{Id(theirs)}/photos/{PhotoIds(theirs)[0]}", $"/{Id(mine)}/photos/{PhotoIds(theirs)[0]}" })
            await RefusedAsync(await s.Manager.GetAsync(Staff(s.CommunityId, path)), HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    // US1-AS9
    [Fact]
    public async Task ARetiredHome_OrACommunityThatIsntActive_TakesNoViolation()
    {
        var s = await SetupAsync();
        await SetStatusAsync(s.CommunityId, CommunityStatus.Onboarding);
        await RefusedAsync(await PostRecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId)), HttpStatusCode.Conflict, "COMMUNITY_NOT_ACTIVE");
        await SetStatusAsync(s.CommunityId, CommunityStatus.Archived);
        await RefusedAsync(await PostRecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId)), HttpStatusCode.Conflict, "COMMUNITY_ARCHIVED");
        await SetStatusAsync(s.CommunityId, CommunityStatus.Active);
        await WithDbAsync(async db => { await db.Properties.Where(p => p.Id == s.HomeId).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired)); });
        await RefusedAsync(await PostRecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId)), HttpStatusCode.Conflict, "HOME_RETIRED");
        Assert.Equal(0, await CountAsync(s.CommunityId));
        Assert.Empty(Email.Sent);
    }

    // SC-003's record of who opened what: no names, addresses or texts in the log.
    [Fact]
    public async Task TheLog_NamesIdsOnly()
    {
        var s = await SetupAsync();
        var v = await RecordAsync(s.Manager, s.CommunityId, Violation(s.HomeId), ("front.jpg", Jpeg));
        await s.Manager.GetAsync(Staff(s.CommunityId, $"/{Id(v)}/photos/{PhotoIds(v)[0]}"));

        var log = string.Join("\n", LogSink.Events.Select(e => e.RenderMessage()).Where(m => m.Contains(Id(v).ToString())));
        Assert.Contains("ViolationChange", log);
        Assert.Contains("ViolationPhotoAccess", log);
        foreach (var secret in new[] { "Fence", "panels", "CC&R", OwnerEmail(s.HomeId) }) Assert.DoesNotContain(secret, log);
    }
}
