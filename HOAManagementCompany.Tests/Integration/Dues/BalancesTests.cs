using System.Diagnostics;
using System.Net;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Dues;

/// <summary>039 US3: who owes what.</summary>
public class BalancesTests(TestDatabaseFixture fixture) : DuesTestBase(fixture)
{
    private Task AddAsync(Guid home, DateOnly date, decimal charge = 0m, decimal payment = 0m, LedgerEntryType? type = null, Guid? undoes = null) =>
        WithServiceAsync<LedgerService, LedgerEntry>(ledger => ledger.AppendAsync(new LedgerEntry
        {
            PropertyId = home, EntryDate = date, Description = "Entry", ChargeAmount = charge, PaymentAmount = payment, UndoesEntryId = undoes,
            EntryType = type ?? (charge > 0m ? LedgerEntryType.RegularAssessment : LedgerEntryType.Payment),
        }));

    private Task NameOwnerAsync(Guid home, string first, string last) => WithDbAsync(db => db.Owners.Where(o => o.PropertyId == home)
        .ExecuteUpdateAsync(u => u.SetProperty(o => o.FirstName, first).SetProperty(o => o.LastName, last)));

    private Task RetireAsync(Guid home) => WithDbAsync(db => db.Properties.Where(p => p.Id == home).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired)));

    private static Task<JsonElement> BalancesAsync(HttpClient client, Guid communityId, string query = "") => GetAsync(client, $"communities/{communityId}/balances{query}");

    private static int[] FilterCounts(JsonElement page) =>
        new[] { "owes", "paid", "credit", "all" }.Select(k => page.GetProperty("counts").GetProperty(k).GetInt32()).ToArray();

    /// <summary>Two homes that owe, one paid up, one in credit, and two retired, one of which still owes.</summary>
    private async Task<(Setup S, Guid Lantern)> ArrangeAsync()
    {
        var s = await DuesSetupAsync();
        var harbor = await DuesHomeAsync(s.CommunityId, address: "3 Harbor Court, Unit B");
        await NameOwnerAsync(harbor, "Juniper Holdings", "LLC");
        await AddAsync(harbor, Day(1, 1), charge: 240m);
        await AddAsync(harbor, Day(2, 1), charge: 240m);
        var lantern = await DuesHomeAsync(s.CommunityId, address: "14 Lantern Way");
        await NameOwnerAsync(lantern, "Theo", "Lindqvist");
        await AddAsync(lantern, Day(1, 1), charge: 185m);
        await AddAsync(lantern, Day(1, 9), payment: 185m);
        await AddAsync(lantern, Day(2, 1), charge: 185m);
        await DuesHomeAsync(s.CommunityId, address: "2 Lantern Way");
        var credit = await DuesHomeAsync(s.CommunityId, address: "10 Lantern Way");
        await AddAsync(credit, Day(1, 5), payment: 20m);
        var retired = await DuesHomeAsync(s.CommunityId, address: "20 Lantern Way");
        await AddAsync(retired, Day(1, 1), charge: 20m);
        await RetireAsync(retired);
        await RetireAsync(await DuesHomeAsync(s.CommunityId, address: "22 Lantern Way"));
        return (s, lantern);
    }

    // US3-AS1, US3-AS3
    [Fact]
    public async Task Balances_ShowsWhoOwes_HighestFirst_WithSinceWhen()
    {
        var (s, _) = await ArrangeAsync();

        var page = await BalancesAsync(s.Manager, s.CommunityId);

        Assert.Equal(
            [
                ("3 Harbor Court, Unit B", "Juniper Holdings LLC", false, 480m, null, "2024-01-01"),
                ("14 Lantern Way", "Theo Lindqvist", false, 185m, "2024-01-09", "2024-02-01"),
                ("20 Lantern Way", "Pat Owner", true, 20m, null, "2024-01-01"),
            ],
            page.GetProperty("items").EnumerateArray().Select(h => (h.GetProperty("address").GetString(), h.GetProperty("ownerName").GetString(),
                h.GetProperty("retired").GetBoolean(), h.GetProperty("balance").GetDecimal(), h.GetProperty("lastPayment").GetString(), h.GetProperty("oldestUnpaid").GetString())));
        Assert.Equal([3, 1, 1, 5], FilterCounts(page));
        Assert.Equal(685m, page.GetProperty("totalOwed").GetDecimal());
    }

    // US3-AS2
    [Theory]
    [InlineData("?filter=paid", "2 Lantern Way")]
    [InlineData("?filter=credit", "10 Lantern Way")]
    [InlineData("?filter=all&sort=home&dir=asc", "2 Lantern Way", "3 Harbor Court, Unit B", "10 Lantern Way", "14 Lantern Way", "20 Lantern Way")]
    [InlineData("?filter=all&sort=home", "20 Lantern Way", "14 Lantern Way", "10 Lantern Way", "3 Harbor Court, Unit B", "2 Lantern Way")]
    [InlineData("?filter=all&dir=asc", "10 Lantern Way", "2 Lantern Way", "20 Lantern Way", "14 Lantern Way", "3 Harbor Court, Unit B")]
    [InlineData("?search=LANTERN", "14 Lantern Way", "20 Lantern Way")]
    [InlineData("?search=theo%20lind", "14 Lantern Way")]
    [InlineData("?search=Theo&filter=credit")]
    [InlineData("?filter=all&sort=home&dir=asc&limit=2&offset=2", "10 Lantern Way", "14 Lantern Way")]
    public async Task Balances_FiltersSearchesSortsAndPages(string query, params string[] expected)
    {
        var (s, _) = await ArrangeAsync();

        var page = await BalancesAsync(s.Manager, s.CommunityId, query);

        Assert.Equal(expected, Addresses(page));
        Assert.Equal([3, 1, 1, 5], FilterCounts(page));
        Assert.Equal(685m, page.GetProperty("totalOwed").GetDecimal());
    }

    [Theory]
    [InlineData("?filter=late", "filter")]
    [InlineData("?sort=owner", "sort")]
    [InlineData("?dir=up", "dir")]
    public async Task Balances_RefusesAQueryItDoesntKnow(string query, string field)
    {
        var s = await DuesSetupAsync();
        var res = await s.Manager.GetAsync($"/api/v1/communities/{s.CommunityId}/balances{query}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal(field, (await JsonAsync(res)).GetProperty("errors")[0].GetProperty("field").GetString());
    }

    // US3-AS2 (25 at a time), SC-004
    [Fact]
    public async Task TwoThousandHomes_OpenInUnderTwoSeconds_25AtATime()
    {
        var s = await DuesSetupAsync();
        await WithDbAsync(async db =>
        {
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            foreach (var n in Enumerable.Range(1, 2_000))
            {
                var home = HomeRules.NewHome(s.CommunityId, new HomeFields { Address = $"{n} Elm St", City = "Cary", State = "NC", Zip = "27513", OwnerName = "Maya Ortiz", MonthlyDues = 185m, DueDay = 1 }, Clock.UtcNow, Day(1, 1));
                db.Properties.Add(home);
                // A year of dues.
                db.LedgerEntries.AddRange(Enumerable.Range(1, 12).Select(m => new LedgerEntry
                {
                    Id = Guid.NewGuid(), PropertyId = home.Id, Sequence = m, EntryDate = new DateOnly(2023, m, 1), Description = "Dues", ChargeAmount = 185m, RunningBalance = 185m * m,
                    EntryType = LedgerEntryType.RegularAssessment,
                }));
            }
            await db.SaveChangesAsync();
        });
        await BalancesAsync(s.Manager, s.CommunityId, "?filter=paid");   // warms up the code, not the query's data

        var watch = Stopwatch.StartNew();
        var page = await BalancesAsync(s.Manager, s.CommunityId);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Took {watch.Elapsed}.");
        Assert.Equal((25, 2_000), (page.GetProperty("items").GetArrayLength(), page.GetProperty("total").GetInt32()));
    }

    // US3-AS1: an undone payment is neither the last payment nor does it pay for anything
    [Fact]
    public async Task AnUndonePayment_DoesntCount()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        await AddAsync(home, Day(1, 1), charge: 185m);
        await AddAsync(home, Day(1, 5), payment: 185m);
        await AddAsync(home, Day(1, 9), charge: 185m, type: LedgerEntryType.Reversal, undoes: (await LedgerAsync(home))[1].Id);

        var row = (await BalancesAsync(s.Manager, s.CommunityId)).GetProperty("items")[0];

        Assert.Equal((185m, null, "2024-01-01"), (row.GetProperty("balance").GetDecimal(), row.GetProperty("lastPayment").GetString(), row.GetProperty("oldestUnpaid").GetString()));
    }

    // US3-AS1: nor is one that the bank took back, which is linked by its online payment and not as an undo
    [Theory]
    [InlineData(TransactionStatus.Returned, null)]
    [InlineData(TransactionStatus.Refunded, null)]
    [InlineData(TransactionStatus.Disputed, null)]
    [InlineData(TransactionStatus.DisputeLost, null)]
    [InlineData(TransactionStatus.Succeeded, "2024-01-05")]
    [InlineData(TransactionStatus.PartiallyRefunded, "2024-01-05")]
    public async Task AnOnlinePaymentWhoseMoneyIsGone_IsntTheLastPayment(TransactionStatus status, string? expected)
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        await AddAsync(home, Day(1, 1), charge: 285m);
        await AddAsync(home, Day(1, 5), payment: 185m);
        await WithDbAsync(async db =>
        {
            var txn = new PaymentTransaction
            {
                Id = Guid.NewGuid(), PropertyId = home, OwnerId = await db.Owners.Where(o => o.PropertyId == home).Select(o => o.Id).FirstAsync(),
                GrossAmount = 185m, Total = 185m, Status = status, PaymentMethod = PaymentMethod.Ach,
            };
            db.PaymentTransactions.Add(txn);
            (await db.LedgerEntries.SingleAsync(e => e.PropertyId == home && e.PaymentAmount > 0m)).TransactionId = txn.Id;
            await db.SaveChangesAsync();
        });

        Assert.Equal(expected, (await BalancesAsync(s.Manager, s.CommunityId)).GetProperty("items")[0].GetProperty("lastPayment").GetString());
    }

    // US3-AS4, SC-005
    [Fact]
    public async Task ALedger_ShowsEveryEntry_NewestFirst_AndWhoMadeIt()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId, address: "14 Lantern Way");
        var (_, email) = await CreateResidentAsync(home);
        using var resident = await ClientForAsync(email);
        await RunAsync();
        await PayAsync(resident, 185m);
        await WithServiceAsync<LedgerService, LedgerEntry>(ledger => ledger.AppendAsync(new LedgerEntry
        {
            PropertyId = home, EntryDate = Day(1, 2), Description = "Gate key", ChargeAmount = 75m, EntryType = LedgerEntryType.Adjustment,
            EnteredByUserId = s.ManagerId, EnteredByName = "Rosa Valdez", Reason = "Lost",
        }));

        var page = await GetAsync(s.Manager, $"communities/{s.CommunityId}/balances/{home}");

        Assert.Equal(("14 Lantern Way", "Pat Owner", 75m), (page.GetProperty("address").GetString(), page.GetProperty("ownerName").GetString(), page.GetProperty("balance").GetDecimal()));
        Assert.Equal(("2024-02-01", 185m), (page.GetProperty("nextDues").GetProperty("date").GetString(), page.GetProperty("nextDues").GetProperty("amount").GetDecimal()));
        Assert.Equal(
            [("person", "Rosa Valdez", "Lost", 75m, 0m, 75m, true), ("online", null, null, 0m, 185m, 0m, false), ("automatic", null, null, 185m, 0m, 185m, true)],
            page.GetProperty("items").EnumerateArray().Select(e => (e.GetProperty("source").GetString()!, e.GetProperty("enteredBy").GetString(), e.GetProperty("reason").GetString(),
                e.GetProperty("charge").GetDecimal(), e.GetProperty("payment").GetDecimal(), e.GetProperty("balance").GetDecimal(), e.GetProperty("canUndo").GetBoolean())));

        var paid = (await LedgerAsync(home))[1];   // The online payment is dated by the server and named for its charge.
        Assert.StartsWith("Online Payment – Card – ", paid.Description);
        Assert.Equal(
            [("2024-01-02", "Gate key"), (paid.EntryDate.ToString("yyyy-MM-dd"), paid.Description), ("2024-01-01", "January 2024 dues")],
            page.GetProperty("items").EnumerateArray().Select(e => (e.GetProperty("date").GetString()!, e.GetProperty("description").GetString()!)));

        var second = await GetAsync(s.Manager, $"communities/{s.CommunityId}/balances/{home}?limit=1&offset=2");
        Assert.Equal((3, "January 2024 dues"), (second.GetProperty("total").GetInt32(), second.GetProperty("items")[0].GetProperty("description").GetString()));
    }

    // US3-AS5, and US4-AS11: board members and accountants look, and aren't offered the buttons
    [Theory]
    [InlineData(CommunityRole.BoardMember)]
    [InlineData(CommunityRole.Accountant)]
    public async Task TheBoardAndAccountants_CanLook_ButNotChange(CommunityRole role)
    {
        var (s, home) = await ArrangeAsync();
        using var client = await ClientForAsync((await CreateStaffAsync(s.CommunityId, role)).Email);

        Assert.Equal(3, (await BalancesAsync(client, s.CommunityId)).GetProperty("total").GetInt32());
        var ledger = await GetAsync(client, $"communities/{s.CommunityId}/balances/{home}");
        Assert.False(ledger.GetProperty("canWrite").GetBoolean());
        Assert.All(ledger.GetProperty("items").EnumerateArray(), e => Assert.False(e.GetProperty("canUndo").GetBoolean()));
    }

    // US3-AS5
    [Fact]
    public async Task OthersAreRefused_AndSoIsAnotherCommunitysHome()
    {
        var (s, home) = await ArrangeAsync();
        var other = await DuesSetupAsync();
        foreach (var client in new[]
                 {
                     await ClientForAsync((await CreateResidentAsync(home)).Email), await ClientForAsync((await CreateCompanyAdminAsync(s.CompanyId)).Email), other.Manager,
                 })
        {
            foreach (var path in new[] { "", $"/{home}" })
            {
                var res = await client.GetAsync($"/api/v1/communities/{s.CommunityId}/balances{path}");
                Assert.Equal((HttpStatusCode.Forbidden, "FORBIDDEN"), (res.StatusCode, await CodeAsync(res)));
            }
        }

        var hidden = await other.Manager.GetAsync($"/api/v1/communities/{other.CommunityId}/balances/{home}");
        Assert.Equal((HttpStatusCode.Forbidden, "FORBIDDEN"), (hidden.StatusCode, await CodeAsync(hidden)));
    }
}
