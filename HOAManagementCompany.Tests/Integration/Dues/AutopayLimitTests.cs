using System.Net.Http.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Recurring;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Dues;

/// <summary>039 FR-015a: a full-balance autopay never takes more than the resident was told.</summary>
public class AutopayLimitTests(TestDatabaseFixture fixture) : DuesTestBase(fixture)
{
    /// <summary>A home that was charged $185.00 on January 1, in a community with a late fee, and drafts on that day of the month.</summary>
    private async Task<(Setup S, Guid Home, Guid Autopay)> AutopayAsync(int draftDay, int lateAfter = 15)
    {
        var s = await DuesSetupAsync();
        var home = await DuesHomeAsync(s.CommunityId);
        if (lateAfter > 0) await LateFeeAsync(s, lateAfter);
        await RunAsync();
        var autopay = await CreateAutopayAsync(home, null);
        await WithDbAsync(db => db.RecurringPayments.Where(r => r.Id == autopay).ExecuteUpdateAsync(u => u
            .SetProperty(r => r.DraftDay, draftDay).SetProperty(r => r.UpdatedAt, new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero))));
        await WithDbAsync(db => db.Owners.Where(o => o.PropertyId == home).ExecuteUpdateAsync(u => u.SetProperty(o => o.StripeCustomerId, "cus_dues_test")));
        return (s, home, autopay);
    }

    private static async Task LateFeeAsync(Setup s, int days) =>
        (await s.Manager.PutAsJsonAsync($"/api/v1/communities/{s.CommunityId}/dues", new { enabled = true, amount = 25m, days })).EnsureSuccessStatusCode();

    /// <summary>How many notices this schedule has had, after that day's run.</summary>
    private async Task<int> NoticesAsync(Guid autopay, int month, int day)
    {
        SetDay(month, day);
        await WithServiceAsync<VariableNoticeService, int>(notices => notices.SendDueNoticesAsync(Day(month, day)));
        return await WithDbAsync(db => db.OutboxMessages.CountAsync(m => m.DedupKey!.StartsWith($"varnotice:{autopay:N}:")));
    }

    private async Task<decimal> PreviewAsync(Guid autopay, DateOnly day)
    {
        var schedule = await WithDbAsync(db => db.RecurringPayments.AsNoTracking().FirstAsync(r => r.Id == autopay));
        return await WithServiceAsync<RecurringDraftService, decimal>(async drafts => (await drafts.PreviewAsync(schedule, day)).Gross);
    }

    /// <summary>Runs that day's drafts, and says what this home has paid by autopay so far.</summary>
    private async Task<decimal[]> DraftAsync(Guid home, int month, int day)
    {
        SetDay(month, day);
        await WithServiceAsync<RecurringDraftService, object>(async drafts => await drafts.RunDueDraftsAsync(Day(month, day)));
        return await WithDbAsync(db => db.PaymentTransactions.Where(t => t.PropertyId == home).OrderBy(t => t.CreatedAt).Select(t => t.GrossAmount).ToArrayAsync());
    }

    [Fact]
    public async Task WhatIsAddedAfterTheNotice_WaitsForTheNextDraft()
    {
        var (_, home, autopay) = await AutopayAsync(draftDay: 24, lateAfter: 0);
        Assert.Equal(1, await NoticesAsync(autopay, 1, 14));
        await AddAsync(home, LedgerEntryType.Adjustment, charge: 2_000m);

        Assert.Equal(1, await NoticesAsync(autopay, 1, 15));
        Assert.Equal(185m, await PreviewAsync(autopay, Day(1, 24)));
        Assert.Equal([185m], await DraftAsync(home, 1, 24));
        Assert.Equal(2_000m, (await LedgerAsync(home))[^1].RunningBalance);

        // The next draft takes the rest, with February's dues, and is announced.
        SetDay(2, 1);
        await RunAsync();
        Assert.Equal(2, await NoticesAsync(autopay, 2, 14));
        Assert.Equal([185m, 2_185m], await DraftAsync(home, 2, 24));
    }

    [Fact]
    public async Task ALowerBalance_IsDraftedAsItIs()
    {
        var (_, home, autopay) = await AutopayAsync(draftDay: 24, lateAfter: 0);
        await NoticesAsync(autopay, 1, 14);
        await AddAsync(home, LedgerEntryType.Credit, payment: 20m);

        Assert.Equal([165m], await DraftAsync(home, 1, 24));
    }

    // Another payment lowered the balance for a while, and then failed.
    [Fact]
    public async Task ABankPaymentThatFailsAfterTheNotice_DoesntLowerTheDraft()
    {
        var (_, home, autopay) = await AutopayAsync(draftDay: 24, lateAfter: 0);
        await NoticesAsync(autopay, 1, 14);
        var payment = Guid.NewGuid();
        await WithDbAsync(async db =>
        {
            db.PaymentTransactions.Add(new PaymentTransaction
            {
                Id = payment, PropertyId = home, OwnerId = await db.Owners.Where(o => o.PropertyId == home).Select(o => o.Id).FirstAsync(),
                GrossAmount = 185m, Total = 185m, Status = TransactionStatus.Pending, PaymentMethod = PaymentMethod.Ach,
            });
            await db.SaveChangesAsync();
        });
        Assert.Equal(1, await NoticesAsync(autopay, 1, 15));
        Assert.Equal(0m, await PreviewAsync(autopay, Day(1, 24)));
        await WithDbAsync(db => db.PaymentTransactions.Where(t => t.Id == payment).ExecuteDeleteAsync());   // failed: it counts for nothing

        Assert.Equal([185m], await DraftAsync(home, 1, 24));
    }

    /// <summary>Saves the schedule again, as the resident does, here with only the draft day and the limit.</summary>
    private Task SaveAsync(Guid autopay, int draftDay, DateOnly today) => WithDbAsync(async db =>
    {
        var schedule = await db.RecurringPayments.FirstAsync(r => r.Id == autopay);
        schedule.DraftDay = draftDay;
        await WithServiceAsync<RecurringDraftService, object>(async drafts => await drafts.PreviewSavedAsync(schedule, today));
        await db.SaveChangesAsync();
    });

    // The resident only replaced their card.
    [Fact]
    public async Task SavingTheScheduleAgainAfterItsNotice_KeepsTheAnnouncedLimit()
    {
        var (_, home, autopay) = await AutopayAsync(draftDay: 24, lateAfter: 0);
        Assert.Equal(1, await NoticesAsync(autopay, 1, 14));
        await AddAsync(home, LedgerEntryType.Adjustment, charge: 2_000m);
        await SaveAsync(autopay, draftDay: 24, Day(1, 20));

        Assert.Equal(1, await NoticesAsync(autopay, 1, 21));
        Assert.Equal([185m], await DraftAsync(home, 1, 24));
    }

    // The draft was announced for the 14th, and then moved.
    [Fact]
    public async Task ADraftMovedToALaterDay_GetsItsOwnNotice()
    {
        var (_, home, autopay) = await AutopayAsync(draftDay: 14, lateAfter: 0);
        Assert.Equal(1, await NoticesAsync(autopay, 1, 4));
        await SaveAsync(autopay, draftDay: 28, Day(1, 5));
        await AddAsync(home, LedgerEntryType.Adjustment, charge: 2_000m);

        Assert.Equal(2, await NoticesAsync(autopay, 1, 18));
        await AddAsync(home, LedgerEntryType.Adjustment, charge: 50m);
        Assert.Equal([2_185m], await DraftAsync(home, 1, 28));
    }

    // The notices of a run come before its drafts. With a long lead time, March's must not replace the limit for February 1.
    [Fact]
    public async Task ALongLeadTime_DoesntLiftTheLimitOnTheDraftDay()
    {
        var (s, home, autopay) = await AutopayAsync(draftDay: 1, lateAfter: 0);
        await WithDbAsync(async db =>
        {
            db.HoaPaymentConfigs.Add(new HoaPaymentConfig { Id = Guid.NewGuid(), CommunityId = s.CommunityId, VariableNoticeLeadDays = 40 });
            await db.SaveChangesAsync();
        });
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        Assert.Equal(1, await NoticesAsync(autopay, 1, 20));
        SetDay(2, 1);
        await RunAsync();
        await AddAsync(home, LedgerEntryType.Adjustment, charge: 2_000m);

        Assert.Equal(1, await NoticesAsync(autopay, 2, 1));
        Assert.Equal([185m], await DraftAsync(home, 2, 1));
    }

    // A community that is set to no lead time still tells the resident the day before.
    [Fact]
    public async Task NoLeadTime_StillAnnouncesTheDraftADayAhead()
    {
        var (s, home, autopay) = await AutopayAsync(draftDay: 24, lateAfter: 0);
        await WithDbAsync(async db =>
        {
            db.HoaPaymentConfigs.Add(new HoaPaymentConfig { Id = Guid.NewGuid(), CommunityId = s.CommunityId, VariableNoticeLeadDays = 0 });
            await db.SaveChangesAsync();
        });
        Assert.Equal(0, await NoticesAsync(autopay, 1, 22));
        Assert.Equal(1, await NoticesAsync(autopay, 1, 23));
        await AddAsync(home, LedgerEntryType.Adjustment, charge: 2_000m);

        Assert.Equal([185m], await DraftAsync(home, 1, 24));
    }

    // A paid-up home gets no notice, so its draft takes nothing that it wasn't told about.
    [Fact]
    public async Task APaidUpHome_ChargedOnItsDraftDay_IsntDraftedThatMonth()
    {
        var (_, home, autopay) = await AutopayAsync(draftDay: 24, lateAfter: 0);
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        Assert.Equal(0, await NoticesAsync(autopay, 1, 23));
        await AddAsync(home, LedgerEntryType.Adjustment, charge: 2_000m);

        Assert.Empty(await DraftAsync(home, 1, 24));
    }

    [Fact]
    public async Task APaidUpHome_ChargedWhileThereIsTimeToAnnounceIt_GetsItsNotice()
    {
        var (_, home, autopay) = await AutopayAsync(draftDay: 24, lateAfter: 0);
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        Assert.Equal(0, await NoticesAsync(autopay, 1, 14));
        await AddAsync(home, LedgerEntryType.Adjustment, charge: 75m);
        Assert.Equal(1, await NoticesAsync(autopay, 1, 15));
        await AddAsync(home, LedgerEntryType.Adjustment, charge: 2_000m);

        Assert.Equal([75m], await DraftAsync(home, 1, 24));
    }

    // A schedule saved shortly before its draft takes what the resident saw when they saved it.
    [Theory]
    [InlineData(20, 185)]
    [InlineData(1, null)]     // 23 days ahead: the notice will come
    public async Task ASavedSchedule_TakesNoMoreThanItShowed(int savedOn, int? limit)
    {
        var (_, _, autopay) = await AutopayAsync(draftDay: 24, lateAfter: 0);

        var saved = await WithDbAsync(db => db.RecurringPayments.AsNoTracking().FirstAsync(r => r.Id == autopay));
        await WithServiceAsync<RecurringDraftService, object>(async drafts => await drafts.PreviewSavedAsync(saved, Day(1, savedOn)));

        Assert.Equal(limit, saved.NoticeGross);
    }

    // The fee comes before the draft, and the rule after the notice.
    [Fact]
    public async Task ALateFeeTurnedOnAfterTheNotice_IsntDraftedThisMonth()
    {
        var (s, home, autopay) = await AutopayAsync(draftDay: 7, lateAfter: 0);
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        Assert.Equal(1, await NoticesAsync(autopay, 1, 28));
        SetDay(1, 30);
        await LateFeeAsync(s, days: 5);
        SetDay(2, 1);
        await RunAsync();
        SetDay(2, 6);
        await RunAsync();
        Assert.Equal(210m, (await LedgerAsync(home))[^1].RunningBalance);

        Assert.Equal([185m], await DraftAsync(home, 2, 7));
    }

    // FR-015a: dues went up after the notice, so autopay left $15.00 for its next draft. That isn't the resident's doing.
    [Theory]
    [InlineData(TransactionStatus.Succeeded, false)]
    [InlineData(TransactionStatus.Returned, true)]     // The bank sent it back, so the dues were never paid.
    public async Task DuesThatALimitedAutopayDraftLeftUnpaid_GetNoFee_BeforeTheNextDraft(TransactionStatus status, bool fee)
    {
        var (home, _) = await DuesRaisedAfterTheNoticeAsync();
        Assert.Equal([185m], await DraftAsync(home, 2, 1));
        Assert.Equal(15m, (await LedgerAsync(home))[^1].RunningBalance);
        if (status == TransactionStatus.Returned)
        {
            var payment = await WithDbAsync(db => db.PaymentTransactions.Where(t => t.PropertyId == home).Select(t => t.Id).SingleAsync());
            await WithDbAsync(db => db.PaymentTransactions.Where(t => t.Id == payment).ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, status)));
            await AddAsync(home, LedgerEntryType.Reversal, charge: 185m, transaction: payment);
        }
        SetDay(2, 29);
        await RunAsync();
        Assert.Equal(fee ? ["Late fee for February 2024 dues"] : [], await FeesAsync(home));

        // The next draft takes the rest. Had it not, the dues would be late now.
        SetDay(3, 2);
        await RunAsync();
        Assert.Equal(["Late fee for February 2024 dues"], await FeesAsync(home));
    }

    [Theory]
    [InlineData("cancelled", 2, 17)]
    [InlineData("moved", 3, 21)]        // The draft day is the 20th now, and February was drafted: the next one is March 20.
    [InlineData("nothing charged", 2, 16)]
    public async Task TheExcuse_LastsUntilTheNextDraft_AndNeedsADraft(string what, int month, int day)
    {
        var (home, autopay) = await DuesRaisedAfterTheNoticeAsync();
        // Without a customer at Stripe nothing can be charged, and no payment is recorded.
        if (what == "nothing charged") await WithDbAsync(db => db.Owners.Where(o => o.PropertyId == home).ExecuteUpdateAsync(u => u.SetProperty(o => o.StripeCustomerId, (string?)null)));
        Assert.Equal(what == "nothing charged" ? [] : [185m], await DraftAsync(home, 2, 1));
        if (what == "moved") await WithDbAsync(db => db.RecurringPayments.Where(r => r.Id == autopay).ExecuteUpdateAsync(u => u.SetProperty(r => r.DraftDay, 20)));

        SetDay(Day(month, day).AddDays(-1).Month, Day(month, day).AddDays(-1).Day);
        await RunAsync();
        Assert.DoesNotContain("Late fee for February 2024 dues", await FeesAsync(home));

        if (what == "cancelled") await WithDbAsync(db => db.RecurringPayments.Where(r => r.Id == autopay).ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, "inactive")));
        SetDay(month, day);
        await RunAsync();
        Assert.Contains("Late fee for February 2024 dues", await FeesAsync(home));
    }

    // Stripe charged, its answer was lost, and the sweep recorded the payment later.
    [Fact]
    public async Task ALimitedDraftThatTheSweepRecords_IsExcusedToo()
    {
        var (home, autopay) = await DuesRaisedAfterTheNoticeAsync();
        // Its own card, because the run drafts every home in the shared database.
        var card = $"pm_{autopay:N}";
        await WithDbAsync(db => db.RecurringPayments.Where(r => r.Id == autopay).ExecuteUpdateAsync(u => u.SetProperty(r => r.VaultedPaymentMethodId, card)));
        Stripe.LoseAnswer.Add(card);
        Assert.Empty(await DraftAsync(home, 2, 1));
        var charge = await Stripe.FindRecurringChargeAsync("cus_dues_test", autopay, "2024-02", Day(2, 1));
        await WithServiceAsync<RecurringDraftService, bool>(async drafts =>
        {
            await drafts.RecordLostChargeAsync(charge!.Id, autopay, "2024-02", Day(2, 1));
            return true;
        });
        Assert.Equal(15m, (await LedgerAsync(home))[^1].RunningBalance);

        SetDay(2, 29);
        await RunAsync();

        Assert.Empty(await FeesAsync(home));
    }

    // Nothing was announced, so nothing was drafted, and the dues wait for the next draft.
    [Fact]
    public async Task ADraftLimitedToNothing_IsExcusedToo()
    {
        var (s, home, autopay) = await AutopayAsync(draftDay: 1);
        await AddAsync(home, LedgerEntryType.Payment, payment: 370m);   // January's and February's dues
        Assert.Equal(0, await NoticesAsync(autopay, 1, 22));
        await WithDbAsync(db => db.Properties.Where(p => p.Id == home).ExecuteUpdateAsync(u => u.SetProperty(p => p.MonthlyAssessment, 200m)));
        SetDay(2, 1);
        await RunAsync();
        Assert.Empty(await DraftAsync(home, 2, 1));

        SetDay(2, 29);
        await RunAsync();
        Assert.Empty(await FeesAsync(home));
        // The settings page names the first day after the next draft.
        Assert.Equal("2024-03-02", (await GetAsync(s.Manager, $"communities/{s.CommunityId}/dues")).GetProperty("lateFee").GetProperty("firstPossible").GetString());
        SetDay(3, 2);
        await RunAsync();
        Assert.Equal(["Late fee for February 2024 dues"], await FeesAsync(home));
    }

    /// <summary>The notice for February 1 said $185.00, and then the dues went up to $200.00, charged that day.</summary>
    private async Task<(Guid Home, Guid Autopay)> DuesRaisedAfterTheNoticeAsync()
    {
        var (_, home, autopay) = await AutopayAsync(draftDay: 1);
        await AddAsync(home, LedgerEntryType.Payment, payment: 185m);
        Assert.Equal(1, await NoticesAsync(autopay, 1, 22));
        await WithDbAsync(db => db.Properties.Where(p => p.Id == home).ExecuteUpdateAsync(u => u.SetProperty(p => p.MonthlyAssessment, 200m)));
        SetDay(2, 1);
        await RunAsync();
        return (home, autopay);
    }
}
