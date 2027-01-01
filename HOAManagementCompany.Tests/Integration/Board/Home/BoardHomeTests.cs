using System.Net;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board;
using HOAManagementCompany.Features.Board.Home;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Tests.Fixtures;
using HOAManagementCompany.Tests.Integration.Dues;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Serilog.Events;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Board.Home;

/// <summary>
/// 044: every number on Community Home, worked out from records with known values (SC-001). The community's day is
/// March 15, 2024. Each test also fills a second community, which must never show.
/// </summary>
public class BoardHomeTests(TestDatabaseFixture fixture) : DuesTestBase(fixture)
{
    private const string Attention = "CommunityHomeHero", Community = "CommunityMetrics", Work = "WorkProcessed";

    private sealed record Number(string? Value, string? Detail, string? Status = "Ok");

    /// <summary>The id of the number that fails in this test.</summary>
    private string? _failing;

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.RemoveAll<MetricDescriptor>();
        foreach (var metric in HomeMetrics.All)
            services.AddSingleton(metric with { Resolve = c => metric.Id == _failing ? throw new InvalidOperationException("broken") : metric.Resolve(c) });
    }

    private static async Task<Dictionary<string, Number>> NumbersAsync(HttpClient client, Guid communityId, string surface)
    {
        var page = await GetAsync(client, $"board/metrics?communityId={communityId}&surface={surface}");
        var items = page.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(items.Count, page.GetProperty("total").GetInt32());
        return items.ToDictionary(i => i.GetProperty("id").GetString()!, i => new Number(Text(i, "value"), Text(i, "detail"), Text(i, "status")));
    }

    private static string? Text(JsonElement e, string name) => e.GetProperty(name).GetString();

    private async Task<HttpClient> StaffAsync(Guid communityId, CommunityRole role) => await ClientForAsync((await CreateStaffAsync(communityId, role)).Email);

    private async Task<Setup> MarchAsync()
    {
        SetDay(3, 15);
        return await DuesSetupAsync();
    }

    private async Task<Guid> EntryAsync(Guid home, DateOnly date, decimal charge = 0m, decimal payment = 0m, LedgerEntryType? type = null,
        DateOnly? month = null, Guid? undoes = null, Guid? transaction = null) =>
        (await WithServiceAsync<LedgerService, LedgerEntry>(ledger => ledger.AppendAsync(new LedgerEntry
        {
            PropertyId = home, EntryDate = date, Description = "Entry", ChargeAmount = charge, PaymentAmount = payment, DuesMonth = month,
            UndoesEntryId = undoes, TransactionId = transaction,
            EntryType = type ?? (charge > 0m ? LedgerEntryType.RegularAssessment : LedgerEntryType.Payment),
        }))).Id;

    private Task<Guid> DuesAsync(Guid home, int month, decimal amount = 200m) => EntryAsync(home, Day(month, 1), charge: amount, month: Day(month, 1));

    private Task RetireAsync(Guid home) =>
        WithDbAsync(db => db.Properties.Where(p => p.Id == home).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired)));

    private Task<Guid> ViolationAsync(Guid communityId, Guid home, DateOnly issued, DateOnly due, DateOnly? closed = null, bool saysFixed = false) => WithDbAsync(async db =>
    {
        var v = new Violation
        {
            Id = Guid.NewGuid(), CommunityId = communityId, PropertyId = home, Title = "Fence", Category = ViolationCategory.Maintenance, IssuedDate = issued, DueDate = due,
            Status = closed is null ? ViolationStatus.Open : ViolationStatus.Closed, ResolvedDate = closed, Version = saysFixed ? 1 : 0,
        };
        if (saysFixed)
            v.Events.Add(new ViolationEvent { Id = Guid.NewGuid(), Number = 1, Kind = ViolationEventKind.Replied, AuthorUserId = await CreateUserAsync(db), AuthorName = "Maya Ortiz", SaysFixed = true, CreatedAt = Clock.UtcNow });
        db.Violations.Add(v);
        await db.SaveChangesAsync();
        return v.Id;
    });

    private async Task ApplicationAsync(Guid communityId, Guid home, int number, ArcApplicationStatus status, DateOnly due, ArcOutcome? outcome = null, DateTimeOffset? decided = null)
    {
        var id = await CreateArcApplicationAsync(communityId, home, number, status);
        await WithDbAsync(db => db.ArchitecturalApplications.Where(a => a.Id == id).ExecuteUpdateAsync(u => u
            .SetProperty(a => a.DueDate, due).SetProperty(a => a.DecisionOutcome, outcome).SetProperty(a => a.DecisionReachedAt, decided)));
    }

    // US1-AS1
    [Theory]
    [InlineData(CommunityRole.CommunityManager)]
    [InlineData(CommunityRole.BoardMember)]
    public async Task NeedsAttention_CountsWhatIsWaitingInMyCommunity(CommunityRole role)
    {
        var s = await MarchAsync();
        var other = await DuesSetupAsync();
        foreach (var community in new[] { other.CommunityId, s.CommunityId })
        {
            var (a, b, retired) = (await DuesHomeAsync(community), await DuesHomeAsync(community), await DuesHomeAsync(community));
            await DuesAsync(a, 3, 185.50m);
            await EntryAsync(b, Day(3, 1), payment: 20m);
            await DuesAsync(retired, 2, 1_000m);
            await RetireAsync(retired);
            await ViolationAsync(community, a, Day(3, 1), due: Day(3, 14));
            await ViolationAsync(community, a, Day(3, 1), due: Day(3, 15));                     // due today isn't overdue
            await ViolationAsync(community, b, Day(3, 1), due: Day(3, 30), saysFixed: true);
            await ViolationAsync(community, b, Day(1, 1), due: Day(1, 9), closed: Day(1, 8));
            await ApplicationAsync(community, a, 1, ArcApplicationStatus.Open, Day(4, 5));
            await ApplicationAsync(community, b, 2, ArcApplicationStatus.DecisionReached, Day(3, 20), ArcOutcome.Approved, Clock.UtcNow);
            await ApplicationAsync(community, b, 3, ArcApplicationStatus.Closed, Day(1, 2), ArcOutcome.Denied, Clock.UtcNow);
        }
        await ViolationAsync(other.CommunityId, await DuesHomeAsync(other.CommunityId), Day(3, 1), due: Day(3, 2));

        var me = await StaffAsync(s.CommunityId, role);
        var numbers = await NumbersAsync(me, s.CommunityId, Attention);

        Assert.Equal(new Dictionary<string, Number>
        {
            ["violations-overdue"] = new("1", null),
            ["violations-says-fixed"] = new("1", null),
            ["applications-open"] = new("2", "The earliest is due Mar 20, 2024"),
            ["homes-owing"] = new("2", "$1,185.50 in total"),
        }, numbers);

        // The same as the pages they lead to (FR-004).
        var violations = (await GetAsync(me, $"communities/{s.CommunityId}/violations")).GetProperty("counts");
        Assert.Equal((1, 1), (violations.GetProperty("overdue").GetInt32(), violations.GetProperty("saysFixed").GetInt32()));
        Assert.Equal(2, (await GetAsync(me, $"communities/{s.CommunityId}/architectural-applications")).GetProperty("total").GetInt32());
        var balances = await GetAsync(me, $"communities/{s.CommunityId}/balances");
        Assert.Equal((2, 1_185.50m), (balances.GetProperty("counts").GetProperty("owes").GetInt32(), balances.GetProperty("totalOwed").GetDecimal()));
    }

    // US1-AS1, FR-003: the links come with the numbers.
    [Fact]
    public async Task NeedsAttention_SaysWhereEachNumberLeads()
    {
        var s = await MarchAsync();
        var page = await GetAsync(s.Manager, $"board/metrics?communityId={s.CommunityId}&surface={Attention}");
        Assert.Equal(
            [("violations-overdue", "See violations", "/app/board/violations"), ("violations-says-fixed", "See violations", "/app/board/violations"),
                ("applications-open", "See applications", "/app/board/architectural"), ("homes-owing", "See balances", "/app/board/balances")],
            page.GetProperty("items").EnumerateArray().Select(i => (Text(i, "id")!, Text(i.GetProperty("link"), "label")!, Text(i.GetProperty("link"), "path")!)));
    }

    // US1-AS2, US2-AS10
    [Fact]
    public async Task AnAccountant_GetsNothingAboutViolationsOrApplications()
    {
        var s = await MarchAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        await ViolationAsync(s.CommunityId, home, Day(3, 1), due: Day(3, 2));
        await ApplicationAsync(s.CommunityId, home, 1, ArcApplicationStatus.Open, Day(4, 5));
        var me = await StaffAsync(s.CommunityId, CommunityRole.Accountant);

        Assert.Equal(["homes-owing"], (await NumbersAsync(me, s.CommunityId, Attention)).Keys);
        Assert.Equal(["dues-this-month", "dues-last-month", "late-30", "late-60", "autopay", "resident-accounts"], (await NumbersAsync(me, s.CommunityId, Community)).Keys);
        Assert.Equal(["payments-received", "late-fees-charged", "announcements-published"], (await NumbersAsync(me, s.CommunityId, Work)).Keys);
    }

    // US1-AS3
    [Fact]
    public async Task NothingWaiting_IsZero_NotUnavailable()
    {
        var s = await MarchAsync();
        await DuesHomeAsync(s.CommunityId);
        var numbers = await NumbersAsync(s.Manager, s.CommunityId, Attention);
        Assert.Equal(4, numbers.Count);
        Assert.All(numbers.Values, n => Assert.Equal(new Number("0", null), n));
    }

    // US1-AS4, SC-003
    [Theory]
    [InlineData("board/metrics?surface=CommunityHomeHero&communityId={0}")]
    [InlineData("board/metrics?surface=CommunityMetrics&communityId={0}")]
    [InlineData("board/metrics?surface=WorkProcessed&communityId={0}")]
    [InlineData("communities/{0}/overview")]
    public async Task OnlySomeoneWhoServesInTheCommunity_GetsItsNumbersOrOverview(string path)
    {
        var s = await MarchAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        var (resident, _) = await CreateResidentAsync(home);
        var unknown = await s.Manager.GetAsync("/api/v1/" + string.Format(path, Guid.NewGuid()));
        var callers = new[]
        {
            (await DuesSetupAsync()).Manager,                                       // another community's manager
            ClientWithToken(MintToken(resident, home, s.CommunityId)),
            await ClientForAsync((await CreateStaffAsync(s.CommunityId, CommunityRole.BoardMember, endDate: DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1))).Email),
            await ClientForAsync((await CreateCompanyAdminAsync(s.CompanyId)).Email),
        };
        foreach (var caller in callers)
        {
            var res = await caller.GetAsync("/api/v1/" + string.Format(path, s.CommunityId));
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            Assert.Equal("FORBIDDEN", await CodeAsync(res));
            Assert.Equal(await unknown.Content.ReadAsStringAsync(), await res.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.Forbidden, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CreateClient().GetAsync("/api/v1/" + string.Format(path, s.CommunityId))).StatusCode);

        // Edge case: archived.
        await WithDbAsync(db => db.Communities.Where(c => c.Id == s.CommunityId).ExecuteUpdateAsync(u => u.SetProperty(c => c.Status, CommunityStatus.Archived)));
        var archived = await s.Manager.GetAsync("/api/v1/" + string.Format(path, s.CommunityId));
        Assert.Equal(HttpStatusCode.Conflict, archived.StatusCode);
        Assert.Equal("COMMUNITY_ARCHIVED", await CodeAsync(archived));
    }

    // US2-AS1
    [Fact]
    public async Task DuesCollected_IsTheShareOfEachMonthsDuesThatIsPaid()
    {
        var s = await MarchAsync();
        var paid = await DuesHomeAsync(s.CommunityId);
        await DuesAsync(paid, 2);
        await DuesAsync(paid, 3);
        await EntryAsync(paid, Day(3, 2), payment: 400m);
        var partly = await DuesHomeAsync(s.CommunityId);
        await DuesAsync(partly, 2);
        await DuesAsync(partly, 3);
        await EntryAsync(partly, Day(3, 2), payment: 50m);                                       // goes to February, the oldest
        await DuesAsync(await DuesHomeAsync(s.CommunityId), 3);
        var mistake = await DuesHomeAsync(s.CommunityId);
        var undone = await DuesAsync(mistake, 3);
        await EntryAsync(mistake, Day(3, 3), payment: 200m, type: LedgerEntryType.Adjustment, undoes: undone);
        await EntryAsync(mistake, Day(3, 3), charge: 75m, type: LedgerEntryType.Adjustment);    // not dues
        await DuesAsync(await DuesHomeAsync((await DuesSetupAsync()).CommunityId), 3);

        var numbers = await NumbersAsync(s.Manager, s.CommunityId, Community);

        Assert.Equal(new Number("33%", "March: $200.00 of $600.00"), numbers["dues-this-month"]);
        Assert.Equal(new Number("63%", "February: $250.00 of $400.00"), numbers["dues-last-month"]);
    }

    // US2-AS2, US2-AS9. 30, 31, 60 and 61 days before March 15, 2024 are February 14 and 13 and January 15 and 14.
    [Fact]
    public async Task HomesLate_CountsChargesOlderThan30And60Days_OfCurrentHomes()
    {
        var s = await MarchAsync();
        foreach (var (month, day, amount) in new[] { (2, 14, 10m), (2, 13, 100m), (1, 15, 1_000m), (1, 14, 10_000m) })
        {
            var home = await DuesHomeAsync(s.CommunityId);
            await EntryAsync(home, Day(month, day), charge: amount + 1m);
            await EntryAsync(home, Day(3, 1), payment: 1m);
            await EntryAsync(home, Day(3, 10), charge: 7m);                                      // too new to be late
        }
        var paidUp = await DuesHomeAsync(s.CommunityId);
        await EntryAsync(paidUp, Day(1, 2), charge: 50m);
        await EntryAsync(paidUp, Day(3, 1), payment: 50m);
        var retired = await DuesHomeAsync(s.CommunityId);
        await EntryAsync(retired, Day(1, 2), charge: 99m);
        await RetireAsync(retired);

        var numbers = await NumbersAsync(s.Manager, s.CommunityId, Community);

        Assert.Equal(new Number("60%", "3 of 5 homes · $11,100.00"), numbers["late-30"]);
        Assert.Equal(new Number("20%", "1 of 5 homes · $10,000.00"), numbers["late-60"]);
        Assert.Equal(new Number("5", "$11,237.00 in total"), (await NumbersAsync(s.Manager, s.CommunityId, Attention))["homes-owing"]);
    }

    // US2-AS3, US2-AS9
    [Fact]
    public async Task AutopayAccountsAndOpenViolations_AreCountedForMyCommunitysCurrentHomes()
    {
        var s = await MarchAsync();
        var other = await DuesSetupAsync();
        foreach (var community in new[] { other.CommunityId, s.CommunityId })
        {
            var (a, b, retired) = (await DuesHomeAsync(community), await DuesHomeAsync(community), await DuesHomeAsync(community));
            await DuesHomeAsync(community);
            await CreateResidentAsync(a);
            await CreateResidentAsync(a);                                                       // two people, one home
            await CreateResidentAsync(b);
            await CreateResidentAsync(retired);
            await CreateAutopayAsync(a, null);
            var cancelled = await CreateAutopayAsync(b, null);
            await WithDbAsync(db => db.RecurringPayments.Where(r => r.Id == cancelled).ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, "cancelled")));
            await CreateAutopayAsync(retired, null);
            await RetireAsync(retired);
            await ViolationAsync(community, a, Day(3, 1), due: Day(3, 2));
            await ViolationAsync(community, a, Day(3, 1), due: Day(4, 2));
            await ViolationAsync(community, a, Day(3, 1), due: Day(4, 2), closed: Day(3, 2));
        }

        var numbers = await NumbersAsync(s.Manager, s.CommunityId, Community);

        Assert.Equal(new Number("33%", "1 of 3 homes"), numbers["autopay"]);
        Assert.Equal(new Number("67%", "2 of 3 homes"), numbers["resident-accounts"]);
        Assert.Equal(new Number("2", null), numbers["violations-open"]);
    }

    // US2-AS4. The first day of the last 30 is February 15.
    [Fact]
    public async Task DoneInTheLast30Days_CountsOnlyWhatHappenedInside_AndStillStands()
    {
        var s = await MarchAsync();
        var other = await DuesSetupAsync();
        foreach (var community in new[] { other.CommunityId, s.CommunityId })
        {
            var home = await DuesHomeAsync(community);
            await EntryAsync(home, Day(2, 14), payment: 10m);
            await EntryAsync(home, Day(2, 15), payment: 10m);
            await EntryAsync(home, Day(3, 15), payment: 10m);
            await EntryAsync(home, Day(3, 1), charge: 10m, type: LedgerEntryType.Credit, undoes: await EntryAsync(home, Day(3, 1), payment: 10m));
            foreach (var status in new[] { TransactionStatus.Returned, TransactionStatus.Refunded, TransactionStatus.Disputed, TransactionStatus.DisputeLost, TransactionStatus.PartiallyRefunded })
                await EntryAsync(home, Day(3, 1), payment: 10m, transaction: await TransactionAsync(home, status));

            await EntryAsync(home, Day(2, 14), charge: 25m, type: LedgerEntryType.LateFee);
            await EntryAsync(home, Day(2, 15), charge: 25m, type: LedgerEntryType.LateFee);
            await EntryAsync(home, Day(3, 2), payment: 25m, type: LedgerEntryType.LateFee, undoes: await EntryAsync(home, Day(3, 1), charge: 25m, type: LedgerEntryType.LateFee));

            await ViolationAsync(community, home, issued: Day(2, 14), due: Day(3, 1));
            await ViolationAsync(community, home, issued: Day(2, 15), due: Day(3, 1));
            await ViolationAsync(community, home, issued: Day(3, 15), due: Day(4, 1), closed: Day(3, 15));
            await ViolationAsync(community, home, issued: Day(1, 1), due: Day(4, 1), closed: Day(2, 15));
            await ViolationAsync(community, home, issued: Day(1, 1), due: Day(4, 1), closed: Day(2, 15));
            await ViolationAsync(community, home, issued: Day(1, 1), due: Day(4, 1), closed: Day(2, 14));

            // Midnight on February 15 in the community, in Eastern time.
            var start = new DateTimeOffset(2024, 2, 15, 5, 0, 0, TimeSpan.Zero);
            await ApplicationAsync(community, home, 1, ArcApplicationStatus.Closed, Day(3, 1), ArcOutcome.Approved, start);
            await ApplicationAsync(community, home, 2, ArcApplicationStatus.DecisionReached, Day(3, 1), ArcOutcome.Denied, Clock.UtcNow);
            await ApplicationAsync(community, home, 3, ArcApplicationStatus.Closed, Day(3, 1), ArcOutcome.Denied, start.AddSeconds(-1));
            await ApplicationAsync(community, home, 4, ArcApplicationStatus.Closed, Day(3, 1), ArcOutcome.Withdrawn);
            await ApplicationAsync(community, home, 5, ArcApplicationStatus.Open, Day(4, 1));

            await AnnouncementAsync(community, start);
            await AnnouncementAsync(community, start.AddSeconds(-1));
            await AnnouncementAsync(community, Clock.UtcNow.AddHours(1));
            await AnnouncementAsync(community, null);
            await AnnouncementAsync(community, Clock.UtcNow.AddDays(-1), removed: true);
        }

        Assert.Equal(new Dictionary<string, Number>
        {
            ["payments-received"] = new("3", null),         // the first day, today, and the one refunded in part
            ["late-fees-charged"] = new("1", null),
            ["violations-recorded"] = new("2", null),
            ["violations-closed"] = new("3", null),
            ["applications-decided"] = new("2", null),
            ["announcements-published"] = new("1", null),
        }, await NumbersAsync(s.Manager, s.CommunityId, Work));
    }

    // US2-AS5
    [Fact]
    public async Task ANumberThatMakesNoSenseYet_SaysWhy_AndTheOthersStillShow()
    {
        var s = await MarchAsync();

        var none = await NumbersAsync(s.Manager, s.CommunityId, Community);

        Assert.Equal(new Number("Not available", "No dues were charged for March.", "Unavailable"), none["dues-this-month"]);
        Assert.Equal(new Number("Not available", "No dues were charged for February.", "Unavailable"), none["dues-last-month"]);
        foreach (var id in new[] { "late-30", "late-60", "autopay", "resident-accounts" })
            Assert.Equal(new Number("Not available", "There are no homes yet.", "Unavailable"), none[id]);
        Assert.Equal(new Number("0", null), none["violations-open"]);
    }

    // US2-AS6, SC-002: whichever number fails, every other one still shows.
    [Theory]
    [InlineData(Attention)]
    [InlineData(Community)]
    [InlineData(Work)]
    public async Task OneNumberThatFails_SaysSo_IsLogged_AndStopsNoOther(string surface)
    {
        var s = await MarchAsync();
        await DuesAsync(await DuesHomeAsync(s.CommunityId), 3);
        await DuesAsync(await DuesHomeAsync(s.CommunityId), 2);
        var expected = await NumbersAsync(s.Manager, s.CommunityId, surface);
        Assert.DoesNotContain(expected.Values, n => n.Status != "Ok");

        foreach (var id in expected.Keys)
        {
            _failing = id;
            var numbers = await NumbersAsync(s.Manager, s.CommunityId, surface);
            Assert.Equal(new Number("Not available", "Something went wrong. Try again later.", "Unavailable"), numbers[id]);
            Assert.Equal(expected.Where(n => n.Key != id), numbers.Where(n => n.Key != id));
            Assert.Contains(LogSink.Events, e => e.Level == LogEventLevel.Error && e.RenderMessage().Contains($"Metric \"{id}\" failed"));
        }
    }

    // Edge case: a community's day and month follow its own clock.
    [Fact]
    public async Task TodayAndThisMonth_FollowTheCommunitysClock()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        await DuesAsync(home, 3, 100m);
        await ViolationAsync(s.CommunityId, home, Day(3, 1), due: Day(3, 31));
        Clock.UtcNow = new DateTimeOffset(2024, 4, 1, 3, 0, 0, TimeSpan.Zero);                   // still March 31 in Eastern time

        Assert.Equal(new Number("0%", "March: $0.00 of $100.00"), (await NumbersAsync(s.Manager, s.CommunityId, Community))["dues-this-month"]);
        Assert.Equal("0", (await NumbersAsync(s.Manager, s.CommunityId, Attention))["violations-overdue"].Value);

        Clock.UtcNow = Clock.UtcNow.AddHours(1);                                                 // April 1
        Assert.Equal("No dues were charged for April.", (await NumbersAsync(s.Manager, s.CommunityId, Community))["dues-this-month"].Detail);
        Assert.Equal("1", (await NumbersAsync(s.Manager, s.CommunityId, Attention))["violations-overdue"].Value);
    }

    // US3-AS1, US3-AS2 and US3-AS4: what the manager entered is what a Board Member or Accountant reads.
    [Theory]
    [InlineData(CommunityRole.BoardMember)]
    [InlineData(CommunityRole.Accountant)]
    public async Task TheOverview_IsTheCommunitysOwnRecord(CommunityRole role)
    {
        var s = await MarchAsync();
        await DuesHomeAsync(s.CommunityId);
        await DuesHomeAsync(s.CommunityId);
        await RetireAsync(await DuesHomeAsync(s.CommunityId));
        await DuesHomeAsync((await DuesSetupAsync()).CommunityId);
        await WithDbAsync(db => db.Communities.Where(c => c.Id == s.CommunityId).ExecuteUpdateAsync(u => u.SetProperty(c => c.LegalName, "")
            .SetProperty(c => c.County, (string?)null).SetProperty(c => c.FormationDate, (DateOnly?)null).SetProperty(c => c.ManagementStartDate, (DateOnly?)null)));
        var me = await StaffAsync(s.CommunityId, role);

        var empty = await GetAsync(me, $"communities/{s.CommunityId}/overview");
        foreach (var field in new[] { "legalName", "county", "formationDate", "managementStartDate", "description" })
            Assert.Equal(JsonValueKind.Null, empty.GetProperty(field).ValueKind);

        var saved = await s.Manager.PatchAsync($"/api/v1/communities/{s.CommunityId}/profile", System.Net.Http.Json.JsonContent.Create(new
        {
            legalName = "Willow Bend Homeowners Association, Inc.", county = "Wake", formationDate = "2004-06-03", managementStartDate = "2021-03-01", description = "Homes around a pond.",
        }));
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());

        var o = await GetAsync(me, $"communities/{s.CommunityId}/overview");
        Assert.Equal((s.CommunityId, s.Name, "Willow Bend Homeowners Association, Inc.", "Wake", "2004-06-03", "2021-03-01", "Homes around a pond.", "Active", 2, 1),
            (o.GetProperty("id").GetGuid(), Text(o, "communityName"), Text(o, "legalName"), Text(o, "county"), Text(o, "formationDate"), Text(o, "managementStartDate"),
                Text(o, "description"), Text(o, "status"), o.GetProperty("homes").GetInt32(), o.GetProperty("retiredHomes").GetInt32()));

        // US3-AS4: a community that is still being set up comes back as Onboarding.
        await WithDbAsync(db => db.Communities.Where(c => c.Id == s.CommunityId).ExecuteUpdateAsync(u => u.SetProperty(c => c.Status, CommunityStatus.Onboarding)));
        var onboarding = await GetAsync(me, $"communities/{s.CommunityId}/overview");
        Assert.Equal("Onboarding", Text(onboarding, "status"));
    }

    private Task<Guid> TransactionAsync(Guid home, TransactionStatus status) => WithDbAsync(async db =>
    {
        var id = Guid.NewGuid();
        var owner = await db.Owners.Where(o => o.PropertyId == home).Select(o => o.Id).SingleAsync();
        db.PaymentTransactions.Add(new PaymentTransaction { Id = id, PropertyId = home, OwnerId = owner, GrossAmount = 10m, Total = 10m, Status = status, IdempotencyKey = id.ToString() });
        await db.SaveChangesAsync();
        return id;
    });

    private Task AnnouncementAsync(Guid communityId, DateTimeOffset? published, bool removed = false) => WithDbAsync(async db =>
    {
        db.Announcements.Add(new Announcement
        {
            Id = Guid.NewGuid(), CommunityId = communityId, Title = "Pool", Body = "Opens.", AuthorName = "Rosa Valdez", PublishedAt = published, RemovedAt = removed ? Clock.UtcNow : null,
        });
        await db.SaveChangesAsync();
    });
}
