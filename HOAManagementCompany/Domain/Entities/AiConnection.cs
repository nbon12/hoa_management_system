using HOAManagementCompany.Domain.Enums;

namespace HOAManagementCompany.Domain.Entities;

/// <summary>One approval by one person for one AI client to read their documents (034).</summary>
public class AiConnection
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = string.Empty;

    /// <summary>A Client ID Metadata Document URL, or a signed dynamic registration.</summary>
    public string ClientId { get; set; } = string.Empty;
    public string ClientName { get; set; } = string.Empty;
    public string RedirectUri { get; set; } = string.Empty;

    /// <summary>The PKCE S256 challenge the authorization code is bound to.</summary>
    public string CodeChallenge { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the client exchanged its code. Until then the connection isn't listed and can't be used.</summary>
    public DateTimeOffset? ActivatedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>Moves forward each time the client refreshes.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }

    public ApplicationUser User { get; set; } = null!;
    public ICollection<AiConnectionSecret> Secrets { get; set; } = [];
}

/// <summary>A hashed, single-use authorization code or refresh token. Used ones are kept until they expire, to detect replays.</summary>
public class AiConnectionSecret
{
    public Guid Id { get; set; }
    public Guid ConnectionId { get; set; }
    public AiSecretKind Kind { get; set; }
    public string Hash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>A concurrency token, so two uses of one secret can't both succeed.</summary>
    public DateTimeOffset? UsedAt { get; set; }

    public AiConnection Connection { get; set; } = null!;
}
