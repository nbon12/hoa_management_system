using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Auth.Models;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Invitations;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Auth;

/// <summary>How long recovery takes. Tests shorten <see cref="AnswerAfter"/>.</summary>
/// <param name="MailLimit">An email that takes longer is given up on.</param>
/// <param name="AnswerAfter">When a request for a link is answered. Later than any work can last.</param>
public sealed record PasswordTiming(TimeSpan MailLimit, TimeSpan AnswerAfter)
{
    public static readonly PasswordTiming Default = new(TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(3));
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
    IServiceScopeFactory scopes,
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
            if (await SendLinkAsync(user, token, ct))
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

    private async Task<bool> SendLinkAsync(ApplicationUser user, string token, CancellationToken ct)
    {
        try
        {
            return await notifier.SendPasswordLinkAsync(user.Email!, links.Link($"/reset-password#t={token}"), ct);
        }
        catch (Exception ex)
        {
            logger.LogError("PasswordLinkNotSent: User={UserId} {ErrorType}", user.Id, ex.GetType().Name);
            return false;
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
        await SendNoticeAsync(notice);
    }

    /// <summary>Sets the caller's password and gives this browser a new session on the same home (FR-007, FR-010).</summary>
    public async Task<AuthResult> ChangeAsync(string userId, Guid? propertyId, string currentPassword, string newPassword, CancellationToken ct)
    {
        var (session, notice, refusal) = await InTransactionAsync<(AuthResult?, Guid, DomainException?)>(async () =>
        {
            var user = await LockUserAsync(userId, ct);
            if (await users.IsLockedOutAsync(user))
            {
                logger.LogWarning("PasswordChangeRefused: User={UserId} locked", userId);
                return (null, default, new DomainException("TOO_MANY_ATTEMPTS",
                    "Too many wrong passwords. Wait, or get a link by email to choose a new one.", StatusCodes.Status429TooManyRequests));
            }
            if (!await users.CheckPasswordAsync(user, currentPassword))
            {
                // Returned and not thrown, because the failed try has to be saved.
                await users.AccessFailedAsync(user);
                logger.LogWarning("PasswordChangeRefused: User={UserId} wrong current password", userId);
                return (null, default, CompanyErrors.Validation(new CompanyErrors.FieldError("currentPassword", "That isn't your current password.")));
            }
            var queued = await ReplacePasswordAsync(user, newPassword, ct);
            logger.LogInformation("PasswordChanged: User={UserId}", userId);
            return (await auth.SignInAsync(user, ct, propertyId), queued, null);
        }, ct);
        if (refusal is not null)
            throw refusal;
        await SendNoticeAsync(notice);
        return session!;
    }

    // ── Shared pieces ───────────────────────────────────────────────────────

    /// <summary>Returns the queued notice.</summary>
    private async Task<Guid> ReplacePasswordAsync(ApplicationUser user, string newPassword, CancellationToken ct)
    {
        // FR-008: saved together with the password.
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        var result = await users.ResetPasswordAsync(user, await users.GeneratePasswordResetTokenAsync(user), newPassword);
        if (!result.Succeeded)
            throw CompanyErrors.Validation(result.Errors.Select(e => new CompanyErrors.FieldError("newPassword", e.Description)).ToArray());

        var notice = QueueNotice(user);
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

    // ── The notice (FR-011) ─────────────────────────────────────────────────

    /// <summary>Queued in the transaction of the new password, because it is how an owner learns that somebody took over.</summary>
    private Guid QueueNotice(ApplicationUser user)
    {
        var notice = new OutboxMessage
        {
            Id = Guid.NewGuid(), Kind = OutboxDispatcher.PasswordChanged, RecipientUserId = user.Id,
            PayloadJson = JsonSerializer.Serialize(new AlertMessage(user.Email!, "Your NekoHOA password was changed",
                "The password of your NekoHOA account was just changed. Other devices were signed out, and any AI app you " +
                $"connected was disconnected.\n\nIf it wasn't you, choose a new password now:\n\n{links.Link("/forgot-password")}")),
        };
        db.OutboxMessages.Add(notice);
        return notice.Id;
    }

    /// <summary>
    /// Sends the notice now, and waits for it only so long: this browser's new session is in the answer, and its
    /// old one has ended. What isn't sent by then goes out with the next hourly sweep of the outbox.
    /// </summary>
    private Task SendNoticeAsync(Guid id) => Task.WhenAny(SendInItsOwnScopeAsync(id), Task.Delay(timing.MailLimit));

    private async Task SendInItsOwnScopeAsync(Guid id)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchAsync(id);
        }
        catch (Exception ex)
        {
            logger.LogError("PasswordChangedEmailFailed: {ErrorType}", ex.GetType().Name);
        }
    }
}
