using FastEndpoints;
using HOAManagementCompany.Features.Payments.Dues;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Payments.Jobs;

/// <summary>
/// POST /payments/jobs/post-dues — charges every home whose dues are due (039 US1). Called by Cloud Scheduler
/// three times a day (scheduler.tf), and authenticated by its secret, not by a person. Safe to repeat.
/// </summary>
public class PostDuesEndpoint(DuesService dues, IOptions<JobsOptions> options) : EndpointWithoutRequest<DuesRunResult>
{
    public override void Configure()
    {
        Post("/payments/jobs/post-dues");
        AllowAnonymous();
        // 019-C: a system path is never in the global limiter, so no stranger can stop it.
        Description(x => x.WithName("PostDues").WithTags("Payments").DisableRateLimiting());
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (!OperatorSecret.IsValid(HttpContext, options.Value.SchedulerSharedSecret))
        {
            await SendUnauthorizedAsync(ct);
            return;
        }
        var result = await dues.RunAsync(ct);
        Logger.LogInformation("audit payments.jobs.post-dues charged {Charged} late fees {LateFees} errors {Errors}", result.Charged, result.LateFees, result.Errors);
        // A failure makes Cloud Scheduler try again today; homes already charged are left alone.
        await SendAsync(result, result.Errors > 0 ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status200OK, ct);
    }
}
