using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Board;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Homes;

/// <summary>038 US2: a file of homes is checked, then saved as a whole or not at all.</summary>
public class HomeImportEndpointTests(TestDatabaseFixture fixture) : HomesTestBase(fixture)
{
    private const string Header = "Address,City,State,ZIP,Owner,Second owner,Owner email,Monthly dues,Due day\n";

    private static string Row(int n, int dueDay = 1) => $"{n} Elm St,Cary,NC,27513,Owner Number{n},,owner{n}@example.com,185,{dueDay}\n";

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, Guid community, string rest, byte[] file, string name = "homes.csv") =>
        client.PostAsync(Homes(community, rest), new MultipartFormDataContent { { new ByteArrayContent(file), "file", name } });

    private static Task<HttpResponseMessage> CheckAsync(HttpClient client, Guid community, string text) =>
        SendAsync(client, community, "/import/check", Encoding.UTF8.GetBytes(text));

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, Guid community, string text) =>
        SendAsync(client, community, "/import", Encoding.UTF8.GetBytes(text));

    private static string TemplateText()
    {
        var repo = BoardScopeEnforcementStaticAnalysisTests.LocateFeaturesDirectory().Parent!.Parent!.FullName;
        return File.ReadAllText(Path.Combine(repo, "neko-hoa", "src", "assets", "homes-template.csv"));
    }

    // US2-AS1. That the page links to this file is in homes-import.component.spec.ts.
    [Fact]
    public async Task TheTemplate_HasExactlyTheImportsColumns_AndPassesOnceARowIsFilledIn()
    {
        var s = await SetupAsync();
        var template = TemplateText();

        Assert.Equal(string.Join(',', HomeImport.Columns.Select(c => c.Name)), template.TrimStart('\uFEFF').Trim());
        var check = await JsonAsync(await CheckAsync(s.Manager, s.CommunityId, template.TrimEnd() + "\n" + Row(1)));
        Assert.Equal((1, 0), (check.GetProperty("count").GetInt32(), check.GetProperty("errors").GetArrayLength()));
    }

    // US2-AS2
    [Fact]
    public async Task AGoodFile_IsPreviewedWithoutSaving_ThenSavedWhole()
    {
        var s = await SetupAsync(CommunityStatus.Onboarding);
        var file = Header + Row(1) + Row(2) + Row(3);

        var check = await CheckAsync(s.Manager, s.CommunityId, file);

        Assert.Equal(HttpStatusCode.OK, check.StatusCode);
        var body = await JsonAsync(check);
        Assert.Equal(("homes.csv", 3, 3), (body.GetProperty("fileName").GetString(), body.GetProperty("count").GetInt32(), body.GetProperty("preview").GetArrayLength()));
        Assert.Equal("1 Elm St, Cary, NC 27513", body.GetProperty("preview")[0].GetProperty("values")[0].GetString());
        Assert.Empty(Addresses(await ListAsync(s.Manager, s.CommunityId)));

        var save = await SaveAsync(s.Manager, s.CommunityId, file);

        Assert.Equal((HttpStatusCode.Created, 3), (save.StatusCode, (await JsonAsync(save)).GetProperty("added").GetInt32()));
        var page = await ListAsync(s.Manager, s.CommunityId);
        Assert.Equal(["1 Elm St", "2 Elm St", "3 Elm St"], Addresses(page));
        Assert.Equal(("Owner Number2", "owner2@example.com"), (page.GetProperty("items")[1].GetProperty("ownerName").GetString(), page.GetProperty("items")[1].GetProperty("ownerEmail").GetString()));
        Assert.Equal(3, await WithDbAsync(db => db.Properties.Where(p => p.CommunityId == s.CommunityId).Select(p => p.AccountNumber).Distinct().CountAsync()));
        Assert.Contains(LogSink.JsonLines, l => l.Contains("HomesImported") && l.Contains(s.CommunityId.ToString()) && l.Contains("\"Count\":3"));
        Assert.DoesNotContain(LogSink.JsonLines, l => l.Contains("owner2@example.com") || l.Contains("Number2"));
    }

    // US2-AS3, SC-003: the chunk's "a file with one bad row saves nothing and names the row".
    [Fact]
    public async Task OneBadRow_SavesNothing_AndIsNamed()
    {
        var s = await SetupAsync();
        await AddHomeAsync(s.Manager, s.CommunityId, Home("99 Elm St"));
        var file = Header + Row(1) + Row(2, dueDay: 31) + Row(3);

        var check = await CheckAsync(s.Manager, s.CommunityId, file);
        var save = await SaveAsync(s.Manager, s.CommunityId, file);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity), (check.StatusCode, save.StatusCode));
        var refused = await JsonAsync(save);
        Assert.Equal("IMPORT_HAS_ERRORS", refused.GetProperty("code").GetString());
        foreach (var body in new[] { await JsonAsync(check), refused.GetProperty("check") })
        {
            Assert.Equal((0, 0), (body.GetProperty("count").GetInt32(), body.GetProperty("preview").GetArrayLength()));
            var error = Assert.Single(body.GetProperty("errors").EnumerateArray());
            Assert.Equal((3, "Due day", "31", "Due day must be 1 to 28."),
                (error.GetProperty("row").GetInt32(), error.GetProperty("column").GetString(), error.GetProperty("value").GetString(), error.GetProperty("message").GetString()));
        }
        Assert.Equal(["99 Elm St"], Addresses(await ListAsync(s.Manager, s.CommunityId)));
    }

    // US2-AS4
    [Fact]
    public async Task ARepeatedAddressInTheFile_SavesNothing()
    {
        var s = await SetupAsync();

        var save = await SaveAsync(s.Manager, s.CommunityId, Header + Row(1) + Row(2) + Row(1));

        var error = Assert.Single((await JsonAsync(save)).GetProperty("check").GetProperty("errors").EnumerateArray());
        Assert.Equal((4, "This address is also in row 2."), (error.GetProperty("row").GetInt32(), error.GetProperty("message").GetString()));
        Assert.Empty(Addresses(await ListAsync(s.Manager, s.CommunityId)));
    }

    // US2-AS8
    [Fact]
    public async Task AHomeAddedAfterTheCheck_RefusesTheSave_AndNothingFromTheFileIsSaved()
    {
        var s = await SetupAsync();
        var file = Header + Row(1) + Row(2);
        Assert.Equal(2, (await JsonAsync(await CheckAsync(s.Manager, s.CommunityId, file))).GetProperty("count").GetInt32());
        await AddHomeAsync(s.Manager, s.CommunityId, Home("2 ELM St."));

        var save = await SaveAsync(s.Manager, s.CommunityId, file);

        // US2-AS4: a new check names the home too.
        var again = await JsonAsync(await CheckAsync(s.Manager, s.CommunityId, file));
        Assert.Equal((0, $"This is already a home in {s.Name}."), (again.GetProperty("count").GetInt32(), again.GetProperty("errors")[0].GetProperty("message").GetString()));
        var error = Assert.Single((await JsonAsync(save)).GetProperty("check").GetProperty("errors").EnumerateArray());
        Assert.Equal((3, "Address", $"This is already a home in {s.Name}."),
            (error.GetProperty("row").GetInt32(), error.GetProperty("column").GetString(), error.GetProperty("message").GetString()));
        Assert.Equal(["2 ELM St."], Addresses(await ListAsync(s.Manager, s.CommunityId)));
    }

    // Edge case: the save request is sent twice.
    [Fact]
    public async Task TheSameFileSavedTwiceAtOnce_IsSavedOnce()
    {
        var s = await SetupAsync();
        var file = Header + Row(1) + Row(2);

        var results = await Task.WhenAll(SaveAsync(s.Manager, s.CommunityId, file), SaveAsync(s.Manager, s.CommunityId, file));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.UnprocessableEntity], results.Select(r => r.StatusCode).Order());
        Assert.Equal(["1 Elm St", "2 Elm St"], Addresses(await ListAsync(s.Manager, s.CommunityId)));
    }

    // US2-AS5
    [Fact]
    public async Task AMisspelledColumn_IsNamed_AndNothingIsSaved()
    {
        var s = await SetupAsync();

        var save = await SaveAsync(s.Manager, s.CommunityId, Header.Replace("Due day", "Due date") + Row(1));

        Assert.Equal(["Due date", "Due day"],
            (await JsonAsync(save)).GetProperty("check").GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("column").GetString()));
        Assert.Empty(Addresses(await ListAsync(s.Manager, s.CommunityId)));
    }

    public static TheoryData<string, string, string> Unusable => new()
    {
        { "homes.xlsx", Header + Row(1), "isn't a CSV" },
        { "homes.csv", "PK\0\0 not text", "isn't a CSV" },
        { "homes.csv", "", "empty" },
        { "homes.csv", Header, "no homes" },
        { "homes.csv", new string('a', HomeImport.MaxBytes + 1), "larger than 2 MB" },
        { "homes.csv", Header + string.Concat(Enumerable.Range(1, 2001).Select(n => Row(n))), "more than 2,000 homes" },
    };

    // US2-AS6
    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task AFileThatCantBeUsed_IsRefusedWithTheRuleItBreaks(string name, string text, string part)
    {
        var s = await SetupAsync();

        foreach (var rest in new[] { "/import/check", "/import" })
        {
            var res = await SendAsync(s.Manager, s.CommunityId, rest, Encoding.UTF8.GetBytes(text), name);
            var body = await JsonAsync(res);
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "VALIDATION_ERROR"), (res.StatusCode, body.GetProperty("code").GetString()));
            Assert.Contains(part, body.GetProperty("message").GetString());
        }
        Assert.Empty(Addresses(await ListAsync(s.Manager, s.CommunityId)));
    }

    [Fact]
    public async Task ARequestWithNoFile_IsRefused()
    {
        var s = await SetupAsync();
        var json = await s.Manager.PostAsJsonAsync(Homes(s.CommunityId, "/import"), new { });
        var empty = await s.Manager.PostAsync(Homes(s.CommunityId, "/import"), new MultipartFormDataContent { { new StringContent("x"), "other" } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, empty.StatusCode);
        Assert.False(json.IsSuccessStatusCode);
    }

    // US2-AS7
    [Fact]
    public async Task AFileFromExcel_IsReadAsItLooks()
    {
        var s = await SetupAsync();
        var text = Header + "\"3 Peña Ct, Unit B\",Cary,NC,27513,José García,,,\"$1,185.00\",1\r\n\r\n\"5 Two\r\nLines Rd\",Cary,NC,27513,Maya Ortiz,,,185,1\r\n";
        var bytes = CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(text);

        var wrong = await JsonAsync(await CheckAsync(s.Manager, s.CommunityId, text + Row(9, dueDay: 31)));
        (await SendAsync(s.Manager, s.CommunityId, "/import", bytes)).EnsureSuccessStatusCode();

        Assert.Equal(5, wrong.GetProperty("errors")[0].GetProperty("row").GetInt32());
        var home = (await ListAsync(s.Manager, s.CommunityId)).GetProperty("items")[0];
        Assert.Equal(("3 Peña Ct, Unit B", "José García", 1185m),
            (home.GetProperty("address").GetString(), home.GetProperty("ownerName").GetString(), home.GetProperty("monthlyDues").GetDecimal()));
        Assert.Contains("5 Two Lines Rd", Addresses(await ListAsync(s.Manager, s.CommunityId)));
    }

    // FR-007: a cell that a spreadsheet would run as a formula is only text here.
    [Fact]
    public async Task ACellThatLooksLikeAFormula_IsSavedAsWritten()
    {
        var s = await SetupAsync();
        (await SaveAsync(s.Manager, s.CommunityId, Header + "1 Elm St,Cary,NC,27513,=1+1,,,185,1\n")).EnsureSuccessStatusCode();
        Assert.Equal("=1+1", (await ListAsync(s.Manager, s.CommunityId)).GetProperty("items")[0].GetProperty("ownerName").GetString());
    }

    // US2-AS9, SC-004
    [Theory]
    [InlineData(CommunityRole.BoardMember)]
    [InlineData(CommunityRole.Accountant)]
    [InlineData(CommunityRole.Resident)]
    [InlineData(null)]
    public async Task OnlyAManager_MayImport(CommunityRole? role)
    {
        var s = await SetupAsync();
        var email = role switch
        {
            null => (await CreateManagerAsync(await CreateCommunityInAsync(s.CompanyId))).Email, // manages another community
            CommunityRole.Resident => (await CreateResidentAsync(await CreatePropertyAsync(s.CommunityId, "1 Old Rd"))).Email,
            { } r => (await CreateStaffAsync(s.CommunityId, r)).Email,
        };
        using var caller = await ClientForAsync(email);
        var before = Addresses(await ListAsync(s.Manager, s.CommunityId));

        foreach (var res in new[] { await CheckAsync(caller, s.CommunityId, Header + Row(1)), await SaveAsync(caller, s.CommunityId, Header + Row(1)) })
            Assert.Equal((HttpStatusCode.Forbidden, "FORBIDDEN"), (res.StatusCode, await CodeAsync(res)));

        Assert.Equal(before, Addresses(await ListAsync(s.Manager, s.CommunityId)));
    }

    [Fact]
    public async Task AnArchivedCommunity_TakesNoImport()
    {
        var companyId = await CreateCompanyAsync();
        var community = await CreateCommunityInAsync(companyId, CommunityStatus.Archived);
        using var admin = await ClientForAsync((await CreateCompanyAdminAsync(companyId)).Email);

        foreach (var res in new[] { await CheckAsync(admin, community, Header + Row(1)), await SaveAsync(admin, community, Header + Row(1)) })
            Assert.Equal((HttpStatusCode.Conflict, "COMMUNITY_ARCHIVED"), (res.StatusCode, await CodeAsync(res)));

        Assert.Empty(Addresses(await ListAsync(admin, community)));
    }

    // SC-002
    [Fact]
    public async Task TwoThousandHomes_AreCheckedAndSavedInTime()
    {
        var s = await SetupAsync();
        var file = Header + string.Concat(Enumerable.Range(1, 2000).Select(n => Row(n)));

        var clock = Stopwatch.StartNew();
        Assert.Equal(2000, (await JsonAsync(await CheckAsync(s.Manager, s.CommunityId, file))).GetProperty("count").GetInt32());
        var checkedIn = clock.Elapsed;
        clock.Restart();
        Assert.Equal(2000, (await JsonAsync(await SaveAsync(s.Manager, s.CommunityId, file))).GetProperty("added").GetInt32());

        Assert.InRange(checkedIn, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(30));
        Assert.Equal(2000, (await ListAsync(s.Manager, s.CommunityId)).GetProperty("total").GetInt32());
    }
}
