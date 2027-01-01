using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Recurring;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Dues;

/// <summary>039 US2: one late fee rule for a community, off until someone turns it on.</summary>
public class LateFeeTests(TestDatabaseFixture fixture) : DuesTestBase(fixture)
{
    private readonly BeforeTakingTheLock _beforeLock = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        base.ConfigureTestServices(services);
        services.ConfigureDbContext<ApplicationDbContext>(o => o.AddInterceptors(_beforeLock));
    }

    private static string Rule(Guid communityId) => $"/api/v1/communities/{communityId}/dues";

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, Guid communityId, decimal? amount = 25m, int? days = 15, bool enabled = true) =>
        client.PutAsJsonAsync(Rule(communityId), new { enabled, amount, days });

    private static async Task<JsonElement> SaveAsync(HttpClient client, Guid communityId, decimal? amount = 25m, int? days = 15, bool enabled = true)
    {
        var res = await PutAsync(client, communityId, amount, days, enabled);
        res.EnsureSuccessStatusCode();
        return (await JsonAsync(res)).GetProperty("lateFee");
    }

    /// <summary>A community with a $25.00 fee after 15 days from January 1, and a home that was charged that day.</summary>
    private async Task<(Setup S, Guid Home)> ChargedAsync()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        await SaveAsync(s.Manager, s.CommunityId);
        await RunAsync();
        return (s, home);
    }

    // US2-AS1
    [Fact]
    public async Task WithoutARule_NoFeeIsCharged_OrMentioned()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        var (_, email) = await CreateResidentAsync(home);
        await RunAsync();
        SetDay(2, 29);
        await RunAsync();

        Assert.Equal(["January 2024 dues", "February 2024 dues"], await DescriptionsAsync(home));
        using var resident = await ClientForAsync(email);
        var property = await GetAsync(resident, "property");
        Assert.Equal((0m, 0), (property.GetProperty("lateFeeAmount").GetDecimal(), property.GetProperty("lateFeeGraceDays").GetInt32()));
        var rule = (await JsonAsync(await s.Manager.GetAsync(Rule(s.CommunityId)))).GetProperty("lateFee");
        Assert.False(rule.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, rule.GetProperty("appliesFrom").ValueKind);
    }

    // US2-AS2, US2-AS3
    [Fact]
    public async Task UnpaidDues_GetOneFee_OnTheDayItIsDue_AndNeverAnother()
    {
        var (s, home) = await ChargedAsync();
        var partlyPaid = await DuesHomeAsync(s.CommunityId);
        await RunAsync();
        await AddAsync(partlyPaid, LedgerEntryType.Payment, payment: 184.99m);

        SetDay(1, 15);
        await RunAsync();
        Assert.Single(await LedgerAsync(home));

        SetDay(1, 16);
        Assert.Equal(0, (await RunAsync()).GetProperty("charged").GetInt32());

        var fee = (await LedgerAsync(home))[^1];
        Assert.Equal(("Late fee for January 2024 dues", 25m, 210m), (fee.Description, fee.ChargeAmount, fee.RunningBalance));
        Assert.Equal((LedgerEntryType.LateFee, Day(1, 16), Day(1, 1)), (fee.EntryType, fee.EntryDate, fee.DuesMonth));
        Assert.Equal("Late fee for January 2024 dues", (await DescriptionsAsync(partlyPaid))[^1]);

        await RunAsync();
        SetDay(1, 31);
        await RunAsync();
        Assert.Equal(2, (await LedgerAsync(home)).Count);

        // Each missed month has its own.
        SetDay(2, 1);
        await RunAsync();
        SetDay(2, 16);
        await RunAsync();
        Assert.Equal(["January 2024 dues", "Late fee for January 2024 dues", "February 2024 dues", "Late fee for February 2024 dues"], await DescriptionsAsync(home));
    }

    // US2-AS3
    [Fact]
    public async Task TwoRunsAtTheSameMoment_ChargeOneFee()
    {
        var (_, home) = await ChargedAsync();
        SetDay(1, 16);

        _beforeLock.WaitForBoth();
        var runs = await Task.WhenAll(PostDuesAsync(), PostDuesAsync());

        Assert.True(_beforeLock.BothArrived);
        Assert.All(runs, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(["January 2024 dues", "Late fee for January 2024 dues"], await DescriptionsAsync(home));
    }

    // US2-AS4
    [Fact]
    public async Task DuesThatArePaid_OrStillClearing_GetNoFee()
    {
        var (s, paid) = await ChargedAsync();
        var clearing = await DuesHomeAsync(s.CommunityId);
        // Paid its dues, and owes only for a key.
        var owesForAKey = await DuesHomeAsync(s.CommunityId);
        await RunAsync();
        await AddAsync(paid, LedgerEntryType.Payment, payment: 185m);
        await AddAsync(owesForAKey, LedgerEntryType.Adjustment, charge: 75m);
        await AddAsync(owesForAKey, LedgerEntryType.Payment, payment: 185m);
        var payment = await WithDbAsync(async db =>
        {
            var txn = new PaymentTransaction
            {
                Id = Guid.NewGuid(), PropertyId = clearing, OwnerId = await db.Owners.Where(o => o.PropertyId == clearing).Select(o => o.Id).FirstAsync(),
                GrossAmount = 185m, Total = 185m, Status = TransactionStatus.Pending, PaymentMethod = PaymentMethod.Ach,
            };
            db.PaymentTransactions.Add(txn);
            await db.SaveChangesAsync();
            return txn.Id;
        });

        SetDay(1, 16);
        await RunAsync();
        foreach (var home in new[] { paid, clearing, owesForAKey })
            Assert.DoesNotContain(await LedgerAsync(home), e => e.EntryType == LedgerEntryType.LateFee);

        // The bank sent it back, so the dues were never paid.
        await WithDbAsync(db => db.PaymentTransactions.Where(t => t.Id == payment).ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, TransactionStatus.Failed)));
        await RunAsync();
        Assert.Contains("Late fee for January 2024 dues", await DescriptionsAsync(clearing));
    }

    // US2-AS5, FR-007
    [Theory]
    [InlineData("off", 25, 15)]
    [InlineData("on", 30, 15)]   // raised
    [InlineData("on", 25, 10)]   // fewer days
    public async Task AStricterRule_DoesntReachBack(string before, int amount, int days)
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        if (before == "on") await SaveAsync(s.Manager, s.CommunityId);
        await RunAsync();
        SetDay(1, 5);

        var rule = await SaveAsync(s.Manager, s.CommunityId, amount, days);
        Assert.Equal("2024-01-05", rule.GetProperty("appliesFrom").GetString());
        Assert.Equal(Day(2, 1).AddDays(days).ToString("yyyy-MM-dd"), rule.GetProperty("firstPossible").GetString());

        SetDay(1, 31);
        await RunAsync();
        Assert.Single(await LedgerAsync(home));

        SetDay(2, 1);
        await RunAsync();
        SetDay(2, 16);
        await RunAsync();
        Assert.Equal(["January 2024 dues", "February 2024 dues", "Late fee for February 2024 dues"], await DescriptionsAsync(home));
        Assert.Equal(amount, (await LedgerAsync(home))[^1].ChargeAmount);
    }

    // FR-007: a looser rule goes on covering dues it covered before, at the new terms.
    [Fact]
    public async Task ALooserRule_KeepsItsStart()
    {
        var (s, home) = await ChargedAsync();
        SetDay(1, 5);
        Assert.Equal("2024-01-01", (await SaveAsync(s.Manager, s.CommunityId, 20m, 20)).GetProperty("appliesFrom").GetString());

        SetDay(1, 20);
        await RunAsync();
        Assert.Single(await LedgerAsync(home));
        SetDay(1, 21);
        await RunAsync();
        Assert.Equal(20m, (await LedgerAsync(home))[^1].ChargeAmount);
    }

    [Fact]
    public async Task TurningItOff_StopsNewFees_AndRemembersTheRule()
    {
        var (s, home) = await ChargedAsync();
        SetDay(1, 5);
        var off = await SaveAsync(s.Manager, s.CommunityId, null, null, enabled: false);
        Assert.Equal((false, 25m, 15), (off.GetProperty("enabled").GetBoolean(), off.GetProperty("amount").GetDecimal(), off.GetProperty("days").GetInt32()));

        SetDay(1, 31);
        await RunAsync();
        Assert.Single(await LedgerAsync(home));
        Assert.Single(LogSink.JsonLines, l => l.Contains("LateFeeRuleChange") && l.Contains(s.CommunityId.ToString()) && l.Contains("\"TurnedOff\""));
    }

    // US2-AS6
    [Theory]
    [InlineData(LedgerEntryType.Reversal, false)]     // returned by the bank
    [InlineData(LedgerEntryType.Chargeback, false)]
    [InlineData(LedgerEntryType.Reversal, true)]      // a check that was undone
    public async Task APaymentThatWasReturned_LeavesTheDuesUnpaid(LedgerEntryType type, bool undo)
    {
        var (_, home) = await ChargedAsync();
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        await AddAsync(home, type, charge: 185m, undoes: undo ? (await LedgerAsync(home))[^1].Id : null);

        SetDay(1, 16);
        await RunAsync();

        Assert.Equal("Late fee for January 2024 dues", (await DescriptionsAsync(home))[^1]);
    }

    // Edge cases: dues or a fee that were undone
    [Fact]
    public async Task UndoneDues_GetNoFee_AndAnUndoneFee_IsntChargedAgain()
    {
        var (s, undoneDues) = await ChargedAsync();
        var undoneFee = await DuesHomeAsync(s.CommunityId);
        await RunAsync();
        await AddAsync(undoneDues, LedgerEntryType.Credit, payment: 185m, undoes: (await LedgerAsync(undoneDues))[0].Id);
        // It owes something else, so the home is looked at.
        await AddAsync(undoneDues, LedgerEntryType.Adjustment, charge: 75m);
        SetDay(1, 16);
        await RunAsync();
        await AddAsync(undoneFee, LedgerEntryType.Credit, payment: 25m, undoes: (await LedgerAsync(undoneFee))[1].Id);

        SetDay(1, 17);
        await RunAsync();

        Assert.DoesNotContain(await LedgerAsync(undoneDues), e => e.DuesMonth is not null && e.EntryType == LedgerEntryType.LateFee);
        Assert.Equal(["January 2024 dues", "Late fee for January 2024 dues", "Credit"], await DescriptionsAsync(undoneFee));
    }

    // US2-AS7, FR-016
    [Fact]
    public async Task SavingTheRule_SaysWhenItStarts_AndResidentsSeeIt()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        await DuesHomeAsync(s.CommunityId, dues: 240m, dueDay: 15);
        await DuesHomeAsync(s.CommunityId, dues: 0m);
        var (_, email) = await CreateResidentAsync(home);

        var res = await JsonAsync(await PutAsync(s.Manager, s.CommunityId));

        var rule = res.GetProperty("lateFee");
        Assert.Equal(("2024-01-01", "2024-01-16"), (rule.GetProperty("appliesFrom").GetString(), rule.GetProperty("firstPossible").GetString()));
        Assert.Equal((2, 425m, true), (res.GetProperty("homes").GetInt32(), res.GetProperty("monthlyTotal").GetDecimal(), res.GetProperty("canWrite").GetBoolean()));
        // Charged on January 1 and not late yet: still the 16th.
        await RunAsync();
        SetDay(1, 10);
        Assert.Equal("2024-01-16", (await GetAsync(s.Manager, $"communities/{s.CommunityId}/dues")).GetProperty("lateFee").GetProperty("firstPossible").GetString());

        using var resident = await ClientForAsync(email);
        var property = await GetAsync(resident, "property");
        Assert.Equal((25m, 15), (property.GetProperty("lateFeeAmount").GetDecimal(), property.GetProperty("lateFeeGraceDays").GetInt32()));
    }

    // US2-AS8
    [Theory]
    [InlineData("25", 0, "days")]
    [InlineData("25", 61, "days")]
    [InlineData("25", null, "days")]
    [InlineData("0", 15, "amount")]
    [InlineData("1000.01", 15, "amount")]
    [InlineData("25.005", 15, "amount")]
    [InlineData(null, 15, "amount")]
    public async Task AWrongRule_IsRefusedAtItsField_AndNothingIsSaved(string? amount, int? days, string field)
    {
        var s = await DuesSetupAsync();

        var res = await PutAsync(s.Manager, s.CommunityId, amount is null ? null : decimal.Parse(amount), days);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal(field, (await JsonAsync(res)).GetProperty("errors").EnumerateArray().Single().GetProperty("field").GetString());
        Assert.False(await WithDbAsync(db => db.CommunityDuesSettings.AnyAsync(x => x.CommunityId == s.CommunityId)));
    }

    // US2-AS9
    [Fact]
    public async Task OnlyManagersAndTheCompanysAdministrators_MayReadOrChangeTheRule()
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        var outsider = await DuesSetupAsync();
        async Task<HttpClient> StaffAsync(CommunityRole role) => await ClientForAsync((await CreateStaffAsync(s.CommunityId, role)).Email);
        foreach (var client in new[]
                 {
                     await StaffAsync(CommunityRole.BoardMember), await StaffAsync(CommunityRole.Accountant),
                     await ClientForAsync((await CreateResidentAsync(home)).Email), outsider.Manager,
                 })
        {
            foreach (var res in new[] { await client.GetAsync(Rule(s.CommunityId)), await PutAsync(client, s.CommunityId) })
                Assert.Equal((HttpStatusCode.Forbidden, "FORBIDDEN"), (res.StatusCode, await CodeAsync(res)));
        }
        Assert.False(await WithDbAsync(db => db.CommunityDuesSettings.AnyAsync(x => x.CommunityId == s.CommunityId)));

        using var admin = await ClientForAsync((await CreateCompanyAdminAsync(s.CompanyId)).Email);
        Assert.True((await SaveAsync(admin, s.CommunityId)).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task AnArchivedCommunitysRule_CanBeReadByAnAdministrator_AndNotChanged()
    {
        var s = await DuesSetupAsync();
        await SaveAsync(s.Manager, s.CommunityId);
        await WithDbAsync(db => db.Communities.Where(c => c.Id == s.CommunityId).ExecuteUpdateAsync(u => u.SetProperty(c => c.Status, CommunityStatus.Archived)));
        using var admin = await ClientForAsync((await CreateCompanyAdminAsync(s.CompanyId)).Email);

        var read = await GetAsync(admin, $"communities/{s.CommunityId}/dues");
        Assert.False(read.GetProperty("canWrite").GetBoolean());
        Assert.Equal(JsonValueKind.Null, read.GetProperty("lateFee").GetProperty("firstPossible").ValueKind);
        var res = await PutAsync(admin, s.CommunityId, 30m);
        Assert.Equal((HttpStatusCode.Conflict, "COMMUNITY_ARCHIVED"), (res.StatusCode, await CodeAsync(res)));
    }

    // FR-006, US2-AS4: January was paid in time, so February's fee must not take January's money.
    [Fact]
    public async Task OneMonthsFee_NeverMakesAnotherMonthLate_WhateverTheCommunitysOrder()
    {
        var (s, home) = await ChargedAsync();
        await WithDbAsync(async db =>
        {
            db.HoaPaymentConfigs.Add(new HoaPaymentConfig { Id = Guid.NewGuid(), CommunityId = s.CommunityId, AllocationOrderJson = "[\"LateFee\",\"RegularAssessment\"]" });
            await db.SaveChangesAsync();
        });
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        SetDay(2, 1);
        await RunAsync();
        SetDay(2, 16);
        await RunAsync();
        await RunAsync();

        Assert.Equal(["Late fee for February 2024 dues"], (await LedgerAsync(home)).Where(e => e.EntryType == LedgerEntryType.LateFee).Select(e => e.Description));
    }

    // FR-006, US2-AS4: a home that is behind pays each later month in time, so it gets one fee, for the month it missed.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]    // January was charged before the community had a late fee, so it gets none.
    public async Task AMissedMonth_NeverMakesLaterMonthsLate_WhenTheyArePaidInTime(bool ruleInJanuary)
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        if (ruleInJanuary) await SaveAsync(s.Manager, s.CommunityId);
        await RunAsync();
        SetDay(1, 20);
        await RunAsync();
        if (!ruleInJanuary) await SaveAsync(s.Manager, s.CommunityId);

        foreach (var month in new[] { 2, 3 })
        {
            SetDay(month, 1);
            await RunAsync();
            await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
            SetDay(month, 16);
            await RunAsync();
        }
        Assert.Equal(ruleInJanuary ? ["Late fee for January 2024 dues"] : [], await FeesAsync(home));

        // What it paid for February and March doesn't count twice: April is missed.
        SetDay(4, 1);
        await RunAsync();
        SetDay(4, 16);
        await RunAsync();
        Assert.Equal("Late fee for April 2024 dues", (await FeesAsync(home))[^1]);
    }

    // FR-006: February was paid in time. A later deadline must not give its money to January, which has its fee.
    [Theory]
    [InlineData(true)]     // restored on February 20
    [InlineData(false)]    // 35 days instead of 15
    public async Task ALaterDeadline_DoesntMoveAnInTimePayment_ToTheMonthThatWasMissed(bool restored)
    {
        var (s, home) = await ChargedAsync();
        SetDay(1, 16);
        await RunAsync();
        SetDay(2, 1);
        await RunAsync();
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        SetDay(2, 20);
        if (restored) await WithDbAsync(db => db.Communities.Where(c => c.Id == s.CommunityId).ExecuteUpdateAsync(u => u.SetProperty(c => c.RestoredAt, Clock.UtcNow)));
        else await SaveAsync(s.Manager, s.CommunityId, days: 35);

        SetDay(3, 10);
        await RunAsync();

        Assert.Equal(["Late fee for January 2024 dues"], await FeesAsync(home));
    }

    // FR-006: paid on January 28, which is late for January and before February is charged. It covers January.
    [Fact]
    public async Task APaymentBeforeTheNextDues_CoversTheMissedMonthFirst()
    {
        var (_, home) = await ChargedAsync();
        SetDay(1, 28);
        await RunAsync();
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        SetDay(2, 1);
        await RunAsync();
        SetDay(2, 16);
        await RunAsync();

        Assert.Equal(["Late fee for January 2024 dues", "Late fee for February 2024 dues"], await FeesAsync(home));
    }

    // US2-AS6: the card payment for January was partly refunded, and then disputed in full.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]     // The community won, and got the $185.00 back: only the $50.00 is missing, and January stays unpaid in part.
    public async Task ADisputeAfterAPartialRefund_CountsAgainstItsOwnPaymentOnly(bool won)
    {
        var (_, home) = await ChargedAsync();
        var payment = await WithDbAsync(async db =>
        {
            var txn = new PaymentTransaction
            {
                Id = Guid.NewGuid(), PropertyId = home, OwnerId = await db.Owners.Where(o => o.PropertyId == home).Select(o => o.Id).FirstAsync(),
                GrossAmount = 185m, Total = 185m, Status = TransactionStatus.Disputed, PaymentMethod = PaymentMethod.Card, CreatedAt = Clock.UtcNow,
            };
            db.PaymentTransactions.Add(txn);
            await db.SaveChangesAsync();
            return txn.Id;
        });
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m, transaction: payment);
        if (won)
        {
            await DisputedAsync();
            await AddAsync(home, LedgerEntryType.Credit, payment: 185m, transaction: payment);
        }
        SetDay(2, 1);
        await RunAsync();
        Assert.Equal(won ? ["Late fee for January 2024 dues"] : [], await FeesAsync(home));
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        SetDay(2, 10);
        if (!won) await DisputedAsync();

        SetDay(2, 16);
        await RunAsync();

        Assert.Equal(["Late fee for January 2024 dues"], await FeesAsync(home));

        async Task DisputedAsync()
        {
            await AddAsync(home, LedgerEntryType.Refund, charge: 50m, transaction: payment);
            await AddAsync(home, LedgerEntryType.Chargeback, charge: 185m, transaction: payment);
        }
    }

    // FR-006: a bank payment made in time stays in time when it settles after the deadline.
    [Fact]
    public async Task APaymentMadeInTime_ThatSettlesLater_IsntLate()
    {
        var (_, home) = await ChargedAsync();
        SetDay(1, 16);
        await RunAsync();
        SetDay(2, 1);
        await RunAsync();
        SetDay(2, 14);
        var payment = await WithDbAsync(async db =>
        {
            var txn = new PaymentTransaction
            {
                Id = Guid.NewGuid(), PropertyId = home, OwnerId = await db.Owners.Where(o => o.PropertyId == home).Select(o => o.Id).FirstAsync(),
                GrossAmount = 185m, Total = 185m, Status = TransactionStatus.Pending, PaymentMethod = PaymentMethod.Ach, CreatedAt = Clock.UtcNow,
            };
            db.PaymentTransactions.Add(txn);
            await db.SaveChangesAsync();
            return txn.Id;
        });
        SetDay(2, 17);
        await RunAsync();
        SetDay(2, 18);
        await WithDbAsync(db => db.PaymentTransactions.Where(t => t.Id == payment).ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, TransactionStatus.Succeeded)));
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m, transaction: payment);
        await RunAsync();

        Assert.Equal(["Late fee for January 2024 dues"], await FeesAsync(home));
    }

    // US2-AS6: what the bank takes back is the payment it belongs to, not the latest one.
    [Fact]
    public async Task AReturnedPayment_LeavesItsOwnMonthUnpaid()
    {
        var (_, home) = await ChargedAsync();
        var payment = await WithDbAsync(async db =>
        {
            var txn = new PaymentTransaction
            {
                Id = Guid.NewGuid(), PropertyId = home, OwnerId = await db.Owners.Where(o => o.PropertyId == home).Select(o => o.Id).FirstAsync(),
                GrossAmount = 185m, Total = 185m, Status = TransactionStatus.Succeeded, PaymentMethod = PaymentMethod.Ach, CreatedAt = Clock.UtcNow,
            };
            db.PaymentTransactions.Add(txn);
            await db.SaveChangesAsync();
            return txn.Id;
        });
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m, transaction: payment);
        SetDay(2, 1);
        await RunAsync();
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        SetDay(2, 3);
        await AddAsync(home, LedgerEntryType.Reversal, charge: 185m, transaction: payment);

        SetDay(2, 16);
        await RunAsync();

        Assert.Equal(["Late fee for January 2024 dues"], await FeesAsync(home));
    }

    // FR-006: while the community was archived nobody could pay.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]     // It came back to Onboarding, and was marked Active on February 20.
    public async Task DaysBeforeARestore_DontCount(bool toOnboarding)
    {
        var (s, home) = await ChargedAsync();
        await WithDbAsync(db => db.Communities.Where(c => c.Id == s.CommunityId).ExecuteUpdateAsync(u => u
            .SetProperty(c => c.RestoredAt, new DateTimeOffset(2024, 2, toOnboarding ? 3 : 20, 15, 0, 0, TimeSpan.Zero))
            .SetProperty(c => c.ActivatedAt, c => toOnboarding ? new DateTimeOffset(2024, 2, 20, 15, 0, 0, TimeSpan.Zero) : c.ActivatedAt)));

        SetDay(2, 20);
        await RunAsync();
        Assert.Single(await LedgerAsync(home));
        Assert.Equal("2024-03-06", (await GetAsync(s.Manager, $"communities/{s.CommunityId}/dues")).GetProperty("lateFee").GetProperty("firstPossible").GetString());

        SetDay(3, 5);
        await RunAsync();
        Assert.DoesNotContain(await LedgerAsync(home), e => e.EntryType == LedgerEntryType.LateFee);
        SetDay(3, 6);
        await RunAsync();
        Assert.Contains("Late fee for January 2024 dues", await DescriptionsAsync(home));
    }

    // FR-015: what is announced is what is drafted.
    [Theory]
    [InlineData(20, 1, 210)]    // the fee comes on the 16th, before the draft
    [InlineData(16, 1, 210)]    // on the day of the draft, which is later that day
    [InlineData(15, 1, 185)]
    [InlineData(5, 2, 395)]     // January's dues and fee, and February's dues
    public async Task AnAutopayNotice_IncludesTheLateFeeChargedBeforeTheDraft(int draftDay, int draftMonth, int expected)
    {
        var (_, home) = await ChargedAsync();
        var autopay = await CreateAutopayAsync(home, null);
        await WithDbAsync(db => db.RecurringPayments.Where(r => r.Id == autopay).ExecuteUpdateAsync(u => u.SetProperty(r => r.DraftDay, draftDay)));
        var schedule = await WithDbAsync(db => db.RecurringPayments.AsNoTracking().FirstAsync(r => r.Id == autopay));
        SetDay(1, 10);

        var announced = await WithServiceAsync<RecurringDraftService, decimal>(async drafts => (await drafts.PreviewAsync(schedule, Day(1, 10))).Gross);

        Assert.Equal(expected, announced);
        for (var day = Day(1, 11); day <= Day(draftMonth, draftDay); day = day.AddDays(1))
        {
            SetDay(day.Month, day.Day);
            await RunAsync();
        }
        Assert.Equal(expected, await WithServiceAsync<RecurringDraftService, decimal>(drafts => drafts.ResolveGrossAsync(schedule)));
    }

    // US2-AS7: a fee can come up to 60 days after the dues, which is more than a month back.
    [Fact]
    public async Task TheNextFee_IsNamed_EvenForDuesChargedTwoMonthsAgo()
    {
        var s = await DuesSetupAsync();
        await DuesHomeAsync(s.CommunityId, dueDay: 10);
        await SaveAsync(s.Manager, s.CommunityId, days: 60);
        SetDay(1, 10);
        await RunAsync();

        SetDay(3, 5);
        var rule = await SaveAsync(s.Manager, s.CommunityId, 20m, 60);

        Assert.Equal("2024-03-10", rule.GetProperty("firstPossible").GetString());
    }

    // US2-AS7: the bank sent January's payment back after the deadline, so the next run charges the fee.
    [Fact]
    public async Task TheNextFee_IsToday_WhenAPaymentWasReturnedAfterTheDeadline()
    {
        var (s, home) = await ChargedAsync();
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        async Task<string?> NextAsync() => (await GetAsync(s.Manager, $"communities/{s.CommunityId}/dues")).GetProperty("lateFee").GetProperty("firstPossible").GetString();
        SetDay(1, 20);
        Assert.Equal("2024-02-16", await NextAsync());

        await AddAsync(home, LedgerEntryType.Reversal, charge: 185m);

        Assert.Equal("2024-01-20", await NextAsync());
        await RunAsync();
        Assert.Equal(["Late fee for January 2024 dues"], await FeesAsync(home));
        Assert.Equal("2024-02-16", await NextAsync());
    }

    // US2-AS10
    [Fact]
    public async Task ARetiredHome_GetsNoFee()
    {
        var (_, home) = await ChargedAsync();
        await WithDbAsync(db => db.Properties.Where(p => p.Id == home).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PropertyStatuses.Retired)));

        SetDay(1, 16);
        await RunAsync();

        Assert.Single(await LedgerAsync(home));
    }
}
