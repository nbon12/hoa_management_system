using FastEndpoints;
using HOAManagementCompany.Features.Notifications;
using HOAManagementCompany.Features.Payments;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.DevTools;

/// <summary>
/// Test-support endpoint (020-D FR-D11): returns the last verification/claim code the notifier
/// delivered to a contact, and (030 T054) the newest invitation link and (042) password link emailed to it, from the
/// in-memory <see cref="AuthCodeVault"/>. Gate parity with
/// <see cref="E2ECleanupEndpoint"/>: Production/Staging hard block, DevTools flag, constant-time
/// shared secret.
/// </summary>
public class E2EAuthCodesEndpoint(
    AuthCodeVault vault, ApplicationDbContext db, NotificationLinks links, IConfiguration config, IOptions<JobsOptions> jobs, IHostEnvironment env)
    : EndpointWithoutRequest
{
    public override void Configure()
    {
        Get("/e2e/auth-codes");
        AllowAnonymous();
        Description(x => x.WithTags("DevTools").ExcludeFromDescription());
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (!await E2ETestSupportGate.PassAsync(this, config, jobs.Value, env, ct)) return;

        var contact = Query<string>("contact", isRequired: false) ?? "";
        var verification = vault.GetVerification(contact);
        var claim = vault.GetClaim(contact);
        var invitationLink = vault.GetInvitationLink(contact);
        var resetLink = vault.GetResetLink(contact);
        // 043: as the announcement emails of their community have it, without emailing everybody there.
        var home = await db.UserProperties.Where(up => up.User.Email == contact).Select(up => new { up.UserId, up.Property.CommunityId }).FirstOrDefaultAsync(ct);
        var unsubscribeLink = home is null ? null
            : links.PageLink(links.Create(new UnsubscribeTarget(home.UserId, NotificationCatalogue.Announcements, home.CommunityId)));
        if (verification is null && claim is null && invitationLink is null && resetLink is null && unsubscribeLink is null)
        {
            await SendNotFoundAsync(ct);
            return;
        }

        await SendAsync(new { contact, verificationCode = verification, claimCode = claim, invitationLink, resetLink, unsubscribeLink }, 200, ct);
    }
}
