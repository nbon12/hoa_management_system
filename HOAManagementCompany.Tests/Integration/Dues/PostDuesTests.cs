using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Homes;
using HOAManagementCompany.Features.Payments.Recurring;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Dues;

/// <summary>039 US1: every home is charged its dues each month, once.</summary>
public class PostDuesTests(TestDatabaseFixture fixture) : DuesTestBase(fixture)
{
    private readonly BeforeTakingTheLock _beforeLock = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.ConfigureDbContext<ApplicationDbContext>(o => o.AddInterceptors(_beforeLock));
    }

    // US1-AS1, US1-AS2
    [Fact]
    public async Task AHome_IsChargedOnItsDueDay_AndNotAgainThatMonth()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        var later = await DuesHomeAsync(s.CommunityId, dues: 240.50m, dueDay: 15);

        await RunAsync();

        var entry = Assert.Single(await LedgerAsync(home));
        Assert.Equal(("January 2024 dues", 185m, 0m, 185m), (entry.Description, entry.ChargeAmount, entry.PaymentAmount, entry.RunningBalance));
        Assert.Equal((Day(1, 1), Day(1, 1), LedgerEntryType.RegularAssessment), (entry.EntryDate, entry.DuesMonth, entry.EntryType));
        Assert.Equal((null, null, null), (entry.EnteredByUserId, entry.EnteredByName, entry.Reason));
        Assert.Empty(await LedgerAsync(later));

        await RunAsync();
        SetDay(1, 31);
        await RunAsync();
        Assert.Single(await LedgerAsync(home));
        Assert.Equal(240.50m, Assert.Single(await LedgerAsync(later)).ChargeAmount);

        SetDay(2, 1);
        await RunAsync();
        Assert.Equal(["January 2024 dues", "February 2024 dues"], await DescriptionsAsync(home));
        Assert.Equal(370m, (await LedgerAsync(home))[^1].RunningBalance);
    }

    // US1-AS3, SC-002
    [Fact]
    public async Task TwoRunsAtTheSameMoment_ChargeOnce()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);

        // Both runs have found the home due before either may charge it.
        _beforeLock.WaitForBoth();
        var runs = await Task.WhenAll(PostDuesAsync(), PostDuesAsync());

        Assert.True(_beforeLock.BothArrived);
        Assert.All(runs, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Single(await LedgerAsync(home));
    }

    // FR-001: even code that skips the check can't charge a month twice.
    [Fact]
    public async Task TheDatabase_RefusesASecondChargeForAMonth()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        await RunAsync();

        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => WithDbAsync(async db =>
        {
            db.LedgerEntries.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(), PropertyId = home, Sequence = 2, EntryDate = Day(1, 2), DuesMonth = Day(1, 1),
                EntryType = LedgerEntryType.RegularAssessment, ChargeAmount = 185m, RunningBalance = 370m,
            });
            await db.SaveChangesAsync();
        }));
        Assert.Equal(PaymentIndexNames.DuesMonth, Assert.IsType<PostgresException>(refused.InnerException).ConstraintName);
    }

    // US1-AS4
    [Fact]
    public async Task TheCharge_IsOnTheResidentsStatement_AndCanBePaid()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        var (_, email) = await CreateResidentAsync(home);
        using var resident = await ClientForAsync(email);
        await RunAsync();

        var line = (await GetAsync(resident, "payments/statements?startDate=2024-01-01&endDate=2024-01-31")).GetProperty("lines").EnumerateArray().Single();
        Assert.Equal(("January 2024 dues", 185m), (line.GetProperty("description").GetString(), line.GetProperty("chargeAmount").GetDecimal()));
        Assert.Equal("January 2024 dues", (await GetAsync(resident, "payments/ledger")).GetProperty("items")[0].GetProperty("description").GetString());
        var options = await GetAsync(resident, "payments/options");
        Assert.Equal(185m, options.GetProperty("currentBalance").GetDecimal());
        // January is charged, so the next dues are February's.
        Assert.Equal("2024-02-01", options.GetProperty("nextAssessmentDueDate").GetString());

        await PayAsync(resident, 185m);

        Assert.Equal(0m, (await GetAsync(resident, "payments/options")).GetProperty("currentBalance").GetDecimal());
        Assert.Equal(0m, (await GetAsync(resident, "payments/unpaid-assessments")).GetProperty("totalDue").GetDecimal());
    }

    // US1-AS5
    [Theory]
    [InlineData("2024-01-01T04:59:00Z", false)]   // December 31, 11:59 PM in New York
    [InlineData("2024-01-01T05:00:00Z", true)]
    [InlineData("2024-01-02T04:00:00Z", true)]    // January 1, 11:00 PM in New York
    public async Task TheDueDay_IsTheCommunitys_NotUtcs(string now, bool charged)
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId, from: Day(1, 1));
        Clock.UtcNow = DateTimeOffset.Parse(now);

        await RunAsync();

        Assert.Equal(charged ? [Day(1, 1)] : [], (await LedgerAsync(home)).Select(e => e.EntryDate));
    }

    // US1-AS6
    [Fact]
    public async Task AMissedMonth_IsCaughtUpOnce_UntilTheEndOfTheNext()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId, dueDay: 28, from: Day(1, 1));
        var tooLate = await DuesHomeAsync(s.CommunityId, dueDay: 28, from: Day(1, 1));
        SetDay(2, 29);
        await WithDbAsync(db => db.Properties.Where(p => p.Id == tooLate).ExecuteUpdateAsync(u => u.SetProperty(p => p.MonthlyAssessment, 0m)));

        await RunAsync();
        await RunAsync();

        var entries = await LedgerAsync(home);
        Assert.Equal([(Day(1, 1), Day(2, 29)), (Day(2, 1), Day(2, 29))], entries.Select(e => (e.DuesMonth!.Value, e.EntryDate)));

        // In March, January is past catching up.
        await WithDbAsync(db => db.Properties.Where(p => p.Id == tooLate).ExecuteUpdateAsync(u => u.SetProperty(p => p.MonthlyAssessment, 185m)));
        SetDay(3, 1);
        await RunAsync();
        Assert.Equal(["February 2024 dues"], await DescriptionsAsync(tooLate));
    }

    // US1-AS7
    [Fact]
    public async Task RetiredHomes_HomesWithoutDues_AndCommunitiesThatArentActive_ArentCharged()
    {
        var s = await DuesSetupAsync();
        var retired = await DuesHomeAsync(s.CommunityId);
        await WithDbAsync(db => db.Properties.Where(p => p.Id == retired).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired)));
        var free = await DuesHomeAsync(s.CommunityId, dues: 0m);
        var onboarding = await DuesHomeAsync(await CreateCommunityInAsync(s.CompanyId, CommunityStatus.Onboarding));
        var archivedCommunity = await CreateCommunityInAsync(s.CompanyId, CommunityStatus.Archived);
        await SetActivatedAsync(archivedCommunity, new DateTimeOffset(2023, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var archived = await DuesHomeAsync(archivedCommunity);

        await RunAsync();

        foreach (var home in new[] { retired, free, onboarding, archived })
            Assert.Empty(await LedgerAsync(home));
    }

    // A home retired after the run found it due, and before it was charged.
    [Fact]
    public async Task AHomeRetiredWhileTheJobRuns_IsntCharged()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        _beforeLock.Once = () => WithDbAsync(db => db.Properties.Where(p => p.CommunityId == s.CommunityId).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired)));

        await RunAsync();

        Assert.Null(_beforeLock.Once);
        Assert.Empty(await LedgerAsync(home));
    }

    // US1-AS8: added, brought back, or given its first dues on the 10th
    [Fact]
    public async Task AHomeThatStartsAfterItsDueDay_IsFirstChargedNextMonth()
    {
        var s = await DuesSetupAsync();
        var broughtBack = await DuesHomeAsync(s.CommunityId);
        var firstDues = await DuesHomeAsync(s.CommunityId, dues: 0m);
        await WithDbAsync(db => db.Properties.Where(p => p.Id == broughtBack).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired)));
        SetDay(1, 10);
        var added = await AddHomeAsync(s.Manager, s.CommunityId, Home(dueDay: 1));
        var dueThatDay = await AddHomeAsync(s.Manager, s.CommunityId, Home("14 Lantern Way", dueDay: 10));
        (await s.Manager.PostAsync(Homes(s.CommunityId, $"/{broughtBack}/restore"), null)).EnsureSuccessStatusCode();
        (await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{firstDues}"), new { monthlyDues = 185m })).EnsureSuccessStatusCode();

        await RunAsync();
        foreach (var home in new[] { added, broughtBack, firstDues })
            Assert.Empty(await LedgerAsync(home));
        Assert.Equal(["January 2024 dues"], await DescriptionsAsync(dueThatDay));

        SetDay(2, 1);
        await RunAsync();
        foreach (var home in new[] { added, broughtBack, firstDues })
            Assert.Equal(["February 2024 dues"], await DescriptionsAsync(home));
    }

    // US1-AS8: the community was marked Active, or restored, on the 10th
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommunityThatStartsAfterTheDueDay_IsFirstChargedNextMonth(bool restored)
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        var start = new DateTimeOffset(2024, 1, 10, 15, 0, 0, TimeSpan.Zero);
        await WithDbAsync(db => db.Communities.Where(c => c.Id == s.CommunityId).ExecuteUpdateAsync(u => restored
            ? u.SetProperty(c => c.RestoredAt, start) : u.SetProperty(c => c.ActivatedAt, start)));

        SetDay(1, 11);
        await RunAsync();
        Assert.Empty(await LedgerAsync(home));

        SetDay(2, 1);
        await RunAsync();
        Assert.Equal(["February 2024 dues"], await DescriptionsAsync(home));
    }

    // US1-AS9
    [Fact]
    public async Task ChangingTheDuesOrDueDay_AppliesFromTheNextMonth()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        await RunAsync();
        SetDay(1, 5);
        (await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{home}"), new { monthlyDues = 200m, dueDay = 20 })).EnsureSuccessStatusCode();

        SetDay(1, 20);
        await RunAsync();
        Assert.Single(await LedgerAsync(home));

        SetDay(2, 20);
        await RunAsync();
        Assert.Equal([185m, 200m], (await LedgerAsync(home)).Select(e => e.ChargeAmount));
    }

    // US1-AS8 and US1-AS9: January was skipped, because the home or the community started after the 1st
    [Theory]
    [InlineData(false, 1, 12)]   // changed in the month that was skipped
    [InlineData(false, 2, 5)]    // and in the month after
    [InlineData(true, 1, 12)]
    [InlineData(true, 2, 5)]
    public async Task ALaterDueDay_DoesntBringASkippedMonthBack(bool communityStarted, int month, int day)
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId, from: communityStarted ? null : Day(1, 10));
        if (communityStarted) await SetActivatedAsync(s.CommunityId, new DateTimeOffset(2024, 1, 10, 15, 0, 0, TimeSpan.Zero));
        if (month == 2)
        {
            SetDay(2, 1);
            await RunAsync();
        }
        SetDay(month, day);
        (await s.Manager.PatchAsJsonAsync(Homes(s.CommunityId, $"/{home}"), new { dueDay = 20 })).EnsureSuccessStatusCode();

        SetDay(1, 31);
        if (month == 1) await RunAsync();
        SetDay(2, 20);
        await RunAsync();

        Assert.Equal(["February 2024 dues"], await DescriptionsAsync(home));
    }

    // US1-AS10
    [Fact]
    public async Task OneHomeThatFails_DoesntStopTheOthers_AndIsChargedByTheNextRun()
    {
        var s = await DuesSetupAsync();
        var homes = new[] { await DuesHomeAsync(s.CommunityId), await DuesHomeAsync(s.CommunityId), await DuesHomeAsync(s.CommunityId) };
        // This home's balance is as high as the column holds, so adding to it fails.
        var broken = homes.Order().First();
        await WithDbAsync(async db =>
        {
            db.LedgerEntries.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(), PropertyId = broken, Sequence = 1, EntryDate = Day(1, 1), Description = "Too much",
                ChargeAmount = 99_999_999m, RunningBalance = 99_999_999m, EntryType = LedgerEntryType.Adjustment,
            });
            await db.SaveChangesAsync();
        });

        var res = await PostDuesAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Equal(1, (await JsonAsync(res)).GetProperty("errors").GetInt32());
        foreach (var home in homes.Where(h => h != broken))
            Assert.Equal(["January 2024 dues"], await DescriptionsAsync(home));

        await WithDbAsync(db => db.LedgerEntries.Where(e => e.PropertyId == broken).ExecuteDeleteAsync());
        await RunAsync();
        foreach (var home in homes)
            Assert.Equal(["January 2024 dues"], await DescriptionsAsync(home));
    }

    // US1-AS11
    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task TheJob_NeedsTheSchedulersSecret(string? secret)
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);

        Assert.Equal(HttpStatusCode.Unauthorized, (await PostDuesAsync(secret)).StatusCode);
        Assert.Empty(await LedgerAsync(home));
    }

    // US1-AS12
    [Fact]
    public async Task AFullBalanceDraft_IsAnnouncedWithTheDuesChargedBeforeIt()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId, dueDay: 15);
        var autopay = await CreateAutopayAsync(home, null);
        await WithDbAsync(db => db.RecurringPayments.Where(r => r.Id == autopay).ExecuteUpdateAsync(u => u.SetProperty(r => r.DraftDay, 20)));
        SetDay(1, 15);
        await RunAsync();   // January's $185.00 is owed

        async Task<decimal> GrossAsync(DateOnly today) => await WithServiceAsync<RecurringDraftService, decimal>(async drafts =>
            (await drafts.PreviewAsync(await WithDbAsync(db => db.RecurringPayments.AsNoTracking().FirstAsync(r => r.Id == autopay)), today)).Gross);

        Assert.Equal(185m, await GrossAsync(Day(1, 15)));   // drafts on January 20
        Assert.Equal(370m, await GrossAsync(Day(1, 21)));   // drafts on February 20, after February's dues on the 15th

        SetDay(2, 12);
        await WithServiceAsync<VariableNoticeService, int>(notices => notices.SendDueNoticesAsync(Day(2, 12)));
        var notice = await WithDbAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync(m => m.DedupKey == $"varnotice:{autopay:N}:2024-02-20:variable_notice_email"));
        Assert.Contains("370.00", notice.PayloadJson);

        // Once February is charged it is part of the balance, not counted twice.
        SetDay(2, 15);
        await RunAsync();
        Assert.Equal(370m, await GrossAsync(Day(2, 16)));
    }

    // US1-AS13
    [Fact]
    public async Task TheDashboard_ShowsSinceWhenTheBalanceIsDue_OrTheNextDueDay()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        var (_, email) = await CreateResidentAsync(home);
        using var resident = await ClientForAsync(email);
        async Task<string?> DueAsync() => (await GetAsync(resident, "dashboard")).GetProperty("balanceDueDate").GetString();
        await RunAsync();

        SetDay(1, 5);
        Assert.Equal("2024-01-01", await DueAsync());

        await PayAsync(resident, 185m);
        Assert.Equal("2024-02-01", await DueAsync());
    }

    // SC-003
    [Fact]
    public async Task FiveHundredHomes_AreChargedInUnderAMinute()
    {
        var s = await DuesSetupAsync();
        await WithDbAsync(async db =>
        {
            db.Properties.AddRange(Enumerable.Range(1, 500).Select(n => HomeRules.NewHome(s.CommunityId, new HomeFields
            {
                Address = $"{n} Elm St", City = "Cary", State = "NC", Zip = "27513", OwnerName = "Maya Ortiz", MonthlyDues = 185m, DueDay = 1,
            }, Clock.UtcNow, Day(1, 1))));
            await db.SaveChangesAsync();
        });

        var watch = Stopwatch.StartNew();
        await RunAsync();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"Took {watch.Elapsed}.");
        Assert.Equal(500, await WithDbAsync(db => db.LedgerEntries.CountAsync(e => e.Property.CommunityId == s.CommunityId)));
    }
}
