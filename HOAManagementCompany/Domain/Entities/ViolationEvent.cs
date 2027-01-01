using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Domain.Entities;

/// <summary>
/// One entry in a violation's history (041 FR-003): what happened, who did it and when. Written in the same
/// transaction as the change, and never changed or removed.
/// </summary>
public class ViolationEvent
{
    public Guid Id { get; set; }
    public Guid ViolationId { get; set; }

    /// <summary>The violation's <see cref="Violation.Version"/> after this entry. Unique per violation, so two writers can't take the same step.</summary>
    public int Number { get; set; }
    public ViolationEventKind Kind { get; set; }
    public string AuthorUserId { get; set; } = string.Empty;

    /// <summary>The author's name then, so that the history still reads right after they rename or lose their role.</summary>
    public string AuthorName { get; set; } = string.Empty;
    public string? Text { get; set; }
    public DateOnly? PreviousDueDate { get; set; }
    public DateOnly? DueDate { get; set; }

    /// <summary>Whether the owner says it is fixed. Set on replies only.</summary>
    public bool? SaysFixed { get; set; }

    /// <summary>How many emails it caused. Their outbox keys are <c>violation:{Id}:0</c> and up.</summary>
    public int EmailCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public Violation Violation { get; set; } = null!;
    public ApplicationUser Author { get; set; } = null!;
    public ICollection<ViolationPhoto> Photos { get; set; } = [];
}
