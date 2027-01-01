using System.Globalization;
using HOAManagementCompany.Domain.Entities;

namespace HOAManagementCompany.Features.Payments.Alerts;

/// <summary>
/// Renders masked, PII-free alert and receipt copy (FR-016, FR-018, FR-021, FR-022). Carries amounts,
/// dates, a friendly reason and a link into the portal — never a card/bank number, name, or address. The delivery target lives on the
/// outbox row, not in the body.
/// </summary>
public static class AlertContent
{
    public sealed record FailureCopy(string Sms, string EmailSubject, string EmailBody);

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    /// <summary>Copy for a failed or returned payment; <paramref name="autoPayUrl"/> opens the auto-pay page.</summary>
    public static FailureCopy PaymentFailed(PaymentTransaction txn, DateOnly paidOn, string reason, string autoPayUrl)
    {
        var amount = txn.Total.ToString("C", Us);
        var date = paidOn.ToString("MMM d, yyyy", Us);
        var kind = txn.IsRecurring ? "automatic payment" : "payment";

        var sms = $"NekoHOA: your {kind} of {amount} on {date} could not be completed ({reason}). "
                + $"Update your payment method at {autoPayUrl}. Reply STOP to opt out.";

        var subject = "NekoHOA: payment could not be completed";
        var body =
            $"Your {kind} of {amount} on {date} could not be completed.\n\n"
            + $"Reason: {reason}.\n\n"
            + $"Review and update your payment method: {autoPayUrl}\n\n"
            + "No action was taken against your account beyond this notice.";

        return new FailureCopy(sms, subject, body);
    }

    /// <summary>
    /// The emailed receipt (FR-007f): masked method, amount, fee, total, date and confirmation number.
    /// </summary>
    public static (string Subject, string Body) PaymentReceipt(
        Receipt receipt, DateOnly issuedOn, bool isRecurring, string statementUrl)
    {
        string Money(decimal amount) => amount.ToString("C", Us);
        return (
            $"NekoHOA: receipt for your {Money(receipt.Total)} payment",
            $"We received your {(isRecurring ? "automatic payment" : "payment")}. Thank you.\n\n"
            + $"Confirmation number: {receipt.ConfirmationNumber}\n"
            + $"Date: {issuedOn.ToString("MMMM d, yyyy", Us)}\n"
            + $"Payment method: {receipt.MaskedMethod}\n"
            + $"Amount: {Money(receipt.GrossAmount)}\n"
            + $"Processing fee: {Money(receipt.FeeAmount)}\n"
            + $"Total charged: {Money(receipt.Total)}\n\n"
            + $"View your statement: {statementUrl}\n");
    }

    /// <summary>
    /// NACHA variable-amount advance notice (FR-011c): tells the resident the exact amount and date
    /// of an upcoming open-balance auto-pay draft, far enough ahead to dispute or cancel. PII-free —
    /// amount and date only; the delivery target lives on the outbox row.
    /// </summary>
    public static FailureCopy VariableAmountNotice(decimal amount, DateOnly draftDate)
    {
        var money = amount.ToString("C", Us);
        var when = draftDate.ToString("MMMM d, yyyy", Us);

        var sms = $"NekoHOA: your auto-pay of {money} is scheduled for {when}. "
                + "Sign in to review or cancel before then.";

        var subject = "NekoHOA: upcoming automatic payment";
        var body =
            $"This is advance notice of an upcoming automatic payment.\n\n"
            + $"Amount: {money}\nScheduled draft date: {when}\n\n"
            + "Because your auto-pay is set to your current balance, the amount can change each cycle, "
            + "so we notify you ahead of every draft. We won't take more than the amount above: anything added later waits for the next draft. If you'd like to review or cancel this payment, "
            + "please sign in to your NekoHOA account before the draft date.";

        return new FailureCopy(sms, subject, body);
    }

    /// <summary>Maps a raw Stripe failure/return code to friendly, non-sensitive copy.</summary>
    public static string FriendlyReason(string? code) => code switch
    {
        null or "" => "the payment was declined",
        "insufficient_funds" or "R01" => "insufficient funds",
        "card_declined" or "generic_decline" => "the card was declined",
        "expired_card" => "the card has expired",
        "account_closed" or "R02" => "the bank account is closed",
        "no_account" or "R03" => "the bank account could not be found",
        "authorization_revoked" or "R07" => "authorization was revoked",
        "payment_stopped" or "R08" => "payment was stopped",
        _ => "the payment was declined",
    };
}
