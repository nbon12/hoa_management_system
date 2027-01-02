using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Notifications;
using HOAManagementCompany.Infrastructure.Observability;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Payments.Alerts;

/// <summary>
/// Drains the transactional outbox (FR-034): promptly after a webhook ack (in-process, SC-006 ≤5 min)
/// and again from the reconcile sweep as a backstop. Each row is attempted once — a provider
/// rejection is terminal (<see cref="OutboxStatus.Failed"/>, no retry, FR-019) so a hard-bouncing
/// target can never wedge the queue. The row is locked while it is sent, so two dispatches at once
/// (a payment confirmation and its webhook) never deliver it twice. Every attempt records the <c>alert.sent</c> metric.
/// </summary>
public sealed class OutboxDispatcher(
    ApplicationDbContext db,
    IEnumerable<IAlertProvider> providers,
    PaymentMetrics metrics,
    SmsOptOutService optOuts,
    NotificationPreferences preferences,
    NotificationLinks links,
    ILogger<OutboxDispatcher> logger)
{
    private const int BatchSize = 100;

    /// <summary>How often mail about a post is tried while the provider doesn't take it. It goes to hundreds, so an outage must not lose it.</summary>
    private const int PostAttempts = 5;

    /// <summary>042: the notice that an account's password or sign-in address was changed, which tells an owner of a break-in.</summary>
    public const string AccountNotice = "account_notice";

    /// <summary>Once when it happens, and then once an hour. See <see cref="DispatchAccountNoticesAsync"/>.</summary>
    private const int NoticeAttempts = 24;

    /// <summary>
    /// Dispatches up to <see cref="BatchSize"/> pending rows. Returns the count delivered. Leaves out mail about
    /// announcements and events (040 FR-011): hundreds of them would hold up a receipt, and the request that waits for this.
    /// </summary>
    public async Task<int> DispatchPendingAsync(CancellationToken ct = default)
    {
        var pending = await db.OutboxMessages
            .Where(m => m.Status == OutboxStatus.Pending && m.PostId == null && m.Kind != AccountNotice)
            .OrderBy(m => m.CreatedAt)
            .Take(BatchSize)
            .Select(m => m.Id)
            .ToListAsync(ct);

        var delivered = 0;
        foreach (var id in pending)
        {
            // Stop between messages only: once a provider has accepted one, recording that must finish.
            ct.ThrowIfCancellationRequested();
            if (await DispatchOneAsync(id) is { Success: true })
                delivered++;
        }

        return delivered;
    }

    /// <summary>
    /// 042 FR-011: tries the account notices that haven't gone out. Only the hourly sweep calls this, so that an
    /// outage is waited out for a day, and not for as long as it takes a few webhooks to use up the tries.
    /// </summary>
    public async Task<int> DispatchAccountNoticesAsync(CancellationToken ct = default)
    {
        var waiting = await db.OutboxMessages.Where(m => m.Status == OutboxStatus.Pending && m.Kind == AccountNotice)
            .OrderBy(m => m.CreatedAt).Take(BatchSize).Select(m => m.Id).ToListAsync(ct);
        var delivered = 0;
        foreach (var id in waiting)
        {
            ct.ThrowIfCancellationRequested();
            if (await DispatchOneAsync(id) is { Success: true }) delivered++;
        }
        return delivered;
    }

    /// <summary>Sends one row, unless it was sent or is being sent.</summary>
    public Task DispatchAsync(Guid id) => DispatchOneAsync(id);

    /// <summary>
    /// Sends the pending rows of one payment and nobody else's, for a caller the resident is waiting on.
    /// Takes no cancellation token: a closed tab must not roll back the record of a mail already sent.
    /// </summary>
    public async Task DispatchForTransactionAsync(Guid transactionId)
    {
        var pending = await db.OutboxMessages
            .Where(m => m.TransactionId == transactionId && m.Status == OutboxStatus.Pending)
            .Select(m => m.Id)
            .ToListAsync(CancellationToken.None);
        foreach (var id in pending) await DispatchOneAsync(id);
    }

    /// <summary>
    /// Sends waiting mail about one announcement or event, or about all of them, until the time is up. Each row
    /// is tried once per call. Returns the count delivered.
    /// </summary>
    public async Task<int> DispatchPostsAsync(Guid? postId, TimeSpan budget, CancellationToken ct = default)
    {
        var started = TimeProvider.System.GetTimestamp();
        var pending = await db.OutboxMessages
            .Where(m => m.Status == OutboxStatus.Pending && m.PostId != null && (postId == null || m.PostId == postId))
            .OrderBy(m => m.CreatedAt)
            .Select(m => m.Id)
            .ToListAsync(ct);

        var delivered = 0;
        foreach (var id in pending)
        {
            if (TimeProvider.System.GetElapsedTime(started) >= budget || ct.IsCancellationRequested) break;
            var result = await DispatchOneAsync(id);
            db.ChangeTracker.Clear();   // Hundreds of sent rows would otherwise be looked through at every save.
            if (result is { NotAccepted: true }) break;   // The rest would fare the same. A later turn or run goes on.
            if (result is { Success: true }) delivered++;
        }
        return delivered;
    }

    public Task<int> CountPendingPostsAsync(CancellationToken ct = default) =>
        db.OutboxMessages.CountAsync(m => m.Status == OutboxStatus.Pending && m.PostId != null, ct);

    /// <summary>
    /// Sends one row under its row lock. A row another dispatcher holds, or has already finished, is
    /// skipped. Not cancellable, so a caller that gives up can't undo the record of a sent
    /// message. If this process dies mid-send the lock goes with it, and the row is sent next time.
    /// </summary>
    /// <returns>Null when the row was skipped, or dropped because its recipient turned it off.</returns>
    private async Task<AlertSendResult?> DispatchOneAsync(Guid id)
    {
        var ct = CancellationToken.None;
        AlertSendResult? result = null;   // Kept across a database retry, so the retry never resends.
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var msg = await db.OutboxMessages
                .FromSqlInterpolated($"SELECT * FROM \"OutboxMessages\" WHERE \"Id\" = {id} AND \"Status\" = {nameof(OutboxStatus.Pending)} FOR UPDATE SKIP LOCKED")
                .FirstOrDefaultAsync(ct);
            if (msg is null) return;
            await db.Entry(msg).ReloadAsync(ct);   // A copy this context already tracked can be stale.
            // 043 FR-007: turned off since it was queued. Deleted, because nothing failed.
            if (result is null && OptionalOf(msg) is { } optional && !await preferences.StillWantedAsync(msg, optional, ct))
            {
                db.OutboxMessages.Remove(msg);
                await db.SaveChangesAsync(ct);
            }
            else result = await SendAsync(msg, result, ct);
            await tx.CommitAsync(ct);
        });
        return result;
    }

    private static OptionalEmail? OptionalOf(OutboxMessage msg)
    {
        try { return JsonSerializer.Deserialize<AlertMessage>(msg.PayloadJson)?.Optional; }
        catch (JsonException) { return null; }   // AttemptAsync reports it.
    }

    private async Task<AlertSendResult> SendAsync(OutboxMessage msg, AlertSendResult? earlier, CancellationToken ct)
    {
        msg.Attempts++;
        var channel = ChannelForKind(msg.Kind);

        var result = earlier ?? await AttemptAsync(msg, channel, ct);

        if (result.Success)
        {
            msg.Status = OutboxStatus.Sent;
            msg.SentAt = DateTimeOffset.UtcNow;
            msg.LastError = null;
        }
        else if (result.NotAccepted && msg.PostId is not null && msg.Attempts < PostAttempts
                 // Also when it may have arrived after all: a second copy does no harm, and none might.
                 || msg.Kind == AccountNotice && msg.Attempts < NoticeAttempts)
        {
            msg.LastError = Truncate(result.Error ?? "not accepted");   // Stays Pending.
        }
        else
        {
            // Terminal — never retried (FR-019), so a hard-bouncing target can't wedge the queue.
            msg.Status = OutboxStatus.Failed;
            msg.LastError = Truncate(result.Error ?? "send rejected");
            logger.LogWarning("Outbox message {Id} ({Kind}) failed: {Error}", msg.Id, msg.Kind, msg.LastError);
            // The reply itself may never reach us, so a refused send also turns the channel off (FR-031).
            if (result.RecipientOptedOut && channel == "sms")
                await optOuts.OptOutAsync(JsonSerializer.Deserialize<AlertMessage>(msg.PayloadJson)!.Target, result.Error!, ct);
        }

        metrics.RecordAlertSent(channel, result.Success);
        if (!result.Success) FailureSpans.AlertFailed(channel);
        await db.SaveChangesAsync(ct);
        return result;
    }

    private async Task<AlertSendResult> AttemptAsync(OutboxMessage msg, string channel, CancellationToken ct)
    {
        // A text queued before a STOP must not go out after it (FR-031: the opt-out is immediate).
        if (channel == "sms" && msg.OwnerId is not null
            && !await db.Owners.AnyAsync(o => o.Id == msg.OwnerId && o.AlertSmsOptIn, ct))
            return AlertSendResult.Fail("The recipient has turned SMS alerts off.");

        var provider = providers.FirstOrDefault(p => p.Channel == channel);
        if (provider is null || !provider.IsConfigured)
            return AlertSendResult.Fail($"No configured provider for channel '{channel}'.");

        AlertMessage payload;
        try
        {
            payload = JsonSerializer.Deserialize<AlertMessage>(msg.PayloadJson)
                      ?? throw new JsonException("empty payload");
        }
        catch (Exception ex)
        {
            return AlertSendResult.Fail($"Malformed payload: {ex.Message}");
        }

        try
        {
            // 043 FR-010: not in a notice of a break-in, which has one thing to say.
            if (channel == "email" && msg.Kind != AccountNotice) payload = links.Decorate(msg, payload);
            return await provider.SendAsync(payload with { SingleAttempt = msg.PostId is not null || msg.Kind == AccountNotice }, ct);
        }
        catch (Exception ex)
        {
            return AlertSendResult.Fail(ex.Message);
        }
    }

    private static string Truncate(string s) => s.Length > 500 ? s[..500] : s;

    // OutboxMessage.Kind names the channel; the sms_* kinds route to SMS, everything else to email.
    private static string ChannelForKind(string kind) => kind switch
    {
        "sms_alert" or "variable_notice_sms" => "sms",
        "email_alert" or "receipt_email" or "variable_notice_email" => "email",
        _ => "email",
    };
}
