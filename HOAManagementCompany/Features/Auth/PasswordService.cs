using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Auth.Models;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Invitations;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Auth;

/// <summary>
/// 042: the one place that replaces a password, with an emailed link or for a signed-in person. Each
/// way locks the account's row first and ends everything else that is open in the same transaction.
/// </summary>
public class PasswordService(
    UserManager<ApplicationUser> users,
    ApplicationDbContext db,
    AuthService auth,
    IAuthNotifier notifier,
    AppLinks links,
    TimeProvider clock,
    ILogger<PasswordService> logger)
{
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(1);
    public const int LinksPerHour = 5;

    /// <summary>
    /// FR-002, FR-012: emails a link if the address has an account that got fewer than
    /// <see cref="LinksPerHour"/> in the last hour. It never throws, so the caller has nothing to tell apart.
    /// </summary>
    public async Task RequestLinkAsync(string email)
    {
        try
        {
            var user = await users.FindByEmailAsync(email.Trim());
            if (user is null)
            {
                logger.LogInformation("PasswordLinkRequested: no account");
                return;
            }

            var token = InvitationTokens.New();
            if (!await SaveLinkAsync(user.Id, token))
            {
                logger.LogWarning("PasswordLinkRequested: User={UserId} over the hourly limit", user.Id);
                return;
            }
            await notifier.SendPasswordLinkAsync(user.Email!, links.Link($"/reset-password#t={token}"));
            logger.LogInformation("PasswordLinkRequested: User={UserId} issued", user.Id);
        }
        catch (Exception ex)
        {
            // A provider's message can hold the address or the link, so only the type is logged.
            logger.LogError("PasswordLinkFailed: {ErrorType}", ex.GetType().Name);
        }
    }

    private Task<bool> SaveLinkAsync(string userId, string token) => InTransactionAsync(async () =>
    {
        await LockUserAsync(userId, default);
        var now = clock.GetUtcNow();
        if (await db.PasswordResets.CountAsync(r => r.UserId == userId && r.CreatedAt > now.AddHours(-1)) >= LinksPerHour)
            return false;
        db.PasswordResets.Add(new PasswordReset
        {
            UserId = userId, TokenHash = AuthCrypto.Hash(token), CreatedAt = now, ExpiresAt = now + LinkLifetime,
        });
        await db.SaveChangesAsync();
        return true;
    }, default);

    /// <summary>The address of the account a link is for. Throws the exact refusal when it doesn't work (FR-005).</summary>
    public async Task<string> CheckLinkAsync(string token, CancellationToken ct)
    {
        var link = await WorkingLinkAsync(token, ct);
        return await db.Users.Where(u => u.Id == link.UserId).Select(u => u.Email!).FirstAsync(ct);
    }

    /// <summary>Sets the password with a link. Nobody is signed in afterwards (FR-010).</summary>
    public async Task ResetAsync(string token, string newPassword, CancellationToken ct)
    {
        var email = await InTransactionAsync(async () =>
        {
            var user = await LockUserAsync((await WorkingLinkAsync(token, ct)).UserId, ct);
            // Another request may have used it while this one waited for the row.
            await WorkingLinkAsync(token, ct);
            await ReplacePasswordAsync(user, newPassword, ct);
            logger.LogInformation("PasswordReset: User={UserId}", user.Id);
            return user.Email!;
        }, ct);
        await NotifyChangedAsync(email);
    }

    /// <summary>Sets the caller's password and gives this browser a new session on the same home (FR-007, FR-010).</summary>
    public async Task<AuthResult> ChangeAsync(string userId, Guid? propertyId, string currentPassword, string newPassword, CancellationToken ct)
    {
        var (session, refusal) = await InTransactionAsync<(AuthResult?, DomainException?)>(async () =>
        {
            var user = await LockUserAsync(userId, ct);
            if (await users.IsLockedOutAsync(user))
            {
                logger.LogWarning("PasswordChangeRefused: User={UserId} locked", userId);
                return (null, new DomainException("TOO_MANY_ATTEMPTS",
                    "Too many wrong passwords. Wait, or get a link by email to choose a new one.", StatusCodes.Status429TooManyRequests));
            }
            if (!await users.CheckPasswordAsync(user, currentPassword))
            {
                // Returned and not thrown, because the failed try has to be saved.
                await users.AccessFailedAsync(user);
                logger.LogWarning("PasswordChangeRefused: User={UserId} wrong current password", userId);
                return (null, CompanyErrors.Validation(new CompanyErrors.FieldError("currentPassword", "That isn't your current password.")));
            }
            await ReplacePasswordAsync(user, newPassword, ct);
            logger.LogInformation("PasswordChanged: User={UserId}", userId);
            return (await auth.SignInAsync(user, ct, propertyId), null);
        }, ct);
        if (refusal is not null)
            throw refusal;
        await NotifyChangedAsync(session!.Response.User.Email);
        return session;
    }

    // ── Shared pieces ───────────────────────────────────────────────────────

    private async Task ReplacePasswordAsync(ApplicationUser user, string newPassword, CancellationToken ct)
    {
        // FR-008: saved together with the password.
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        var result = await users.ResetPasswordAsync(user, await users.GeneratePasswordResetTokenAsync(user), newPassword);
        if (!result.Succeeded)
            throw CompanyErrors.Validation(result.Errors.Select(e => new CompanyErrors.FieldError("newPassword", e.Description)).ToArray());

        // Access tokens end by themselves: the security stamp is a new one (SessionStamp).
        DateTimeOffset? now = clock.GetUtcNow();
        await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
        await db.AiConnections.Where(c => c.UserId == user.Id && c.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevokedAt, now), ct);
        await db.PasswordResets.Where(r => r.UserId == user.Id && r.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.UsedAt, now), ct);
    }

    private async Task<PasswordReset> WorkingLinkAsync(string token, CancellationToken ct)
    {
        var hash = AuthCrypto.Hash(token);
        var link = await db.PasswordResets.AsNoTracking().FirstOrDefaultAsync(r => r.TokenHash == hash, ct);
        if (link is { UsedAt: null } && link.ExpiresAt > clock.GetUtcNow())
            return link;

        var (code, message, status) = link switch
        {
            null => ("RESET_LINK_INVALID", "This link doesn't work.", StatusCodes.Status404NotFound),
            { UsedAt: not null } => ("RESET_LINK_USED",
                "This link was already used, or the password was changed after it was sent.", StatusCodes.Status410Gone),
            _ => ("RESET_LINK_EXPIRED", "This link is more than 1 hour old.", StatusCodes.Status410Gone),
        };
        logger.LogWarning("PasswordLinkRefused: User={UserId} Code={Code}", link?.UserId, code);
        throw new DomainException(code, message, status);
    }

    private Task<ApplicationUser> LockUserAsync(string userId, CancellationToken ct) => db.Users
        .FromSqlInterpolated($"""SELECT * FROM "AspNetUsers" WHERE "Id" = {userId} FOR UPDATE""")
        .FirstAsync(ct);

    private Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // Rows read before the lock would keep their old values.
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await work();
            await tx.CommitAsync(ct);
            return result;
        });

    private async Task NotifyChangedAsync(string email)
    {
        try
        {
            await notifier.SendPasswordChangedAsync(email, links.Link("/forgot-password"));
        }
        catch (Exception ex)
        {
            // The password is already changed, so the answer has to say so.
            logger.LogError("PasswordChangedEmailFailed: {ErrorType}", ex.GetType().Name);
        }
    }
}
