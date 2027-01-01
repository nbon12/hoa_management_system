using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Payments.Dues;
using HOAManagementCompany.Features.Payments.Ledger;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Payments;

/// <summary>039: which months are due, and what is unpaid.</summary>
public class DuesScheduleTests
{
    private static DateOnly D(string date) => DateOnly.Parse(date);

    [Theory]
    [InlineData("2027-02-01", 31, "2027-02-28")]
    [InlineData("2028-02-01", 30, "2028-02-29")]
    [InlineData("2027-04-01", 31, "2027-04-30")]
    [InlineData("2027-01-01", 31, "2027-01-31")]
    [InlineData("2027-01-01", 0, "2027-01-01")]
    public void ADueDayPastTheEndOfTheMonth_IsItsLastDay(string month, int dueDay, string expected) =>
        Assert.Equal(D(expected), DuesSchedule.DueDate(D(month), dueDay));

    [Theory]
    [InlineData(1, "2026-01-01", "2027-01-01", "2026-12-01,2027-01-01")]
    [InlineData(2, "2026-01-01", "2027-01-01", "2026-12-01")]
    [InlineData(1, "2026-12-02", "2027-01-01", "2027-01-01")]
    [InlineData(1, "2027-01-02", "2027-01-31", "")]
    [InlineData(28, "2026-01-01", "2027-03-27", "2027-02-01")]
    public void MonthsDue_LooksBackOneMonth_AndNotBeforeTheStart(int dueDay, string start, string today, string expected) =>
        Assert.Equal(expected, string.Join(",", DuesSchedule.MonthsDue(dueDay, D(start), D(today), D(today), new HashSet<DateOnly>()).Select(m => m.ToString("yyyy-MM-dd"))));

    [Theory]
    [InlineData(1, "2027-01-01", "2027-01-01")]    // due today, not charged yet
    [InlineData(1, "2027-01-02", "2027-02-01")]
    [InlineData(1, "2027-03-15", "2027-04-01")]
    public void NextDueDate_IsTheFirstFromTheStart(int dueDay, string start, string expected) =>
        Assert.Equal(D(expected), DuesSchedule.NextDueDate(dueDay, D(start), D("2027-01-01"), new HashSet<DateOnly>()));

    [Fact]
    public void Start_IsTheLatestOfTheDaysThatMatter()
    {
        Assert.Equal(D("2027-01-05"), DuesSchedule.Start(D("2027-01-05"), null, null));
        Assert.Equal(D("2027-01-06"), DuesSchedule.Start(D("2027-01-05"), D("2027-01-06"), null));
        Assert.Equal(D("2027-01-07"), DuesSchedule.Start(D("2027-01-05"), D("2027-01-06"), D("2027-01-07")));
    }

    [Theory]
    [InlineData(1, "2027-01-10", "2027-02-01")]    // January was skipped, and stays skipped
    [InlineData(10, "2027-01-10", "2027-01-10")]
    [InlineData(28, "2027-01-10", "2027-01-10")]   // January is still to come
    [InlineData(1, "2026-12-15", "2027-01-01")]
    public void ANewDueDay_DoesntBringASkippedMonthBack(int oldDueDay, string start, string expected) =>
        Assert.Equal(D(expected), DuesSchedule.StartAfterNewDueDay(oldDueDay, D(start)));

    private static LedgerLine Line(LedgerEntryType type, decimal charge, decimal payment, string date, Guid? undoes = null) =>
        new(Guid.NewGuid(), type, D(date), charge, payment, null, undoes);

    private static (string Type, decimal Amount)[] Unpaid(params LedgerLine[] lines) =>
        OpenCharges.Of(lines, AllocationService.DefaultOrder).Unpaid.Select(c => (c.Category.ToString(), c.Amount)).ToArray();

    // FR-012: otherwise the $25.00 given back for the fee would pay for dues, and leave the fee owed.
    [Fact]
    public void AnUndoneEntryAndItsUndo_CancelOut()
    {
        var fee = Line(LedgerEntryType.LateFee, 25m, 0m, "2027-01-16");
        Assert.Equal([("RegularAssessment", 185m)],
            Unpaid(Line(LedgerEntryType.RegularAssessment, 185m, 0m, "2027-01-01"), fee, Line(LedgerEntryType.Credit, 0m, 25m, "2027-01-17", fee.Id)));

        var check = Line(LedgerEntryType.Payment, 0m, 185m, "2027-01-05");
        Assert.Equal([("RegularAssessment", 185m)],
            Unpaid(Line(LedgerEntryType.RegularAssessment, 185m, 0m, "2027-01-01"), check, Line(LedgerEntryType.Reversal, 185m, 0m, "2027-01-09", check.Id)));
    }

    [Theory]
    [InlineData(LedgerEntryType.Reversal)]
    [InlineData(LedgerEntryType.Chargeback)]
    [InlineData(LedgerEntryType.Refund)]
    public void MoneyThatWasReturned_PaysForNothing(LedgerEntryType type) =>
        Assert.Equal([("RegularAssessment", 185m)], Unpaid(Line(LedgerEntryType.RegularAssessment, 185m, 0m, "2027-01-01"),
            Line(LedgerEntryType.Payment, 0m, 185m, "2027-01-05"), Line(type, 185m, 0m, "2027-01-09")));

    [Fact]
    public void ReturnedMoneyBeyondAllPayments_StaysOwed_SoTheTotalMatchesTheBalance() =>
        Assert.Equal([("RegularAssessment", 100m), ("Chargeback", 30m)], Unpaid(Line(LedgerEntryType.RegularAssessment, 100m, 0m, "2027-01-01"),
            Line(LedgerEntryType.Payment, 0m, 20m, "2027-01-05"), Line(LedgerEntryType.Chargeback, 50m, 0m, "2027-01-09")));
}
