namespace HOAManagementCompany.Features.Payments.Dues;

/// <summary>
/// Which months of dues a home is charged for, and when (039 FR-001 to FR-003). A month is named by its first
/// day. Pure: dates are the community's, and the caller says which months are already charged.
/// </summary>
public static class DuesSchedule
{
    public static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);

    /// <summary>The due day in that month, or its last day when the month is shorter.</summary>
    public static DateOnly DueDate(DateOnly month, int dueDay) =>
        new(month.Year, month.Month, Math.Clamp(dueDay, 1, DateTime.DaysInMonth(month.Year, month.Month)));

    /// <summary>The first day dues can be due: the latest of the days that matter (FR-002).</summary>
    public static DateOnly Start(DateOnly duesFrom, DateOnly? activated, DateOnly? restored) =>
        new[] { duesFrom, activated ?? DateOnly.MinValue, restored ?? DateOnly.MinValue }.Max();

    /// <summary>
    /// The start to keep when the due day changes. A home that started after its due day wasn't charged for that
    /// month, and the new due day must not bring the month back, so it starts with the next one.
    /// </summary>
    public static DateOnly StartAfterNewDueDay(int oldDueDay, DateOnly start) =>
        DueDate(MonthOf(start), oldDueDay) < start ? MonthOf(start).AddMonths(1) : start;

    /// <summary>
    /// The months due from <paramref name="start"/> through <paramref name="through"/> that aren't charged yet,
    /// looking back to the month before <paramref name="today"/>, which is how long a missed month is caught up.
    /// </summary>
    public static IEnumerable<DateOnly> MonthsDue(int dueDay, DateOnly start, DateOnly today, DateOnly through, IReadOnlySet<DateOnly> charged)
    {
        for (var month = MonthOf(today).AddMonths(-1); DueDate(month, dueDay) <= through; month = month.AddMonths(1))
            if (DueDate(month, dueDay) >= start && !charged.Contains(month))
                yield return month;
    }

    /// <summary>The next due date, today's included until it is charged.</summary>
    public static DateOnly NextDueDate(int dueDay, DateOnly start, DateOnly today, IReadOnlySet<DateOnly> charged)
    {
        var month = MonthOf(today);
        while (DueDate(month, dueDay) < start || charged.Contains(month))
            month = month.AddMonths(1);
        return DueDate(month, dueDay);
    }
}
