using System.Security.Claims;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Auth;

/// <summary>
/// 042 FR-009: ties a session to the password it was made under. It is a hash of Identity's security
/// stamp, which changes with the password. Access tokens carry it as <see cref="Claim"/> and refresh
/// tokens store it, so a session made under an older password ends, however it was made.
/// </summary>
public static class SessionStamp
{
    public const string Claim = "sst";

    public static string Of(ApplicationUser user) => Of(user.SecurityStamp);

    public static DomainException Ended() => new("UNAUTHORIZED", "Authentication is required.", StatusCodes.Status401Unauthorized);

    private static string Of(string? securityStamp) => AuthCrypto.Hash(securityStamp ?? string.Empty);

    /// <summary>False when the account is gone, or its password changed since the access token was made.</summary>
    public static async Task<bool> IsCurrentAsync(ApplicationDbContext db, ClaimsPrincipal principal, CancellationToken ct)
    {
        var userId = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? principal.FindFirst("sub")?.Value;
        var account = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.SecurityStamp }).FirstOrDefaultAsync(ct);
        return account is not null && principal.FindFirst(Claim)?.Value == Of(account.SecurityStamp);
    }
}
