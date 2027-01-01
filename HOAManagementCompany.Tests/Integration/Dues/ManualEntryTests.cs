using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Recurring;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Dues;

/// <summary>039 US4: a charge, a credit, a check, and undoing an entry.</summary>
public class ManualEntryTests(TestDatabaseFixture fixture) : DuesTestBase(fixture)
{
    private readonly BeforeTakingTheLock _beforeLock = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.ConfigureDbContext<ApplicationDbContext>(o => o.AddInterceptors(_beforeLock));
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Guid community, Guid home, string path, object body) =>
        client.PostAsJsonAsync($"/api/v1/communities/{community}/balances/{home}/{path}", body);

    private static object Amount(decimal? amount = 75m, string? description = "Replacement gate key", string? reason = "Second key this year", Guid? id = null) =>
        new { id = id ?? Guid.NewGuid(), amount, description, reason };

    private static object Check(decimal? amount = 235m, string? number = "1043", string? received = "2023-12-30", Guid? id = null) =>
        new { id = id ?? Guid.NewGuid(), amount, checkNumber = number, receivedOn = received };

    private static object Undo(string? reason = "Wrong home", Guid? id = null) => new { id = id ?? Guid.NewGuid(), reason };

    private static async Task<JsonElement> AddedAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return await JsonAsync(res);
    }

    private static async Task RefusedAsync(HttpResponseMessage res, HttpStatusCode status, string code) => Assert.Equal((status, code), (res.StatusCode, await CodeAsync(res)));

    private async Task<(Setup S, Guid Home)> HomeAsync()
    {
        var s = await DuesSetupAsync();
        return (s, await DuesHomeAsync(s.CommunityId));
    }

    // US4-AS1, US4-AS2, FR-010, FR-013
    [Fact]
    public async Task ACharge_RecordsWhoAndWhy_AndTheResidentSeesAndPaysIt()
    {
        var (s, home) = await HomeAsync();
        await WithDbAsync(db => db.Users.Where(u => u.Id == s.ManagerId).ExecuteUpdateAsync(u => u.SetProperty(x => x.FirstName, "Rosa").SetProperty(x => x.LastName, "Valdez")));
        var (_, email) = await CreateResidentAsync(home);
        using var resident = await ClientForAsync(email);

        var added = await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount(reason: "  Second key\nthis year ")));

        Assert.Equal(75m, added.GetProperty("balance").GetDecimal());
        var entry = Assert.Single(await LedgerAsync(home));
        Assert.Equal((added.GetProperty("entryId").GetGuid(), 75m, 75m, LedgerEntryType.Adjustment), (entry.Id, entry.ChargeAmount, entry.RunningBalance, entry.EntryType));
        Assert.Equal((s.ManagerId, "Rosa Valdez", "Second key this year"), (entry.EnteredByUserId, entry.EnteredByName, entry.Reason));
        Assert.Equal((Clock.UtcNow, Day(1, 1)), (entry.CreatedAt, entry.EntryDate));

        foreach (var path in new[] { "payments/ledger", "payments/statements?startDate=2024-01-01&endDate=2024-01-31", "dashboard" })
        {
            var text = (await GetAsync(resident, path)).GetRawText();
            Assert.Contains("Replacement gate key", text);
            Assert.DoesNotContain("Second key", text);
            Assert.DoesNotContain("Valdez", text);
        }
        await PayAsync(resident, 75m);
        Assert.Equal(0m, (await GetAsync(resident, "payments/options")).GetProperty("currentBalance").GetDecimal());

        // The event names the people and the entry, never the amount or the words.
        var line = Assert.Single(LogSink.JsonLines, l => l.Contains("LedgerEntryAdded") && l.Contains(entry.Id.ToString()));
        Assert.DoesNotContain("gate key", line);
        Assert.DoesNotContain("Second key", line);
    }

    // FR-010: the record outlives the account.
    [Fact]
    public async Task WhoMadeAnEntry_IsKept_WhenTheAccountIsDeleted()
    {
        var (s, home) = await HomeAsync();
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount()));
        var name = (await LedgerAsync(home))[0].EnteredByName;
        await WithDbAsync(async db =>
        {
            await db.CommunityMemberships.Where(m => m.UserId == s.ManagerId).ExecuteDeleteAsync();
            await db.Users.Where(u => u.Id == s.ManagerId).ExecuteDeleteAsync();
        });

        var entry = Assert.Single(await LedgerAsync(home));
        Assert.Equal((s.ManagerId, name), (entry.EnteredByUserId, entry.EnteredByName));
    }

    // US4-AS3
    [Fact]
    public async Task ACredit_LowersTheBalance_AndMayPutTheHomeInCredit()
    {
        var (s, home) = await HomeAsync();
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount(15m)));

        var added = await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "credits", Amount(20m, "Pool closed in November", "Board decision")));

        Assert.Equal(-5m, added.GetProperty("balance").GetDecimal());
        var entry = (await LedgerAsync(home))[^1];
        Assert.Equal((LedgerEntryType.Credit, 20m, "Pool closed in November", "Board decision", s.ManagerId), (entry.EntryType, entry.PaymentAmount, entry.Description, entry.Reason, entry.EnteredByUserId));
    }

    // US4-AS4, US4-AS7
    [Fact]
    public async Task ACheck_IsRecordedOnce_UnlessTheFirstWasUndone()
    {
        var (s, home) = await HomeAsync();
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount(235m)));

        var first = await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "checks", Check()));

        Assert.Equal(0m, first.GetProperty("balance").GetDecimal());
        var entry = (await LedgerAsync(home))[^1];
        Assert.Equal(("Check 1043, received Dec 30, 2023", "1043", "Check received by mail", LedgerEntryType.Payment), (entry.Description, entry.DocumentNumber, entry.Reason, entry.EntryType));
        Assert.Equal((s.ManagerId, Day(1, 1)), (entry.EnteredByUserId, entry.EntryDate));

        var again = await PostAsync(s.Manager, s.CommunityId, home, "checks", Check());
        await RefusedAsync(again, HttpStatusCode.Conflict, "CHECK_RECORDED");
        Assert.Contains("Check 1043 for $235.00 is already on this home's ledger.", await again.Content.ReadAsStringAsync());
        Assert.Equal(2, (await LedgerAsync(home)).Count);
        // Another person's check may have the same number.
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "checks", Check(10m)));

        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, $"entries/{entry.Id}/undo", Undo("Returned by the bank")));
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "checks", Check()));
    }

    public static TheoryData<string, object, string> WrongEntries() => new()
    {
        { "charges", Amount(null), "amount" },
        { "charges", Amount(0m), "amount" },
        { "charges", Amount(-1m), "amount" },
        { "charges", Amount(100_000.01m), "amount" },
        { "charges", Amount(75.005m), "amount" },
        { "charges", Amount(description: " "), "description" },
        { "charges", Amount(description: new string('a', 201)), "description" },
        { "charges", Amount(reason: null), "reason" },
        { "charges", Amount(reason: new string('a', 501)), "reason" },
        { "charges", Amount(id: Guid.Empty), "id" },
        { "credits", Amount(0m), "amount" },
        { "credits", Amount(reason: ""), "reason" },
        { "checks", Check(null), "amount" },
        { "checks", Check(number: ""), "checkNumber" },
        { "checks", Check(number: new string('1', 21)), "checkNumber" },
        { "checks", Check(received: null), "receivedOn" },
        { "checks", Check(received: "yesterday"), "receivedOn" },
        { "checks", Check(received: "2024-01-02"), "receivedOn" },
        { "checks", Check(received: "2022-12-31"), "receivedOn" },
    };

    // US4-AS5
    [Theory]
    [MemberData(nameof(WrongEntries))]
    public async Task AWrongEntry_IsRefusedAtItsField_AndNothingIsAdded(string path, object body, string field)
    {
        var (s, home) = await HomeAsync();

        var res = await PostAsync(s.Manager, s.CommunityId, home, path, body);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal(field, (await JsonAsync(res)).GetProperty("errors").EnumerateArray().Single().GetProperty("field").GetString());
        Assert.Empty(await LedgerAsync(home));
    }

    // US4-AS6, FR-014
    [Fact]
    public async Task TheSameEntrySentTwice_IsAddedOnce()
    {
        var (s, home) = await HomeAsync();
        var body = Amount(id: Guid.NewGuid());

        _beforeLock.WaitForBoth();
        var both = await Task.WhenAll(PostAsync(s.Manager, s.CommunityId, home, "charges", body), PostAsync(s.Manager, s.CommunityId, home, "charges", body));

        Assert.True(_beforeLock.BothArrived);
        foreach (var res in both) Assert.Equal(75m, (await AddedAsync(res)).GetProperty("balance").GetDecimal());
        Assert.Single(await LedgerAsync(home));
    }

    // The answer was lost, and the person corrected the amount before trying again.
    [Fact]
    public async Task AChangedEntryWithTheSameId_IsRefused_SoNobodyThinksItWasChanged()
    {
        var (s, home) = await HomeAsync();
        var id = Guid.NewGuid();
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount(75m, id: id)));

        foreach (var (path, body) in new[] { ("charges", Amount(57m, id: id)), ("charges", Amount(75m, "Another key", id: id)), ("credits", Amount(75m, id: id)), ("checks", Check(75m, id: id)) })
            await RefusedAsync(await PostAsync(s.Manager, s.CommunityId, home, path, body), HttpStatusCode.Conflict, "ENTRY_ID_USED");
        Assert.Equal(75m, Assert.Single(await LedgerAsync(home)).ChargeAmount);

        var undo = Guid.NewGuid();
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, $"entries/{id}/undo", Undo("Wrong home", undo)));
        await RefusedAsync(await PostAsync(s.Manager, s.CommunityId, home, $"entries/{id}/undo", Undo("Paid in cash", undo)), HttpStatusCode.Conflict, "ENTRY_ID_USED");
        Assert.Equal("Wrong home", (await LedgerAsync(home))[^1].Reason);
    }

    // FR-015a: autopay never takes more than its notice said. What a manager adds after it waits for the next draft.
    [Fact]
    public async Task AChargeAddedAfterTheAutopayNotice_WaitsForTheNextDraft()
    {
        var (s, home) = await HomeAsync();
        await RunAsync();
        var autopay = await CreateAutopayAsync(home, null);
        await WithDbAsync(db => db.RecurringPayments.Where(r => r.Id == autopay).ExecuteUpdateAsync(u => u.SetProperty(r => r.DraftDay, 24).SetProperty(r => r.UpdatedAt, new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero))));
        Task<RecurringPayment> ScheduleAsync() => WithDbAsync(db => db.RecurringPayments.AsNoTracking().FirstAsync(r => r.Id == autopay));
        async Task<decimal> DraftAsync(DateOnly day)
        {
            var schedule = await ScheduleAsync();
            return await WithServiceAsync<RecurringDraftService, decimal>(async drafts => (await drafts.PreviewAsync(schedule, day)).Gross);
        }

        SetDay(1, 14);
        await WithServiceAsync<VariableNoticeService, int>(notices => notices.SendDueNoticesAsync(Day(1, 14)));
        Assert.Equal(("2024-01", 185m), ((await ScheduleAsync()).NoticePeriod, (await ScheduleAsync()).NoticeGross));
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount(2_000m)));

        Assert.Equal(185m, await DraftAsync(Day(1, 24)));
        await WithDbAsync(db => db.Owners.Where(o => o.PropertyId == home).ExecuteUpdateAsync(u => u.SetProperty(o => o.StripeCustomerId, "cus_dues_test")));
        SetDay(1, 24);
        await WithServiceAsync<RecurringDraftService, object>(async drafts => await drafts.RunDueDraftsAsync(Day(1, 24)));
        Assert.Equal(185m, await WithDbAsync(db => db.PaymentTransactions.Where(t => t.PropertyId == home).Select(t => t.GrossAmount).SingleAsync()));
        Assert.Equal(2_000m, (await LedgerAsync(home))[^1].RunningBalance);

        // The next draft takes the rest, with February's dues.
        Assert.Equal(2_185m, await DraftAsync(Day(2, 1)));
        // A lower balance is drafted as it is.
        await WithDbAsync(db => db.RecurringPayments.Where(r => r.Id == autopay).ExecuteUpdateAsync(u => u.SetProperty(r => r.NoticePeriod, "2024-02").SetProperty(r => r.NoticeGross, 9_000m)));
        Assert.Equal(2_185m, await DraftAsync(Day(2, 1)));
    }

    [Fact]
    public async Task AnIdFromAnotherHome_IsRefused_AndSaysNothingAboutIt()
    {
        var (s, home) = await HomeAsync();
        var other = await DuesHomeAsync(s.CommunityId);
        var id = Guid.NewGuid();
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount(id: id)));

        await RefusedAsync(await PostAsync(s.Manager, s.CommunityId, other, "charges", Amount(id: id)), HttpStatusCode.Conflict, "ENTRY_ID_USED");
        Assert.Empty(await LedgerAsync(other));
    }

    // US4-AS8, FR-011
    [Fact]
    public async Task UndoingAnEntry_AddsItsOpposite_AndLeavesItAsItWas()
    {
        var (s, home) = await HomeAsync();
        await RunAsync();   // January's dues, which the job made
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount()));
        var before = await LedgerAsync(home);

        var undone = await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, $"entries/{before[1].Id}/undo", Undo()));
        Assert.Equal(185m, undone.GetProperty("balance").GetDecimal());
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, $"entries/{before[0].Id}/undo", Undo("Sold in December")));

        var after = await LedgerAsync(home);
        Assert.Equal(4, after.Count);
        foreach (var (was, now) in before.Zip(after))
            Assert.Equal((was.Id, was.Description, was.ChargeAmount, was.RunningBalance, was.Reason), (now.Id, now.Description, now.ChargeAmount, now.RunningBalance, now.Reason));
        var undo = after[2];
        Assert.Equal((before[1].Id, "Undo: Replacement gate key", 75m, LedgerEntryType.Credit, "Wrong home", s.ManagerId),
            (undo.UndoesEntryId, undo.Description, undo.PaymentAmount, undo.EntryType, undo.Reason, undo.EnteredByUserId));
        Assert.Equal(0m, after[3].RunningBalance);

        var items = (await GetAsync(s.Manager, $"communities/{s.CommunityId}/balances/{home}")).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(undo.Id, items[2].GetProperty("undoneBy").GetGuid());
        Assert.Equal(before[1].Id, items[1].GetProperty("undoes").GetGuid());
        Assert.All(items, i => Assert.False(i.GetProperty("canUndo").GetBoolean()));

        // The month isn't charged again.
        await RunAsync();
        Assert.Equal(4, (await LedgerAsync(home)).Count);
    }

    // US4-AS9
    [Fact]
    public async Task OnlinePayments_Undos_AndUndoneEntries_CantBeUndone()
    {
        var (s, home) = await HomeAsync();
        var (_, email) = await CreateResidentAsync(home);
        using var resident = await ClientForAsync(email);
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount()));
        await PayAsync(resident, 75m);
        var ledger = await LedgerAsync(home);
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, $"entries/{ledger[0].Id}/undo", Undo()));
        var undo = (await LedgerAsync(home))[^1];

        foreach (var (id, why) in new[] { (ledger[0].Id, "Someone already undid this entry."), (ledger[1].Id, "An online payment can't be undone here."), (undo.Id, "An undo can't be undone.") })
        {
            var res = await PostAsync(s.Manager, s.CommunityId, home, $"entries/{id}/undo", Undo());
            var refusal = await JsonAsync(res);
            Assert.Equal((HttpStatusCode.Conflict, "CANT_UNDO"), (res.StatusCode, refusal.GetProperty("code").GetString()));
            Assert.Contains(why, refusal.GetProperty("message").GetString());
        }
        Assert.Equal(3, (await LedgerAsync(home)).Count);
    }

    // US4-AS9
    [Fact]
    public async Task TwoPeopleUndoingTheSameEntry_UndoItOnce()
    {
        var (s, home) = await HomeAsync();
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount()));
        var entry = (await LedgerAsync(home))[0].Id;
        using var second = await ClientForAsync((await CreateManagerAsync(s.CommunityId)).Email);

        _beforeLock.WaitForBoth();
        var both = await Task.WhenAll(PostAsync(s.Manager, s.CommunityId, home, $"entries/{entry}/undo", Undo()), PostAsync(second, s.CommunityId, home, $"entries/{entry}/undo", Undo()));

        Assert.True(_beforeLock.BothArrived);
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], both.Select(r => r.StatusCode).Order());
        await RefusedAsync(both.Single(r => r.StatusCode == HttpStatusCode.Conflict), HttpStatusCode.Conflict, "CANT_UNDO");
        Assert.Equal(0m, (await LedgerAsync(home))[^1].RunningBalance);
    }

    // US4-AS10
    [Fact]
    public async Task ARetiredHome_CantBeCharged_ButTakesCreditsChecksAndUndos()
    {
        var (s, home) = await HomeAsync();
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount()));
        var entry = (await LedgerAsync(home))[0].Id;
        (await s.Manager.PostAsync(Homes(s.CommunityId, $"/{home}/retire"), null)).EnsureSuccessStatusCode();

        await RefusedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount()), HttpStatusCode.Conflict, "HOME_RETIRED");
        Assert.Single(await LedgerAsync(home));

        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "credits", Amount(20m)));
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "checks", Check(55m)));
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, $"entries/{entry}/undo", Undo()));
    }

    // US4-AS11
    [Fact]
    public async Task OnlyTheCommunitysManagers_MayAddOrUndo()
    {
        var (s, home) = await HomeAsync();
        await AddedAsync(await PostAsync(s.Manager, s.CommunityId, home, "charges", Amount()));
        var entry = (await LedgerAsync(home))[0].Id;
        var writes = new (string Path, object Body)[] { ("charges", Amount()), ("credits", Amount()), ("checks", Check()), ($"entries/{entry}/undo", Undo()) };
        var other = await DuesSetupAsync();
        async Task<HttpClient> StaffAsync(CommunityRole role) => await ClientForAsync((await CreateStaffAsync(s.CommunityId, role)).Email);

        foreach (var client in new[]
                 {
                     await StaffAsync(CommunityRole.BoardMember), await StaffAsync(CommunityRole.Accountant), other.Manager,
                     await ClientForAsync((await CreateResidentAsync(home)).Email), await ClientForAsync((await CreateCompanyAdminAsync(s.CompanyId)).Email),
                 })
            foreach (var (path, body) in writes)
                await RefusedAsync(await PostAsync(client, s.CommunityId, home, path, body), HttpStatusCode.Forbidden, "FORBIDDEN");

        // A home, or an entry, of somewhere else under an address the caller may use.
        foreach (var (path, body) in writes)
            await RefusedAsync(await PostAsync(other.Manager, other.CommunityId, home, path, body), HttpStatusCode.Forbidden, "FORBIDDEN");
        var neighbor = await DuesHomeAsync(s.CommunityId);
        await RefusedAsync(await PostAsync(s.Manager, s.CommunityId, neighbor, $"entries/{entry}/undo", Undo()), HttpStatusCode.Forbidden, "FORBIDDEN");

        Assert.Single(await LedgerAsync(home));
    }

    // SC-001: from adding a home to paying its dues, with no seed data
    [Fact]
    public async Task AHomeAddedInTheApp_IsCharged_IsInBalances_AndIsPaidToZero()
    {
        var s = await DuesSetupAsync();
        var home = await AddHomeAsync(s.Manager, s.CommunityId, Home(dueDay: 1));
        var (_, email) = await CreateResidentAsync(home);

        await RunAsync();

        var row = Assert.Single((await GetAsync(s.Manager, $"communities/{s.CommunityId}/balances")).GetProperty("items").EnumerateArray());
        Assert.Equal((home, 185m), (row.GetProperty("homeId").GetGuid(), row.GetProperty("balance").GetDecimal()));
        using var resident = await ClientForAsync(email);
        await PayAsync(resident, 185m);
        var balances = await GetAsync(s.Manager, $"communities/{s.CommunityId}/balances");
        Assert.Equal((0, 1), (balances.GetProperty("total").GetInt32(), balances.GetProperty("counts").GetProperty("paid").GetInt32()));
    }
}
