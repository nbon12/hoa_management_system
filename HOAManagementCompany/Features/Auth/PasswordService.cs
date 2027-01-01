using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Auth.Models;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Invitations;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Auth;

/// <summary>How long recovery takes. Tests shorten <see cref="AnswerAfter"/>.</summary>
/// <param name="MailLimit">A link that takes longer to send is given up on.</param>
/// <param name="AnswerAfter">When a request for a link is answered. Later than any work can last.</param>
/// <param name="NoticeWait">How long a changed password waits for its notice. Short: until the answer, other tabs have no session.</param>
public sealed record PasswordTiming(TimeSpan MailLimit, TimeSpan AnswerAfter, TimeSpan NoticeWait)
{
    public static readonly PasswordTiming Default = new(TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1));
}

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
    PasswordTiming timing,
    AccountNotices notices,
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
        // Everything is over before the answer, so its time never depends on the mail service.
        using var limit = new CancellationTokenSource(timing.MailLimit);
        var ct = limit.Token;
        try
        {
            var user = await users.FindByEmailAsync(email.Trim());
            if (user is null)
            {
                logger.LogInformation("PasswordLinkRequested: no account");
                return;
            }

            var token = InvitationTokens.New();
            if (!await SaveLinkAsync(user, token, ct))
            {
                logger.LogWarning("PasswordLinkRequested: User={UserId} over the hourly limit", user.Id);
                return;
            }
            if (await notifier.SendPasswordLinkAsync(user.Email!, links.Link($"/reset-password#t={token}"), ct))
                logger.LogInformation("PasswordLinkRequested: User={UserId} issued", user.Id);
            else
                await db.PasswordResets.Where(r => r.TokenHash == AuthCrypto.Hash(token))
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.NotSent, true), CancellationToken.None);
        }
        catch (Exception ex)
        {
            // A provider's message can hold the address or the link, so only the type is logged.
            logger.LogError("PasswordLinkFailed: {ErrorType}", ex.GetType().Name);
        }
    }

    private Task<bool> SaveLinkAsync(ApplicationUser user, string token, CancellationToken ct) => InTransactionAsync(async () =>
    {
        await LockUserAsync(user.Id, ct);
        var now = clock.GetUtcNow();
        if (await db.PasswordResets.CountAsync(r => r.UserId == user.Id && !r.NotSent && r.CreatedAt > now.AddHours(-1), ct) >= LinksPerHour)
            return false;
        db.PasswordResets.Add(new PasswordReset
        {
            UserId = user.Id, TokenHash = AuthCrypto.Hash(token), EmailHash = HashOf(user), CreatedAt = now, ExpiresAt = now + LinkLifetime,
        });
        await db.SaveChangesAsync(ct);
        return true;
    }, ct);

    private static string HashOf(ApplicationUser user) => AuthCrypto.Hash(user.Email!.ToUpperInvariant());

    /// <summary>The address of the account a link is for. Throws the exact refusal when it doesn't work (FR-005).</summary>
    public async Task<string> CheckLinkAsync(string token, CancellationToken ct) => (await WorkingLinkAsync(token, ct)).User.Email!;

    /// <summary>Sets the password with a link. Nobody is signed in afterwards (FR-010).</summary>
    public async Task ResetAsync(string token, string newPassword, CancellationToken ct)
    {
        var notice = await InTransactionAsync(async () =>
        {
            var user = await LockUserAsync((await WorkingLinkAsync(token, ct)).UserId, ct);
            // Another request may have used it while this one waited for the row.
            await WorkingLinkAsync(token, ct);
            var queued = await ReplacePasswordAsync(user, newPassword, ct);
            logger.LogInformation("PasswordReset: User={UserId}", user.Id);
            return queued;
        }, ct);
        await notices.SendAsync(notice);
    }

    /// <summary>Sets the caller's password and gives this browser a new session on the same home (FR-007, FR-010).</summary>
    public async Task<AuthResult> ChangeAsync(string userId, Guid? propertyId, string currentPassword, string newPassword, CancellationToken ct)
    {
        var (session, notice, refusal) = await InTransactionAsync<(AuthResult?, Guid, DomainException?)>(async () =>
        {
            var user = await LockUserAsync(userId, ct);
            if (await CheckCurrentAsync(user, currentPassword) is { } wrong)
                return (null, default, wrong);
            var queued = await ReplacePasswordAsync(user, newPassword, ct);
            logger.LogInformation("PasswordChanged: User={UserId}", userId);
            return (await auth.SignInAsync(user, ct, propertyId), queued, null);
        }, ct);
        if (refusal is not null)
            throw refusal;
        await notices.SendAsync(notice);
        return session!;
    }

    /// <summary>FR-015: refuses unless the caller knows their password. Call it before loading anything else.</summary>
    public async Task RequireCurrentAsync(string userId, string currentPassword, CancellationToken ct)
    {
        if (await InTransactionAsync(async () => await CheckCurrentAsync(await LockUserAsync(userId, ct), currentPassword), ct) is { } refusal)
            throw refusal;
    }

    // ── Shared pieces ───────────────────────────────────────────────────────

    /// <summary>The refusal, or null. Returned and not thrown, because a failed try has to be saved.</summary>
    private async Task<DomainException?> CheckCurrentAsync(ApplicationUser user, string currentPassword)
    {
        if (await users.IsLockedOutAsync(user))
        {
            logger.LogWarning("CurrentPasswordRefused: User={UserId} locked", user.Id);
            return new DomainException("TOO_MANY_ATTEMPTS",
                "Too many wrong passwords. Wait, or get a link by email to choose a new one.", StatusCodes.Status429TooManyRequests);
        }
        if (await users.CheckPasswordAsync(user, currentPassword))
            return null;
        await users.AccessFailedAsync(user);
        logger.LogWarning("CurrentPasswordRefused: User={UserId} wrong", user.Id);
        return CompanyErrors.Validation(new CompanyErrors.FieldError("currentPassword", "That isn't your current password."));
    }

    /// <summary>Returns the queued notice.</summary>
    private async Task<Guid> ReplacePasswordAsync(ApplicationUser user, string newPassword, CancellationToken ct)
    {
        // FR-008: saved together with the password.
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        var result = await users.ResetPasswordAsync(user, await users.GeneratePasswordResetTokenAsync(user), newPassword);
        if (!result.Succeeded)
            throw CompanyErrors.Validation(result.Errors.Select(e => new CompanyErrors.FieldError("newPassword", e.Description)).ToArray());

        var notice = notices.QueuePasswordChanged(user);
        await db.SaveChangesAsync(ct);

        // Access tokens end by themselves: the security stamp is a new one (SessionStamp).
        DateTimeOffset? now = clock.GetUtcNow();
        await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
        await db.AiConnections.Where(c => c.UserId == user.Id && c.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevokedAt, now), ct);
        await db.PasswordResets.Where(r => r.UserId == user.Id && r.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.UsedAt, now), ct);
        return notice;
    }

    private async Task<PasswordReset> WorkingLinkAsync(string token, CancellationToken ct)
    {
        var hash = AuthCrypto.Hash(token);
        var link = await db.PasswordResets.AsNoTracking().Include(r => r.User).FirstOrDefaultAsync(r => r.TokenHash == hash, ct);
        if (link is not null && link.EmailHash != HashOf(link.User))
            link = null;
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
}
