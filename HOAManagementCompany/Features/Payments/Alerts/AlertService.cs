using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Board.Architectural;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Payments.Alerts;

/// <summary>
/// Issues receipts, and enqueues failure alerts according to the owner's opt-in matrix (FR-013,
/// FR-015). Rows are added
/// to the change tracker but NOT saved — the caller's <c>SaveChangesAsync</c> commits them in the
/// same transaction as the status change that triggered them (transactional outbox, FR-034).
/// Alerts default OFF; an owner with no opt-in (or an opted-in SMS owner with no phone) gets none.
/// </summary>
public sealed class AlertService(ApplicationDbContext db, AppLinks links)
{
    /// <summary>
    /// Builds masked alert rows for a failed/returned transaction. Returns the number enqueued
    /// (0 when the owner is unknown or has opted out of every channel).
    /// </summary>
    public async Task<int> EnqueueFailureAlertAsync(PaymentTransaction txn, string? code, CancellationToken ct = default)
    {
        var owner = await db.Owners.FirstOrDefaultAsync(o => o.Id == txn.OwnerId, ct);
        if (owner is null) return 0;

        var reason = AlertContent.FriendlyReason(code);
        var copy = AlertContent.PaymentFailed(
            txn, await LocalDateAsync(txn.PropertyId, txn.CreatedAt, ct), reason, links.Link("/app/payments/recurring"));
        var enqueued = 0;

        if (owner.AlertSmsOptIn && !string.IsNullOrWhiteSpace(owner.AlertPhone))
        {
            db.OutboxMessages.Add(Build(owner, txn, "sms_alert",
                new AlertMessage(owner.AlertPhone!, null, copy.Sms)));
            enqueued++;
        }

        if (owner.AlertEmailOptIn && !string.IsNullOrWhiteSpace(owner.Email))
        {
            db.OutboxMessages.Add(Build(owner, txn, "email_alert",
                new AlertMessage(owner.Email, copy.EmailSubject, copy.EmailBody)));
            enqueued++;
        }

        return enqueued;
    }

    /// <summary>
    /// Issues the one receipt for a settled payment and queues its email (FR-007f) to the resident who
    /// paid, or to the owner on file when that isn't known. A receipt is
    /// transactional mail, so it ignores the alert opt-in. A payment that already has a receipt gets
    /// neither again, and the unique receipt index and dedup key hold that under concurrency.
    /// </summary>
    public async Task<Receipt> IssueReceiptAsync(
        PaymentTransaction txn, string? cardBrand = null, string? last4 = null, CancellationToken ct = default)
    {
        var existing = await db.Receipts.FirstOrDefaultAsync(r => r.TransactionId == txn.Id, ct);
        if (existing is not null) return existing;

        var receipt = ReceiptFactory.Create(txn, cardBrand, last4);
        db.Receipts.Add(receipt);

        var payerEmail = txn.PaidByUserId is null ? null
            : await db.Users.Where(u => u.Id == txn.PaidByUserId).Select(u => u.Email).FirstOrDefaultAsync(ct);
        var byUser = !string.IsNullOrWhiteSpace(payerEmail);
        var email = byUser ? payerEmail
            : await db.Owners.Where(o => o.Id == txn.OwnerId).Select(o => o.Email).FirstOrDefaultAsync(ct);
        if (!string.IsNullOrWhiteSpace(email))
        {
            var (subject, body) = AlertContent.PaymentReceipt(receipt,
                await LocalDateAsync(txn.PropertyId, receipt.IssuedAt, ct), txn.IsRecurring, links.Link("/app/payments/statement"));
            db.OutboxMessages.Add(new OutboxMessage
            {
                Kind = ReceiptEmailKind,
                OwnerId = byUser ? null : txn.OwnerId,
                RecipientUserId = byUser ? txn.PaidByUserId : null,
                TransactionId = txn.Id,
                DedupKey = $"receipt:{txn.Id:N}",
                PayloadJson = JsonSerializer.Serialize(new AlertMessage(email, subject, body)),
            });
        }
        return receipt;
    }

    /// <summary>The date at the home's community, which is the date the resident expects to read.</summary>
    private async Task<DateOnly> LocalDateAsync(Guid propertyId, DateTimeOffset when, CancellationToken ct)
    {
        var zone = await db.Properties.Where(p => p.Id == propertyId)
            .SelectMany(p => db.CommunityArcSettings.Where(s => s.CommunityId == p.CommunityId))
            .Select(s => s.TimeZoneId).FirstOrDefaultAsync(ct);
        var local = TimeZoneInfo.ConvertTime(when, ArcQueries.ResolveTimeZone(zone ?? CommunityArcSettings.DefaultTimeZoneId));
        return DateOnly.FromDateTime(local.DateTime);
    }

    public const string ReceiptEmailKind = "receipt_email";

    private static OutboxMessage Build(Owner owner, PaymentTransaction txn, string kind, AlertMessage payload) =>
        new()
        {
            Kind = kind,
            OwnerId = owner.Id,
            TransactionId = txn.Id,
            PayloadJson = JsonSerializer.Serialize(payload),
            Status = OutboxStatus.Pending,
        };
}
