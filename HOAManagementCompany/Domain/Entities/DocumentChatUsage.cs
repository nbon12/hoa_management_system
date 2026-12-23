using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Domain.Entities;

/// <summary>
/// One question asked in the portal chat (035 FR-004, FR-005): who asked where, and what it cost. It never
/// holds the question or the answer.
/// </summary>
public class DocumentChatUsage
{
    public Guid Id { get; set; }
    public Guid CommunityId { get; set; }
    public Community Community { get; set; } = null!;

    /// <summary>Null after the account is deleted; the community's count stays right.</summary>
    public string? UserId { get; set; }
    public ApplicationUser? User { get; set; }

    public DateTimeOffset AskedAt { get; set; }
    public DocumentChatOutcome Outcome { get; set; }
    public string Model { get; set; } = string.Empty;
    public int Lookups { get; set; }
    public long InputTokens { get; set; }
    public long CacheReadTokens { get; set; }
    public long CacheWriteTokens { get; set; }
    public long OutputTokens { get; set; }
}
