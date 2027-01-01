using System.Text.Json;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Configuration;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using HOAManagementCompany.Infrastructure.Persistence;

namespace HOAManagementCompany.Features.Auth;

/// <summary>
/// 042 FR-011, FR-015: emails that tell an owner that their password or sign-in address was changed, which is how
/// they learn that somebody took over. Queued in the transaction of the change, and tried until they are sent.
/// </summary>
public class AccountNotices(
    ApplicationDbContext db, AppLinks links, PasswordTiming timing, IServiceScopeFactory scopes, ILogger<AccountNotices> logger)
{
    /// <summary>The caller saves.</summary>
    public Guid QueuePasswordChanged(ApplicationUser user) => Queue(user, user.Email!, "Your NekoHOA password was changed",
        "The password of your NekoHOA account was just changed. Other devices were signed out, and any AI app you " +
        $"connected was disconnected.\n\nIf it wasn't you, choose a new password now:\n\n{links.Link("/forgot-password")}");

    /// <summary>To the address that can't sign in any more. The caller saves.</summary>
    public Guid QueueSignInMoved(ApplicationUser user, string oldEmail) => Queue(user, oldEmail, "Your NekoHOA sign-in email was changed",
        "Your NekoHOA account now signs in with another email address, and this one no longer works for it.\n\n" +
        "If it wasn't you, tell the person who manages your community right away.");

    private Guid Queue(ApplicationUser user, string to, string subject, string body)
    {
        var notice = new OutboxMessage
        {
            Id = Guid.NewGuid(), Kind = OutboxDispatcher.AccountNotice, RecipientUserId = user.Id,
            PayloadJson = JsonSerializer.Serialize(new AlertMessage(to, subject, body)),
        };
        db.OutboxMessages.Add(notice);
        return notice.Id;
    }

    /// <summary>
    /// Sends a saved notice now, and waits for it only so long: after a changed password this browser's new session is
    /// in the answer, and its old one has ended. What isn't sent by then goes out with the next hourly sweep.
    /// </summary>
    public Task SendAsync(Guid id) => Task.WhenAny(SendInItsOwnScopeAsync(id), Task.Delay(timing.NoticeWait));

    private async Task SendInItsOwnScopeAsync(Guid id)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchAsync(id);
        }
        catch (Exception ex)
        {
            logger.LogError("AccountNoticeFailed: {ErrorType}", ex.GetType().Name);
        }
    }
}
