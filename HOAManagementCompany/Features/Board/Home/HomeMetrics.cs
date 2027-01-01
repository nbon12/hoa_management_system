namespace HOAManagementCompany.Features.Board.Home;

// <!-- REPOWISE:START domain=board -->
// Every number on Community Home, in the order it is shown (044 FR-003, contracts/board-home.md): what it is
// called, what it counts, who may see it and where it leads. CommunityFigures works them out.
// <!-- REPOWISE:END -->
public static class HomeMetrics
{
    private const CommunityCapability Violations = CommunityCapability.ViewViolations;
    private const CommunityCapability Applications = CommunityCapability.ViewArchitecturalApplications;
    private static readonly MetricLink SeeViolations = new("See violations", "/app/board/violations");
    private static readonly MetricLink SeeApplications = new("See applications", "/app/board/architectural");
    private static readonly MetricLink SeeBalances = new("See balances", "/app/board/balances");

    public static readonly IReadOnlyList<MetricDescriptor> All =
    [
        // ── Needs attention ──────────────────────────────────────────────────
        new("violations-overdue", MetricSurface.CommunityHomeHero, "Overdue violations",
            "Open violations whose fix-by date has passed.",
            c => c.Figures.OverdueViolationsAsync(c.CommunityId, c.Ct), RequiredCapability: Violations, Link: SeeViolations),
        new("violations-says-fixed", MetricSurface.CommunityHomeHero, "Reported fixed by the owner",
            "Open violations whose owner last answered that it is fixed. A Community Manager checks and closes them.",
            c => c.Figures.ReportedFixedAsync(c.CommunityId, c.Ct), RequiredCapability: Violations, Link: SeeViolations),
        new("applications-open", MetricSurface.CommunityHomeHero, "Open applications",
            "Architectural applications that aren't closed yet: waiting for votes, or decided and waiting for a Community Manager to record the outcome.",
            c => c.Figures.OpenApplicationsAsync(c.CommunityId, c.Ct), RequiredCapability: Applications, Link: SeeApplications),
        new("homes-owing", MetricSurface.CommunityHomeHero, "Homes that owe money",
            "Homes with a balance above zero today, and what they owe together. Retired homes count while they still owe something.",
            c => c.Figures.HomesOwingAsync(c.CommunityId, c.Ct), Link: SeeBalances),

        // ── Community numbers ────────────────────────────────────────────────
        new("dues-this-month", MetricSurface.CommunityMetrics, "Dues collected this month",
            "How much of the dues charged for this month is paid. Payments count toward charges the way statements show them. Payments that are still clearing don't count yet.",
            c => c.Figures.DuesCollectedAsync(c.CommunityId, monthsAgo: 0, c.Ct)),
        new("dues-last-month", MetricSurface.CommunityMetrics, "Dues collected last month",
            "How much of the dues charged for last month is paid by now. Payments count toward charges the way statements show them. Payments that are still clearing don't count yet.",
            c => c.Figures.DuesCollectedAsync(c.CommunityId, monthsAgo: 1, c.Ct)),
        new("late-30", MetricSurface.CommunityMetrics, "Homes more than 30 days late",
            "Homes with a charge that is more than 30 days old and isn't paid in full. The dollar amount is what they still owe on those charges. Retired homes aren't counted.",
            c => c.Figures.LateAsync(c.CommunityId, days: 30, c.Ct), Link: SeeBalances),
        new("late-60", MetricSurface.CommunityMetrics, "Homes more than 60 days late",
            "Homes with a charge that is more than 60 days old and isn't paid in full. The dollar amount is what they still owe on those charges. Retired homes aren't counted.",
            c => c.Figures.LateAsync(c.CommunityId, days: 60, c.Ct), Link: SeeBalances),
        new("autopay", MetricSurface.CommunityMetrics, "Homes on autopay",
            "Homes with automatic payments turned on. Retired homes aren't counted.",
            c => c.Figures.AutopayAsync(c.CommunityId, c.Ct)),
        new("resident-accounts", MetricSurface.CommunityMetrics, "Homes with a resident account",
            "Homes that at least one person can see after signing in. Retired homes aren't counted.",
            c => c.Figures.ResidentAccountsAsync(c.CommunityId, c.Ct)),
        new("violations-open", MetricSurface.CommunityMetrics, "Open violations",
            "Violations that aren't closed, overdue or not.",
            c => c.Figures.OpenViolationsAsync(c.CommunityId, c.Ct), RequiredCapability: Violations, Link: SeeViolations),

        // ── Done in the last 30 days ─────────────────────────────────────────
        new("payments-received", MetricSurface.WorkProcessed, "Payments received",
            "Online payments that cleared and checks that were entered, dated in the last 30 days. Payments that were returned, disputed, refunded in full or undone don't count.",
            c => c.Figures.PaymentsReceivedAsync(c.CommunityId, c.Ct)),
        new("late-fees-charged", MetricSurface.WorkProcessed, "Late fees charged",
            "Late fees added to homes' balances in the last 30 days. Ones that were undone don't count.",
            c => c.Figures.LateFeesChargedAsync(c.CommunityId, c.Ct)),
        new("violations-recorded", MetricSurface.WorkProcessed, "Violations recorded",
            "Violations recorded in the last 30 days, open or closed.",
            c => c.Figures.ViolationsRecordedAsync(c.CommunityId, c.Ct), RequiredCapability: Violations),
        new("violations-closed", MetricSurface.WorkProcessed, "Violations closed",
            "Violations closed in the last 30 days that are still closed.",
            c => c.Figures.ViolationsClosedAsync(c.CommunityId, c.Ct), RequiredCapability: Violations),
        new("applications-decided", MetricSurface.WorkProcessed, "Applications decided",
            "Architectural applications approved or denied in the last 30 days, by vote or by the community's rule for reviews that run out of time.",
            c => c.Figures.ApplicationsDecidedAsync(c.CommunityId, c.Ct), RequiredCapability: Applications),
        new("announcements-published", MetricSurface.WorkProcessed, "Announcements published",
            "Announcements residents could start to read in the last 30 days. Removed ones don't count.",
            c => c.Figures.AnnouncementsPublishedAsync(c.CommunityId, c.Ct)),
    ];
}
