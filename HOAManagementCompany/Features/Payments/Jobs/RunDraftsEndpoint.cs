using System.Security.Cryptography;
using System.Text;
using FastEndpoints;
using HOAManagementCompany.Features.Payments;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Features.Payments.Models;
using HOAManagementCompany.Features.Payments.Recurring;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Payments.Jobs;

// <!-- REPOWISE:START domain=payments-jobs -->
// Scheduler-triggered recurring draft sweep endpoint: secret-authenticated, idempotent per period.
// <!-- REPOWISE:END -->

/// <summary>
/// POST /payments/jobs/run-drafts — Cloud Scheduler-triggered recurring auto-pay sweep (FR-010).
/// Charges every active mandate due today against its vaulted method off-session. Authenticated by
/// the shared <c>X-Scheduler-Secret</c> header (not a user session). Idempotent per recurring/period,
/// so a same-day re-run is safe.
/// </summary>
public class RunDraftsEndpoint(
    RecurringDraftService draftService, VariableNoticeService noticeService, OutboxDispatcher dispatcher, IOptions<JobsOptions> options)
    : EndpointWithoutRequest<RunDraftsResponse>
{
    public override void Configure()
    {
        Post("/payments/jobs/run-drafts");
        AllowAnonymous();
        // 019-C: a system path (shared-secret / signature-authenticated) — never in the global
        // default limiter, so no stranger filling the shared bucket can stop it.
        Description(x => x.WithName("RunRecurringDrafts").WithTags("Payments").DisableRateLimiting());
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var expected = options.Value.SchedulerSharedSecret;
        var provided = HttpContext.Request.Headers["X-Scheduler-Secret"].FirstOrDefault();
        if (string.IsNullOrEmpty(expected) || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected),
                Encoding.UTF8.GetBytes(provided ?? string.Empty)))
        {
            await SendUnauthorizedAsync(ct);
            return;
        }

        // Optional ?date=YYYY-MM-DD override for backfills/tests; defaults to today (UTC).
        var asOf = DateOnly.FromDateTime(DateTime.UtcNow);
        var dateParam = Query<string?>("date", isRequired: false);
        if (!string.IsNullOrWhiteSpace(dateParam) && DateOnly.TryParse(dateParam, out var parsed))
            asOf = parsed;

        // Advance notice for upcoming variable-amount drafts (FR-011c), then charge today's due drafts.
        var noticesSent = await noticeService.SendDueNoticesAsync(asOf, ct);
        var result = await draftService.RunDueDraftsAsync(asOf, ct);
        // Audit trail (FR-029): job run recorded with aggregate counts only — no per-owner PII.
        Logger.LogInformation(
            "audit payments.jobs.run-drafts asOf {AsOf} due {Due} charged {Charged} pending {Pending} failed {Failed} skipped {Skipped} errors {Errors} notices {Notices}",
            asOf, result.DueCount, result.Charged, result.Pending, result.Failed, result.Skipped, result.Errors, noticesSent);

        // Send the notices and failure alerts this sweep queued; reconcile is the backstop. The drafts
        // are already recorded, so a delivery problem must not fail the job.
        try
        {
            await dispatcher.DispatchPendingAsync(ct);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Outbox dispatch failed after run-drafts; reconcile will retry");
        }
        // A schedule that couldn't be attempted fails the run, so Cloud Scheduler retries it today: the
        // next daily run has a different draft day and would skip it until next month.
        await SendAsync(result with { NoticesSent = noticesSent },
            result.Errors > 0 ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status200OK, ct);
    }
}
