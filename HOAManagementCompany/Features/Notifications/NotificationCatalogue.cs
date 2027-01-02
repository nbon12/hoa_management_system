using HOAManagementCompany.Features.Board.Architectural;
using HOAManagementCompany.Features.Board.Posts;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Payments.Alerts;

namespace HOAManagementCompany.Features.Notifications;

public enum NotificationAudience { Resident, Board, Manager, Company }

/// <summary>A kind of email that a person can turn off.</summary>
/// <param name="Kinds">The <c>OutboxMessage.Kind</c> values it covers.</param>
public sealed record NotificationType(
    string Id, NotificationAudience Audience, string Label, string Description, string[] Kinds, bool StartsOn = true);

/// <summary>Emails that nobody can turn off, and why.</summary>
/// <param name="Audience">Null when they are for everyone.</param>
public sealed record AlwaysOnEmails(NotificationAudience? Audience, string Label, string Reason, string[] Kinds);

// <!-- REPOWISE:START domain=notifications -->
// Every kind of email the app sends through the outbox (043 FR-001). The settings page shows what this list says, so a
// new email needs an entry here, and its sender needs NotificationPreferences if it can be turned off.
// <!-- REPOWISE:END -->
public static class NotificationCatalogue
{
    public const string Announcements = "announcements", Events = "events", RequestReceived = "request_received",
        PaymentFailed = "payment_failed", ReviewDueSoon = "review_due_soon", ReviewEnded = "review_ended",
        ViolationReplies = "violation_replies", CommunityAdded = "community_added";

    public static readonly IReadOnlyList<NotificationType> Types =
    [
        new(Announcements, NotificationAudience.Resident, "Announcements", "News from your community.", [PostMailKinds.Announcement]),
        new(Events, NotificationAudience.Resident, "Events", "A new event on the calendar.", [PostMailKinds.Event]),
        new(RequestReceived, NotificationAudience.Resident, "Architectural request received", "Confirms that we got your request.", [ArcEmailKinds.OwnerSubmitted]),
        // For a home and not a community, and stored on its owner record (FR-005).
        new(PaymentFailed, NotificationAudience.Resident, "Failed payments", "When auto-pay fails or the bank returns a payment.", ["email_alert", "sms_alert"], StartsOn: false),
        new(ReviewDueSoon, NotificationAudience.Board, "Decision due soon", "An architectural application is close to its due date and isn't decided.", [ArcEmailKinds.BoardReminder]),
        new(ReviewEnded, NotificationAudience.Board, "Application ran out of time", "Its review period ended without a decision.", [ArcEmailKinds.BoardLapsed]),
        new(ViolationReplies, NotificationAudience.Manager, "Replies about violations", "An owner answered, or says it is fixed.", ["violation_replied"]),
        new(CommunityAdded, NotificationAudience.Company, "Community added", "It waits for an administrator to mark it Active.", [CompanyEmailKinds.CommunityAdded]),
    ];

    public static readonly IReadOnlyList<AlwaysOnEmails> AlwaysOn =
    [
        new(NotificationAudience.Resident, "Receipts, and the amount before auto-pay takes it", "They are your record of the payment.",
            [AlertService.ReceiptEmailKind, "variable_notice_email", "variable_notice_sms"]),
        new(NotificationAudience.Resident, "Violations at your home", "They ask you to act.",
            ["violation_recorded", "violation_message", "violation_fixbychanged", "violation_closed", "violation_reopened"]),
        new(NotificationAudience.Resident, "Decisions on your architectural requests", "They are the board's official answer.",
            [ArcEmailKinds.OwnerApproved, ArcEmailKinds.OwnerRevisionsRequested, ArcEmailKinds.OwnerDenied]),
        new(NotificationAudience.Resident, "Changes to an event you're going to", "So that you know in time.",
            [PostMailKinds.EventChanged, PostMailKinds.EventRemoved]),
        new(NotificationAudience.Resident, "You leave a home, auto-pay ends, or your community leaves NekoHOA", "Your access or payments change.",
            [CompanyEmailKinds.ResidentRemoved, CompanyEmailKinds.AutopayEnded, CompanyEmailKinds.CommunityArchived]),
        new(NotificationAudience.Company, "Somebody was made an administrator in recovery mode", "Check that you expected it.",
            [CompanyEmailKinds.AdminRecovery]),
        new(null, "Sign-in, passwords and invitations", "They keep your account safe.", [OutboxDispatcher.AccountNotice]),
    ];

    public static NotificationType? Find(string id) => Types.FirstOrDefault(t => t.Id == id);

    public static bool IsAlwaysOn(string kind) => AlwaysOn.Any(a => a.Kinds.Contains(kind));
}
