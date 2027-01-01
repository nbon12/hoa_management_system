using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Homes;

/// <summary>038 US1: list, read, add and edit homes.</summary>
public class HomesTests(TestDatabaseFixture fixture) : HomesTestBase(fixture)
{
    // US1-AS1
    [Fact]
    public async Task ANewCommunity_HasNoHomes()
    {
        var s = await SetupAsync(CommunityStatus.Onboarding);

        var page = await ListAsync(s.Manager, s.CommunityId);

        Assert.Empty(Addresses(page));
        Assert.Equal([0, 0, 0, 0], Counts(page));
        Assert.True(page.GetProperty("canWrite").GetBoolean());
    }

    // US1, Independent Test
    [Fact]
    public async Task AHome_CanBeAdded_FoundByItsOwnersEmail_AndCorrected()
    {
        var s = await SetupAsync(CommunityStatus.Onboarding);
        Assert.Empty(Addresses(await ListAsync(s.Manager, s.CommunityId)));

        await AddHomeAsync(s.Manager, s.CommunityId, Home("12 Lantern Way", email: "maya@example.com", dues: 185m));
        var found = (await ListAsync(s.Manager, s.CommunityId, "?search=maya@example.com")).GetProperty("items").EnumerateArray().Single();
        var edit = await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{found.GetProperty("homeId").GetGuid()}"), new { monthlyDues = 200m });

        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        var listed = (await ListAsync(s.Manager, s.CommunityId)).GetProperty("items").EnumerateArray().Single();
        Assert.Equal(("12 Lantern Way", 200m), (listed.GetProperty("address").GetString(), listed.GetProperty("monthlyDues").GetDecimal()));
    }

    // US1-AS2, FR-003
    [Fact]
    public async Task AddingAHome_SavesItAndItsOwner_InThatCommunityOnly()
    {
        var s = await SetupAsync(CommunityStatus.Onboarding);
        var other = await CreateCommunityInAsync(s.CompanyId);

        var res = await s.Manager.PostAsJsonAsync(Homes(s.CommunityId), new
        {
            address = "3 Harbor  Court, Unit B", city = "Cary", state = "nc", zip = "275131234", ownerName = "Juniper Holdings LLC",
            secondOwner = "Ana Lindqvist", ownerEmail = "office@juniper.example.com", monthlyDues = 240.50m, dueDay = 15,
        });

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var homeId = (await JsonAsync(res)).GetProperty("homeId").GetGuid();
        var listed = (await ListAsync(s.Manager, s.CommunityId)).GetProperty("items").EnumerateArray().Single();
        Assert.Equal(("3 Harbor Court, Unit B", "NC", "27513-1234"),
            (listed.GetProperty("address").GetString(), listed.GetProperty("state").GetString(), listed.GetProperty("zip").GetString()));
        Assert.Equal(("Juniper Holdings LLC", "Ana Lindqvist", "office@juniper.example.com"),
            (listed.GetProperty("ownerName").GetString(), listed.GetProperty("secondOwner").GetString(), listed.GetProperty("ownerEmail").GetString()));
        Assert.Equal((240.50m, 15, "NoResident"),
            (listed.GetProperty("monthlyDues").GetDecimal(), listed.GetProperty("dueDay").GetInt32(), listed.GetProperty("access").GetString()));

        var saved = await WithDbAsync(db => db.Properties.AsNoTracking().Include(p => p.Owner).Include(p => p.DirectoryFields).SingleAsync(p => p.Id == homeId));
        Assert.Equal(s.CommunityId, saved.CommunityId);
        Assert.Equal((2886m, 0m, 0m, PropertyStatuses.Active), (saved.AnnualAssessment, saved.LateFeeAmount, saved.FinanceChargeRate, saved.Status));
        Assert.Matches("^H-[2-9B-Z]{8}$", saved.AccountNumber);
        Assert.Equal(["address", "email", "name", "phone"], saved.DirectoryFields.Select(f => f.FieldKey).Order());
        Assert.DoesNotContain(saved.DirectoryFields, f => f.Shared);
        Assert.False(await WithDbAsync(db => db.Properties.AnyAsync(p => p.CommunityId == other)));
    }

