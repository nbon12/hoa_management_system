using FastEndpoints;
using FluentValidation;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Payments.Jobs;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Payments.Settlement;

// <!-- REPOWISE:START domain=settlement-review -->
// Settlement review queue (018 FR-B5, contracts/settlement-review.md): operator-only endpoints to
// list settlements blocked by the amount cross-check and to resolve or dismiss them. Gated by the
// X-Scheduler-Secret operator secret (research D-B6); responses are no-store. Resolution is a
// records action — it never writes to the ledger.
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
    public Guid? ResolvedByUserId { get; set; }
    public string ResolutionNote { get; set; } = string.Empty;
}

public sealed class ResolveSettlementReviewValidator : Validator<ResolveSettlementReviewRequest>
{
    public ResolveSettlementReviewValidator()
    {
        RuleFor(x => x.ResolutionNote).NotEmpty().MaximumLength(2000);
    }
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
public abstract class CloseSettlementReviewEndpoint(ApplicationDbContext db, IOptions<JobsOptions> options)
    : Endpoint<ResolveSettlementReviewRequest, SettlementReviewItemResponse>
{
    protected abstract SettlementReviewStatus TargetStatus { get; }

    public override async Task HandleAsync(ResolveSettlementReviewRequest req, CancellationToken ct)
    {
        SettlementReviewGate.Require(HttpContext, options);

        // One conditional UPDATE, so two concurrent closes can't both win: only the request that
        // finds the item still Open changes it; the other gets 409.
        var now = DateTimeOffset.UtcNow;
        var note = req.ResolutionNote.Trim();
        var closed = await db.SettlementReviewQueue
            .Where(i => i.Id == req.Id && i.Status == SettlementReviewStatus.Open)
            .ExecuteUpdateAsync(u => u
                .SetProperty(i => i.Status, TargetStatus)
                .SetProperty(i => i.ResolvedAt, now)
                .SetProperty(i => i.ResolvedByUserId, req.ResolvedByUserId)
                .SetProperty(i => i.ResolutionNote, note), ct);

        var item = await db.SettlementReviewQueue.AsNoTracking().FirstOrDefaultAsync(i => i.Id == req.Id, ct)
            ?? throw new DomainException("NOT_FOUND", "Settlement review item not found.", StatusCodes.Status404NotFound);
        if (closed == 0)
            throw new DomainException("ALREADY_CLOSED", "Settlement review item is already closed.", StatusCodes.Status409Conflict);

        Logger.LogInformation(
            "audit payments.settlement-review {Status} item {ItemId} transaction {TransactionId} property {PropertyId}",
            item.Status, item.Id, item.TransactionId, item.PropertyId);
        await SendOkAsync(SettlementReviewItemResponse.From(item), ct);
    }
}

/// <summary>POST /payments/settlement-review/{id}/resolve — the discrepancy was handled.</summary>
public sealed class ResolveSettlementReviewEndpoint(ApplicationDbContext db, IOptions<JobsOptions> options)
    : CloseSettlementReviewEndpoint(db, options)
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
public sealed class DismissSettlementReviewEndpoint(ApplicationDbContext db, IOptions<JobsOptions> options)
    : CloseSettlementReviewEndpoint(db, options)
{
    protected override SettlementReviewStatus TargetStatus => SettlementReviewStatus.Dismissed;

    public override void Configure()
    {
        Post("/payments/settlement-review/{id}/dismiss");
        AllowAnonymous();
        Description(x => x.WithName("DismissSettlementReview").WithTags("Payments"));
    }
}
