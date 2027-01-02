using FastEndpoints;
using HOAManagementCompany.Features.Payments.Alerts;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Payments.Jobs;

/// <summary>
/// POST /payments/jobs/reconcile — Cloud Scheduler-triggered backstop (FR-033). Resolves stuck ACH
/// transactions against Stripe, retries undelivered webhook events, and flushes any pending outbox
/// alerts the prompt in-process dispatch missed (FR-034). Authenticated by a shared secret header
/// (<c>X-Scheduler-Secret</c>), not a user session. Returns counts for observability.
/// </summary>
public class ReconcileEndpoint(
    ReconciliationService reconciliation, OutboxDispatcher dispatcher, IOptions<JobsOptions> options)
    : EndpointWithoutRequest<ReconcileResponse>
{
    public override void Configure()
    {
        Post("/payments/jobs/reconcile");
        AllowAnonymous();
        // 019-C: a system path (shared-secret / signature-authenticated) — never in the global
        // default limiter, so no stranger filling the shared bucket can stop it.
        Description(x => x.WithName("ReconcilePayments").WithTags("Payments").DisableRateLimiting());
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (!OperatorSecret.IsValid(HttpContext, options.Value.SchedulerSharedSecret))
        {
            await SendUnauthorizedAsync(ct);
            return;
        }

        var resolvedAch = await reconciliation.ResolvePendingAchAsync(ct);
        var retriedWebhooks = await reconciliation.RetryPendingWebhooksAsync(ct);
        var dispatchedAlerts = await dispatcher.DispatchPendingAsync(ct) + await dispatcher.DispatchAccountNoticesAsync(ct);

        var capturedPayouts = await reconciliation.CapturePayoutsAsync(ct);   // Last: only bookkeeping.

        await reconciliation.ScrubRecentPayloadsAsync(ct);

        await SendOkAsync(new ReconcileResponse(resolvedAch, retriedWebhooks, dispatchedAlerts, capturedPayouts), ct);
    }
}

public record ReconcileResponse(int ResolvedAchTransactions, int RetriedWebhooks, int DispatchedAlerts, int CapturedPayouts);
