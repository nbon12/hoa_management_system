using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Domain.Entities;

public class Violation
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public Guid CommunityId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public ViolationCategory Category { get; set; }
    public ViolationStatus Status { get; set; }
    public DateOnly IssuedDate { get; set; }
    public DateOnly? ResolvedDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public decimal? FineAmount { get; set; }
    public string? ImageUrl { get; set; }

    /// <summary>Null for violations from before 041.</summary>
    public string? RuleCited { get; set; }

    /// <summary>The number of history entries. Every change adds exactly one (041 FR-003).</summary>
    public int Version { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Property Property { get; set; } = null!;
    public Community Community { get; set; } = null!;
    public ICollection<ViolationEvent> Events { get; set; } = [];
    public ICollection<ViolationPhoto> Photos { get; set; } = [];
}
