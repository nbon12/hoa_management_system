using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Infrastructure.Persistence;

namespace HOAManagementCompany.Features.Payments.Alerts;

/// <summary>The one place that changes a home's payment alerts for a person, with the consent record (FR-031, 043 FR-005).</summary>
public sealed class PaymentAlertSettings(ApplicationDbContext db)
{
    private const string SmsOptInText =
        "I agree to receive SMS payment alerts from NekoHOA. Msg & data rates may apply. Reply STOP to opt out.";
    private const string EmailOptInText = "I agree to receive email payment alerts from NekoHOA.";

    /// <summary>What is null stays as it is.</summary>
    public async Task UpdateAsync(Owner owner, bool? sms, bool? email, string? phone, string? ip, CancellationToken ct)
    {
        if (sms is { } s && s != owner.AlertSmsOptIn) AppendConsent(owner, "sms", s, ip);
        if (email is { } e && e != owner.AlertEmailOptIn) AppendConsent(owner, "email", e, ip);
        owner.AlertSmsOptIn = sms ?? owner.AlertSmsOptIn;
        owner.AlertEmailOptIn = email ?? owner.AlertEmailOptIn;
        owner.AlertPhone = phone ?? owner.AlertPhone;
        owner.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private void AppendConsent(Owner owner, string channel, bool optIn, string? ip) =>
        db.AlertConsents.Add(new AlertConsent
        {
            OwnerId = owner.Id,
            Channel = channel,
            Action = optIn ? "opt_in" : "opt_out",
            ConsentText = optIn ? (channel == "sms" ? SmsOptInText : EmailOptInText) : $"Opted out of {channel} payment alerts.",
            SourceIp = ip,
        });
}
