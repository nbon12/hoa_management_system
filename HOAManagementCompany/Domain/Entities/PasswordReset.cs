namespace HOAManagementCompany.Domain.Entities;

// 042 FR-003: one emailed link that lets its holder choose a new password once.
public class PasswordReset
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty; // SHA-256; the link itself is never stored
    /// <summary>SHA-256 of the address it was sent to. Once the account signs in with another one, the link is dead.</summary>
    public string EmailHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>When it was used, or when another password change voided it.</summary>
    public DateTimeOffset? UsedAt { get; set; }
    /// <summary>The mail service didn't take it, as far as we know. It works all the same, but doesn't count towards the hourly limit.</summary>
    public bool NotSent { get; set; }

    public ApplicationUser User { get; set; } = null!;
}
