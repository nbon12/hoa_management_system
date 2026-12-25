using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Domain.Entities;

/// <summary>
/// A deferred settlement whose provider-reported amount did not equal the server-computed total
/// (018 FR-B5). No ledger credit is written for it; an operator resolves or dismisses it.
/// Table <c>SettlementReviewQueue</c>. <see cref="PropertyId"/> is the tenant boundary.
/// </summary>
public class SettlementReviewItem
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid TransactionId { get; set; }

    /// <summary>Server-computed total, decimal form of the compared minor units.</summary>
    public decimal ExpectedAmount { get; set; }

    /// <summary>Provider-reported received amount, decimal form of the compared minor units.</summary>
    public decimal ProviderAmount { get; set; }

    public string Currency { get; set; } = "usd";
    public SettlementReviewStatus Status { get; set; } = SettlementReviewStatus.Open;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }

    /// <summary>Operator-supplied; optional (a note is always required).</summary>
    public Guid? ResolvedByUserId { get; set; }
    public string? ResolutionNote { get; set; }

    public Property Property { get; set; } = null!;
    public PaymentTransaction Transaction { get; set; } = null!;
}
