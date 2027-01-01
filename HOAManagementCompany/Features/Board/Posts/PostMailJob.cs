using FastEndpoints;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Payments;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Features.Payments.Jobs;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Board.Posts;

/// <param name="Posts">Scheduled posts whose emails were queued by this run.</param>
public sealed record PostMailJobResult(int Posts, int Sent, int Remaining);

/// <summary>040 US3-AS3: queues the emails of scheduled posts whose time has come, then sends every post email still waiting.</summary>
public sealed class PostMailJob(ApplicationDbContext db, PostMail mail, OutboxDispatcher dispatcher, TimeProvider clock, ILogger<PostMailJob> logger)
{
    /// <summary>How long one run sends. The scheduler waits three minutes (scheduler.tf).</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromMinutes(2);

    public async Task<PostMailJobResult> RunAsync(CancellationToken ct)
    {
        var posts = await QueueDueAsync(db.Announcements, ct) + await QueueDueAsync(db.CalendarEvents, ct);
        await mail.ExpireAsync(clock.GetUtcNow(), ct);
        var sent = await dispatcher.DispatchPostsAsync(null, Budget, ct);
        return new PostMailJobResult(posts, sent, await dispatcher.CountPendingPostsAsync(ct));
    }

    private async Task<int> QueueDueAsync<T>(IQueryable<T> all, CancellationToken ct) where T : class, IPost
    {
        var now = clock.GetUtcNow();
        var due = await all.Where(p => p.EmailResidents && p.EmailedAt == null && p.RemovedAt == null && p.PublishedAt <= now)
            .OrderBy(p => p.PublishedAt).Select(p => new { p.Id, p.CommunityId }).ToListAsync(ct);
        var queued = 0;
        foreach (var post in due)
        {
            try
            {
                // Under the lock that edits and removals take, and read again there, so the last word wins.
                queued += await CommunityLocks.RunAsync(db, post.CommunityId, async () =>
                {
                    db.ChangeTracker.Clear();
                    if (await all.FirstOrDefaultAsync(p => p.Id == post.Id && p.RemovedAt == null && p.EmailedAt == null, ct) is not { } fresh) return 0;
                    await mail.QueueAsync(fresh, await CommunityTime.ForAsync(db, post.CommunityId, ct), now, ct);
                    await db.SaveChangesAsync(ct);
                    return fresh.EmailedAt is null ? 0 : 1;
                }, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The others still go out, and the next run tries this one again. What this one tracked must not be
                // saved by the sending below.
                db.ChangeTracker.Clear();
                logger.LogError(ex, "Queuing the emails of post {PostId} failed", post.Id);
            }
        }
        return queued;
    }
}

/// <summary>
/// POST /community/jobs/send-posts — called by Cloud Scheduler twice an hour (scheduler.tf). Authenticated by the
/// scheduler's secret, not by a person. Safe to repeat.
/// </summary>
public class PostMailJobEndpoint(PostMailJob job, IOptions<JobsOptions> options) : EndpointWithoutRequest<PostMailJobResult>
{
    public override void Configure()
    {
        Post("/community/jobs/send-posts");
        AllowAnonymous();
        // 019-C: a system path is never in the global limiter, so no stranger can stop it.
        Description(x => x.WithName("SendPosts").WithTags("Community posts").DisableRateLimiting());
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (!OperatorSecret.IsValid(HttpContext, options.Value.SchedulerSharedSecret))
        {
            await SendUnauthorizedAsync(ct);
            return;
        }
        var result = await job.RunAsync(ct);
        Logger.LogInformation("audit community.jobs.send-posts posts {Posts} sent {Sent} remaining {Remaining}", result.Posts, result.Sent, result.Remaining);
        await SendOkAsync(result, ct);
    }
}
