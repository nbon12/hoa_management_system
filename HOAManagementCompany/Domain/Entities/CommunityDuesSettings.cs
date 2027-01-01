namespace HOAManagementCompany.Domain.Entities;

// <!-- REPOWISE:START domain=entities -->
// CommunityDuesSettings: a community's late fee rule (039 US2). No row means no late fee.
// <!-- REPOWISE:END -->

public class CommunityDuesSettings
{
    public Guid CommunityId { get; set; }
    public bool LateFeeEnabled { get; set; }
    public decimal LateFeeAmount { get; set; }

    /// <summary>Days after the dues are charged on which the fee is added.</summary>
    public int LateFeeDays { get; set; }

    /// <summary>The rule covers dues charged on or after this day, so it never reaches back (FR-007).</summary>
    public DateOnly LateFeeFrom { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? UpdatedByUserId { get; set; }

    public Community Community { get; set; } = null!;
}
