namespace HOAManagementCompany.Domain.Enums;

/// <summary>Lifecycle of a settlement held for review by the amount cross-check (018 FR-B5). String-persisted.</summary>
public enum SettlementReviewStatus
{
    Open,
    Resolved,
    Dismissed,
}