    // US1-AS3
    [Fact]
    public async Task TheList_IsPaged_InNaturalAddressOrder_WithAccessAndCounts()
    {
        var s = await SetupAsync();
        var homes = new List<Guid>();
        foreach (var n in Enumerable.Range(1, 30).Reverse())
            homes.Add(await CreatePropertyAsync(s.CommunityId, $"{n} Elm St"));
        var (withResident, invited, expired, retired) = (homes[0], homes[1], homes[2], homes[3]); // 30, 29, 28, 27 Elm St
        await CreateResidentAsync(withResident);
        await InsertResidencyInvitationAsync(s.CompanyId, s.CommunityId, invited, "a@example.com", s.ManagerId, InvitationState.Pending);
        await InsertResidencyInvitationAsync(s.CompanyId, s.CommunityId, expired, "b@example.com", s.ManagerId, InvitationState.Pending);
        await WithDbAsync(db => db.Invitations.Where(i => i.PropertyId == expired).ExecuteUpdateAsync(u => u.SetProperty(i => i.ExpiresAt, Clock.UtcNow.AddHours(-1))));
        await WithDbAsync(db => db.Properties.Where(p => p.Id == retired).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired)));

        var first = await ListAsync(s.Manager, s.CommunityId);
        var second = await ListAsync(s.Manager, s.CommunityId, "?offset=25");

        Assert.Equal((29, 25), (first.GetProperty("total").GetInt32(), first.GetProperty("limit").GetInt32()));
        Assert.Equal(Enumerable.Range(1, 25).Select(n => $"{n} Elm St"), Addresses(first));
        Assert.Equal(["26 Elm St", "28 Elm St", "29 Elm St", "30 Elm St"], Addresses(second));
        Assert.Equal(["NoResident", "InvitationExpired", "Invited", "HasAccess"],
            second.GetProperty("items").EnumerateArray().Select(h => h.GetProperty("access").GetString()));
        Assert.Equal([29, 27, 1, 1], Counts(first));
        Assert.Equal(27, (await ListAsync(s.Manager, s.CommunityId, "?filter=noResident")).GetProperty("total").GetInt32());
        Assert.Equal(["29 Elm St"], Addresses(await ListAsync(s.Manager, s.CommunityId, "?filter=invited")));
        Assert.Equal(["27 Elm St"], Addresses(await ListAsync(s.Manager, s.CommunityId, "?filter=retired")));
        Assert.Equal(["30 Elm St", "29 Elm St"], Addresses(await ListAsync(s.Manager, s.CommunityId, "?dir=desc&limit=2")));
    }

    // US1-AS4
    [Theory]
    [InlineData("LANTERN", new[] { "2 Lantern Way", "10 Lantern Way" })]
    [InlineData("theo and", new[] { "10 Lantern Way" })]
    [InlineData("Raman", new[] { "4 Harbor Court" })]
    [InlineData("MAYA@example", new[] { "2 Lantern Way" })]
    [InlineData("nobody", new string[0])]
    public async Task Search_FindsByAddressOwnerAndEmail_AndLeavesTheCountsAlone(string search, string[] expected)
    {
        var s = await SetupAsync();
        await AddHomeAsync(s.Manager, s.CommunityId, Home("10 Lantern Way", "Theo and Ana Lindqvist", null));
        await AddHomeAsync(s.Manager, s.CommunityId, Home("2 Lantern Way", "Maya Ortiz", "maya@example.com"));
        await AddHomeAsync(s.Manager, s.CommunityId, new
        {
            address = "4 Harbor Court", city = "Cary", state = "NC", zip = "27513", ownerName = "Juniper Holdings LLC", secondOwner = "Priya Raman",
            monthlyDues = 1m, dueDay = 1,
        });

        var page = await ListAsync(s.Manager, s.CommunityId, $"?search={Uri.EscapeDataString(search)}");

        Assert.Equal(expected, Addresses(page));
        Assert.Equal([3, 3, 0, 0], Counts(page));
    }

    [Fact]
    public async Task TheList_SortsByOwner_BothWays()
    {
        var s = await SetupAsync();
        foreach (var (address, owner) in new[] { ("1 A St", "Zed Young"), ("2 A St", "amy Bell"), ("3 A St", "Maya Ortiz") })
            await AddHomeAsync(s.Manager, s.CommunityId, Home(address, owner));

        Assert.Equal(["2 A St", "3 A St", "1 A St"], Addresses(await ListAsync(s.Manager, s.CommunityId, "?sort=owner")));
        Assert.Equal(["1 A St", "3 A St", "2 A St"], Addresses(await ListAsync(s.Manager, s.CommunityId, "?sort=owner&dir=desc")));
    }

    [Theory]
    [InlineData("?filter=all", "filter")]
    [InlineData("?sort=dues", "sort")]
    [InlineData("?dir=up", "dir")]
    [InlineData("?search=LONG", "search")]
    public async Task AnUnknownListOption_IsRefused(string query, string field)
    {
        var s = await SetupAsync();

        var res = await s.Manager.GetAsync(Homes(s.CommunityId, query.Replace("LONG", new string('a', 101))));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal(field, (await JsonAsync(res)).GetProperty("errors")[0].GetProperty("field").GetString());
    }

    // US1-AS5, FR-005
    [Fact]
    public async Task AnEdit_ChangesOnlyWhatWasSent_AndResidentsSeeIt()
    {
        var s = await SetupAsync();
        var homeId = await AddHomeAsync(s.Manager, s.CommunityId, Home());
        var (residentId, residentEmail) = await CreateResidentAsync(homeId);
        var before = await WithDbAsync(db => db.Properties.AsNoTracking().Include(p => p.Owner).SingleAsync(p => p.Id == homeId));

        var res = await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{homeId}"), new { monthlyDues = 200m, dueDay = 5 });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("HasAccess", (await JsonAsync(res)).GetProperty("access").GetString());
        var after = await WithDbAsync(db => db.Properties.AsNoTracking().Include(p => p.Owner).SingleAsync(p => p.Id == homeId));
        Assert.Equal((200m, 2400m, 5), (after.MonthlyAssessment, after.AnnualAssessment, after.AssessmentDueDay));
        Assert.Equal(200m, (await ListAsync(s.Manager, s.CommunityId)).GetProperty("items")[0].GetProperty("monthlyDues").GetDecimal());
        Assert.Equal((before.Address, before.City, before.Zip, before.AccountNumber, before.Status), (after.Address, after.City, after.Zip, after.AccountNumber, after.Status));
        Assert.Equal((before.Owner!.Id, before.Owner.FirstName, before.Owner.Email, before.Owner.UpdatedAt),
            (after.Owner!.Id, after.Owner.FirstName, after.Owner.Email, after.Owner.UpdatedAt));
        using var resident = await ClientForAsync(residentEmail);
        var seen = await JsonAsync(await resident.GetAsync("/api/v1/property"));
        Assert.Equal((200m, 5), (seen.GetProperty("monthlyAssessment").GetDecimal(), seen.GetProperty("assessmentDueDay").GetInt32()));

        var owner = await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{homeId}"), new
        {
            address = "14 Lantern Way", city = "Apex", state = "SC", zip = "29401", ownerName = "Priya Raman", secondOwner = "Sam Raman", ownerEmail = "priya@example.com",
        });
        var changed = await JsonAsync(owner);
        Assert.Equal("14 Lantern Way|Apex|SC|29401|Priya Raman|Sam Raman|priya@example.com", string.Join('|',
            new[] { "address", "city", "state", "zip", "ownerName", "secondOwner", "ownerEmail" }.Select(f => changed.GetProperty(f).GetString())));

        var residentsView = await JsonAsync(await resident.GetAsync("/api/v1/property"));
        var residentsOwner = await JsonAsync(await resident.GetAsync("/api/v1/property/owner"));
        Assert.Equal(("14 Lantern Way", "Apex", "29401"), (residentsView.GetProperty("address").GetString(), residentsView.GetProperty("city").GetString(), residentsView.GetProperty("zip").GetString()));
        Assert.Equal(("Priya", "Raman", "priya@example.com"), (residentsOwner.GetProperty("firstName").GetString(), residentsOwner.GetProperty("lastName").GetString(), residentsOwner.GetProperty("email").GetString()));

        var cleared = await JsonAsync(await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{homeId}"), new { secondOwner = "", ownerEmail = "" }));
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null, "Priya Raman"),
            (cleared.GetProperty("secondOwner").ValueKind, cleared.GetProperty("ownerEmail").ValueKind, cleared.GetProperty("ownerName").GetString()));
    }

    [Fact]
    public async Task AHomeWithNoOwner_GetsOneWhenItIsEdited()
    {
        var s = await SetupAsync();
        var homeId = await CreatePropertyAsync(s.CommunityId, "1 Old Rd");
        await WithDbAsync(db => db.Owners.Where(o => o.PropertyId == homeId).ExecuteDeleteAsync());

        var untouched = await JsonAsync(await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{homeId}"), new { dueDay = 2 }));
        var emailOnly = await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{homeId}"), new { ownerEmail = "maya@example.com" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, emailOnly.StatusCode);
        Assert.Equal("ownerName", (await JsonAsync(emailOnly)).GetProperty("errors")[0].GetProperty("field").GetString());
        var named = await JsonAsync(await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{homeId}"), new { ownerName = "Maya Ortiz" }));

        Assert.Equal("", untouched.GetProperty("ownerName").GetString());
        Assert.Equal("Maya Ortiz", named.GetProperty("ownerName").GetString());
    }

    // FR-001
    [Fact]
    public async Task APage_HasAtMost100Homes()
    {
        var s = await SetupAsync();
        Assert.Equal(100, (await ListAsync(s.Manager, s.CommunityId, "?limit=101")).GetProperty("limit").GetInt32());
    }

    // Edge case: "The owner is a company, or has one name".
    [Fact]
    public async Task AnOwnerWithOneName_IsShownAsTyped_ToTheManagerAndTheResident()
    {
        var s = await SetupAsync();
        var homeId = await AddHomeAsync(s.Manager, s.CommunityId, Home(owner: "Cher"));
        using var resident = await ClientForAsync((await CreateResidentAsync(homeId)).Email);

        var listed = (await ListAsync(s.Manager, s.CommunityId)).GetProperty("items")[0];
        var owner = await JsonAsync(await resident.GetAsync("/api/v1/property/owner"));
        var patch = await resident.PatchAsJsonAsync("/api/v1/property/owner", new { paperlessStatements = true });

        Assert.Equal("Cher", listed.GetProperty("ownerName").GetString());
        Assert.Equal(("Cher", ""), (owner.GetProperty("firstName").GetString(), owner.GetProperty("lastName").GetString()));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
    }

    // US1-AS6
    [Theory]
    [InlineData("address", "")]
    [InlineData("state", "N.C.")]
    [InlineData("dueDay", 29)]
    [InlineData("monthlyDues", -1)]
    [InlineData("ownerEmail", "maya.example.com")]
    public async Task AWrongField_IsNamed_AndNothingIsSaved(string field, object value)
    {
        var s = await SetupAsync();
        var homeId = await AddHomeAsync(s.Manager, s.CommunityId, Home("1 Good St"));
        var body = new Dictionary<string, object?>
        {
            ["address"] = "2 Good St", ["city"] = "Cary", ["state"] = "NC", ["zip"] = "27513", ["ownerName"] = "Maya Ortiz", ["monthlyDues"] = 185, ["dueDay"] = 1,
            [field] = value,
        };

        var add = await s.Manager.PostAsJsonAsync(Homes(s.CommunityId), body);
        var edit = await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{homeId}"), body);

        foreach (var res in new[] { add, edit })
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
            var error = Assert.Single((await JsonAsync(res)).GetProperty("errors").EnumerateArray());
            Assert.Equal(field, error.GetProperty("field").GetString());
        }
        Assert.Equal(["1 Good St"], Addresses(await ListAsync(s.Manager, s.CommunityId)));
    }

    [Fact]
    public async Task EveryProblem_IsReportedAtOnce()
    {
        var s = await SetupAsync();

        var res = await s.Manager.PostAsJsonAsync(Homes(s.CommunityId), new { });

        Assert.Equal(["address", "city", "state", "zip", "ownerName", "monthlyDues", "dueDay"],
            (await JsonAsync(res)).GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()));
    }

    // US1-AS7, FR-004
    [Fact]
    public async Task AnAddressThatIsAlreadyAHome_IsRefused_WhenAddingAndWhenEditing()
    {
        var s = await SetupAsync();
        await AddHomeAsync(s.Manager, s.CommunityId, Home("12 Lantern Way"));
        var other = await AddHomeAsync(s.Manager, s.CommunityId, Home("14 Lantern Way"));

        var add = await s.Manager.PostAsJsonAsync(Homes(s.CommunityId), Home("12  lantern way."));
        var edit = await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{other}"), new { address = "12  lantern way." });
        var itself = await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{other}"), new { address = "14 LANTERN Way" });
        var otherZip = await s.Manager.PostAsJsonAsync(Homes(s.CommunityId), Home("12 Lantern Way", zip: "27514"));

        var moved = await AddHomeAsync(s.Manager, s.CommunityId, Home("14 Lantern Way", zip: "27515"));
        var zipOnly = await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{moved}"), new { zip = "27513" });
        Assert.Equal((HttpStatusCode.Conflict, "HOME_EXISTS"), (zipOnly.StatusCode, await CodeAsync(zipOnly)));

        foreach (var res in new[] { add, edit })
        {
            Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
            var body = await JsonAsync(res);
            Assert.Equal("HOME_EXISTS", body.GetProperty("code").GetString());
            Assert.Equal($"12 Lantern Way is already a home in {s.Name}.", body.GetProperty("message").GetString());
        }
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Created), (itself.StatusCode, otherZip.StatusCode));
        Assert.Equal(["12 Lantern Way", "12 Lantern Way", "14 Lantern Way", "14 LANTERN Way"], Addresses(await ListAsync(s.Manager, s.CommunityId)));
    }

    // FR-004, edge case "two managers at once"
    [Fact]
    public async Task TheSameAddressTwiceAtOnce_IsAddedOnce()
    {
        var s = await SetupAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => s.Manager.PostAsJsonAsync(Homes(s.CommunityId), Home())));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(4, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Single(Addresses(await ListAsync(s.Manager, s.CommunityId)));
    }

    public enum Route { List, Detail, Add, Edit }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, Route route, Guid community, Guid home) => route switch
    {
        Route.List => client.GetAsync(Homes(community)),
        Route.Detail => client.GetAsync(Homes(community, $"/{home}")),
        Route.Add => client.PostAsJsonAsync(Homes(community), Home("99 Intruder Rd")),
        _ => client.PatchAsJsonAsync(Homes(community, $"/{home}"), new { ownerName = "Mallory", monthlyDues = 1m }),
    };

    private Task<string> SnapshotAsync(Guid community) => WithDbAsync(async db => JsonSerializer.Serialize(
        await db.Properties.AsNoTracking().Where(p => p.CommunityId == community).OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.Address, p.MonthlyAssessment, p.Status, p.Owner!.FirstName, p.Owner.LastName, p.Owner.Email }).ToListAsync()));

    // US1-AS8, SC-004
    [Theory]
    [InlineData(Route.List)]
    [InlineData(Route.Detail)]
    [InlineData(Route.Add)]
    [InlineData(Route.Edit)]
    public async Task AManagerOfAnotherCommunity_GetsTheSame403_AsForOneThatDoesntExist(Route route)
    {
        var a = await SetupAsync();
        var b = await CreateCommunityInAsync(a.CompanyId);
        var homeInB = await CreatePropertyAsync(b);
        var before = await SnapshotAsync(b);

        var inB = await SendAsync(a.Manager, route, b, homeInB);
        var missingCommunity = await SendAsync(a.Manager, route, Guid.NewGuid(), homeInB);
        var bsHomeUnderA = await SendAsync(a.Manager, route, a.CommunityId, homeInB);
        var missingHome = await SendAsync(a.Manager, route, a.CommunityId, Guid.NewGuid());

        var expected = await missingCommunity.Content.ReadAsStringAsync();
        Assert.Equal("FORBIDDEN", await CodeAsync(missingCommunity));
        foreach (var res in route is Route.List or Route.Add ? new[] { inB, missingCommunity } : new[] { inB, missingCommunity, bsHomeUnderA, missingHome })
        {
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            Assert.Equal(expected, await res.Content.ReadAsStringAsync());
        }
        Assert.Equal(before, await SnapshotAsync(b));
    }

    // US1-AS9
    [Theory]
    [CombinatorialRoles]
    public async Task OnlyManagers_MaySeeOrChangeHomes(CommunityRole role, Route route)
    {
        var community = await CreateCommunityInAsync(await CreateCompanyAsync());
        var home = await CreatePropertyAsync(community);
        var email = role == CommunityRole.Resident ? (await CreateResidentAsync(home)).Email : (await CreateStaffAsync(community, role)).Email;
        using var caller = await ClientForAsync(email);
        var before = await SnapshotAsync(community);

        var res = await SendAsync(caller, route, community, home);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("FORBIDDEN", await CodeAsync(res));
        Assert.Equal(before, await SnapshotAsync(community));
    }

    private sealed class CombinatorialRolesAttribute : Xunit.Sdk.DataAttribute
    {
        public override IEnumerable<object[]> GetData(System.Reflection.MethodInfo testMethod) =>
            from role in new[] { CommunityRole.BoardMember, CommunityRole.Accountant, CommunityRole.Resident }
            from route in Enum.GetValues<Route>()
            select new object[] { role, route };
    }

    // US1-AS10. The writes are in ArchivedCommunityWritesTheoryTests, "home add" and "home edit".
    [Fact]
    public async Task InAnArchivedCommunity_ACompanyAdministratorSeesTheHomes_ReadOnly()
    {
        var companyId = await CreateCompanyAsync();
        var community = await CreateCommunityInAsync(companyId, CommunityStatus.Archived);
        var home = await CreatePropertyAsync(community, "1 Old Rd");
        using var admin = await ClientForAsync((await CreateCompanyAdminAsync(companyId)).Email);

        var page = await ListAsync(admin, community);
        var detail = await JsonAsync(await admin.GetAsync(Homes(community, $"/{home}")));

        Assert.Equal(["1 Old Rd"], Addresses(page));
        Assert.False(page.GetProperty("canWrite").GetBoolean());
        Assert.False(detail.GetProperty("canWrite").GetBoolean());
        foreach (var route in new[] { Route.Add, Route.Edit })
        {
            var res = await SendAsync(admin, route, community, home);
            Assert.Equal((HttpStatusCode.Conflict, "COMMUNITY_ARCHIVED"), (res.StatusCode, await CodeAsync(res)));
        }
    }

    // Authorization requirement: 030 FR-003 keeps balances from Company Administrators.
    [Fact]
    public async Task TheBalance_IsShownToTheManager_AndNotToACompanyAdministrator()
    {
        var s = await SetupAsync();
        var home = await CreatePropertyAsync(s.CommunityId);
        await CreateAutopayAsync(home, null);
        await InsertResidencyInvitationAsync(s.CompanyId, s.CommunityId, home, "a@example.com", s.ManagerId, InvitationState.Pending);
        await WithDbAsync(async db =>
        {
            db.LedgerEntries.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(), PropertyId = home, Sequence = 1, EntryDate = Today, Description = "Dues", ChargeAmount = 20m, RunningBalance = 20m,
                EntryType = LedgerEntryType.RegularAssessment,
            });
            await db.SaveChangesAsync();
        });
        using var admin = await ClientForAsync((await CreateCompanyAdminAsync(s.CompanyId)).Email);

        var manager = await JsonAsync(await s.Manager.GetAsync(Homes(s.CommunityId, $"/{home}")));
        var administrator = await JsonAsync(await admin.GetAsync(Homes(s.CommunityId, $"/{home}")));

        Assert.Equal((20m, true, 1), (manager.GetProperty("balance").GetDecimal(), manager.GetProperty("autopay").GetBoolean(), manager.GetProperty("openInvitations").GetInt32()));
        Assert.Equal(JsonValueKind.Null, administrator.GetProperty("balance").ValueKind);
        Assert.True(administrator.GetProperty("canWrite").GetBoolean());
    }

    // US1-AS11
    [Fact]
    public async Task ANewHomesResident_CanUseEveryPageThatShowsTheHome()
    {
        var s = await SetupAsync();
        var homeId = await AddHomeAsync(s.Manager, s.CommunityId, Home());
        using var resident = await ClientForAsync((await CreateResidentAsync(homeId)).Email);
        using var neighbor = await ClientForAsync((await CreateResidentAsync(await AddHomeAsync(s.Manager, s.CommunityId, Home("14 Lantern Way", "Priya Raman")))).Email);

        var property = await JsonAsync(await resident.GetAsync("/api/v1/property"));
        var owner = await JsonAsync(await resident.GetAsync("/api/v1/property/owner"));
        var fields = await JsonAsync(await resident.GetAsync("/api/v1/property/directory-fields"));
        var dashboard = await resident.GetAsync("/api/v1/dashboard");

        Assert.Equal(("12 Lantern Way", 185m, 15), (property.GetProperty("address").GetString(), property.GetProperty("monthlyAssessment").GetDecimal(), property.GetProperty("assessmentDueDay").GetInt32()));
        Assert.Equal(("Maya", "Ortiz", "maya@example.com"), (owner.GetProperty("firstName").GetString(), owner.GetProperty("lastName").GetString(), owner.GetProperty("email").GetString()));
        Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
        var summary = await JsonAsync(dashboard);
        Assert.Equal((0m, "15"), (summary.GetProperty("currentBalance").GetDecimal(), summary.GetProperty("balanceDueDate").GetString()![^2..]));
        Assert.Equal(4, fields.GetArrayLength());
        Assert.All(fields.EnumerateArray(), f => Assert.False(f.GetProperty("shared").GetBoolean()));
        Assert.Equal(0, (await JsonAsync(await neighbor.GetAsync("/api/v1/community/directory"))).GetProperty("neighbors").GetArrayLength());

        (await resident.PatchAsJsonAsync("/api/v1/property/directory-fields/name", new { shared = true })).EnsureSuccessStatusCode();
        Assert.Equal("Maya Ortiz", (await JsonAsync(await neighbor.GetAsync("/api/v1/community/directory"))).GetProperty("neighbors")[0].GetProperty("name").GetString());
    }

    // Security and abuse controls: who did what, without personal data.
    [Fact]
    public async Task ChangesAndReads_AreLogged_WithoutPersonalData()
    {
        var s = await SetupAsync();
        var homeId = await AddHomeAsync(s.Manager, s.CommunityId, Home("77 Private Rd", "Quillon Vexley", "quillon@example.com"));
        await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{homeId}"), new { address = "78 Private Rd", dueDay = 15 });
        await ListAsync(s.Manager, s.CommunityId);

        var mine = LogSink.JsonLines.Where(l => l.Contains(s.CommunityId.ToString())).ToList();

        Assert.Contains(mine, l => l.Contains("HomeChange") && l.Contains("Added") && l.Contains(homeId.ToString()));
        Assert.Contains(mine, l => l.Contains("HomeChange") && l.Contains("Edited") && l.Contains("address") && !l.Contains("dueDay"));
        Assert.Contains(mine, l => l.Contains("BoardAssociationDataAccess") && l.Contains("communities/homes"));
        Assert.DoesNotContain(mine, l => l.Contains("Private Rd") || l.Contains("Quillon") || l.Contains("quillon"));
    }
}
