using FastEndpoints;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Payments.Jobs;
using HOAManagementCompany.Features.Payments.Webhooks;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Payments.Settlement;

// <!-- REPOWISE:START domain=settlement-review -->
// Settlement review queue (018 FR-B5, contracts/settlement-review.md): operator-only endpoints to
// list settlements blocked by the amount cross-check and to resolve or dismiss them. Gated by the
// X-Scheduler-Secret operator secret (research D-B6); responses are no-store. Dismiss settles the
// held payment normally (benign mismatch); resolve closes it as Failed with no credit.
// <!-- REPOWISE:END -->

public sealed record SettlementReviewItemResponse(
    Guid Id,
    Guid PropertyId,
    Guid TransactionId,
    decimal ExpectedAmount,
    decimal ProviderAmount,
    string Currency,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ResolvedAt,
    Guid? ResolvedByUserId,
    string? ResolutionNote)
{
    public static SettlementReviewItemResponse From(SettlementReviewItem i) => new(
        i.Id, i.PropertyId, i.TransactionId, i.ExpectedAmount, i.ProviderAmount, i.Currency,
        i.Status.ToString().ToLowerInvariant(), i.CreatedAt, i.ResolvedAt, i.ResolvedByUserId, i.ResolutionNote);
}

public sealed record SettlementReviewPage(
    IReadOnlyList<SettlementReviewItemResponse> Items, int Total, int Limit, int Offset);

public sealed class ListSettlementReviewRequest
{
    [QueryParam] public int? Limit { get; set; }
    [QueryParam] public int? Offset { get; set; }
    [QueryParam] public string? Status { get; set; }
}

public sealed class ResolveSettlementReviewRequest
{
    public Guid Id { get; set; }
    public string ResolutionNote { get; set; } = string.Empty;
}


internal static class SettlementReviewGate
{
    public static void Require(HttpContext ctx, IOptions<JobsOptions> options)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (!OperatorSecret.IsValid(ctx, options.Value.SchedulerSharedSecret))
            throw new DomainException("UNAUTHORIZED", "A valid operator secret is required.", StatusCodes.Status401Unauthorized);
    }
}

/// <summary>GET /payments/settlement-review — paginated review queue, open items by default.</summary>
public sealed class ListSettlementReviewEndpoint(ApplicationDbContext db, IOptions<JobsOptions> options)
    : Endpoint<ListSettlementReviewRequest, SettlementReviewPage>
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    public override void Configure()
    {
        Get("/payments/settlement-review");
        AllowAnonymous();   // Operator secret, not a user session (checked in the handler).
        Description(x => x.WithName("ListSettlementReview").WithTags("Payments"));
    }

    public override async Task HandleAsync(ListSettlementReviewRequest req, CancellationToken ct)
    {
        SettlementReviewGate.Require(HttpContext, options);

        var status = SettlementReviewStatus.Open;
        if (!string.IsNullOrWhiteSpace(req.Status)
            && !Enum.TryParse(req.Status, ignoreCase: true, out status))
            throw new DomainException("INVALID_STATUS", "status must be open, resolved or dismissed.", StatusCodes.Status400BadRequest);

        var limit = Math.Clamp(req.Limit ?? DefaultLimit, 1, MaxLimit);
        var offset = Math.Max(req.Offset ?? 0, 0);

        var query = db.SettlementReviewQueue.AsNoTracking().Where(i => i.Status == status);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .Skip(offset).Take(limit)
            .ToListAsync(ct);

        await SendOkAsync(new SettlementReviewPage(
            items.Select(SettlementReviewItemResponse.From).ToList(), total, limit, offset), ct);
    }
}

/// <summary>Shared close logic for resolve and dismiss: open → terminal, once.</summary>
public abstract class CloseSettlementReviewEndpoint(
    IOptions<JobsOptions> options, WebhookProcessor processor)
    : Endpoint<ResolveSettlementReviewRequest, SettlementReviewItemResponse>
{
    protected abstract SettlementReviewStatus TargetStatus { get; }

    public override async Task HandleAsync(ResolveSettlementReviewRequest req, CancellationToken ct)
    {
        // The secret is checked before the body is validated, so an unauthenticated caller only
        // ever sees 401 (no validation detail).
        SettlementReviewGate.Require(HttpContext, options);
        if (string.IsNullOrWhiteSpace(req.ResolutionNote) || req.ResolutionNote.Length > 2000)
            throw new DomainException("VALIDATION_FAILED",
                "resolutionNote is required (at most 2000 characters).", StatusCodes.Status422UnprocessableEntity);

        // The close and the decision commit together under a row lock (see CloseReviewAsync).
        // ResolvedByUserId stays null: the shared operator secret identifies no person, so a
        // client-supplied id would be an unverified claim. The note carries who acted.
        var item = await processor.CloseReviewAsync(req.Id, TargetStatus, resolvedByUserId: null, req.ResolutionNote.Trim(), ct);

        Logger.LogInformation(
            "audit payments.settlement-review {Status} item {ItemId} transaction {TransactionId} property {PropertyId}",
            item.Status, item.Id, item.TransactionId, item.PropertyId);
        await SendOkAsync(SettlementReviewItemResponse.From(item), ct);
    }
}

/// <summary>POST /payments/settlement-review/{id}/resolve — the discrepancy was handled.</summary>
public sealed class ResolveSettlementReviewEndpoint(
    IOptions<JobsOptions> options, WebhookProcessor processor)
    : CloseSettlementReviewEndpoint(options, processor)
{
    protected override SettlementReviewStatus TargetStatus => SettlementReviewStatus.Resolved;

    public override void Configure()
    {
        Post("/payments/settlement-review/{id}/resolve");
        AllowAnonymous();
        Description(x => x.WithName("ResolveSettlementReview").WithTags("Payments"));
    }
}

/// <summary>POST /payments/settlement-review/{id}/dismiss — the mismatch was judged benign.</summary>
public sealed class DismissSettlementReviewEndpoint(
    IOptions<JobsOptions> options, WebhookProcessor processor)
    : CloseSettlementReviewEndpoint(options, processor)
{
    protected override SettlementReviewStatus TargetStatus => SettlementReviewStatus.Dismissed;

    public override void Configure()
    {
        Post("/payments/settlement-review/{id}/dismiss");
        AllowAnonymous();
        Description(x => x.WithName("DismissSettlementReview").WithTags("Payments"));
    }
}
