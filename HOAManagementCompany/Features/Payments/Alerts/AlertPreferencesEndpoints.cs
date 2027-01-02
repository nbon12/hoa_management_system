using System.Text.RegularExpressions;
using FastEndpoints;
using FluentValidation;
using FluentValidation.Results;
using HOAManagementCompany.Features.Notifications;
using HOAManagementCompany.Features.Residents;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Payments.Alerts;

/// <summary>Current alert opt-in matrix for the signed-in owner. Phone is the owner's own (FR-013).</summary>
public sealed record AlertPreferencesDto(bool SmsOptIn, bool EmailOptIn, string? AlertPhone);

/// <summary>
/// Desired opt-in state. A channel left out keeps its current state, so a page loaded before a STOP reply
/// can't turn SMS back on by saving something else. SMS requires a phone (in the request or already on file).
/// </summary>
public sealed record UpdateAlertPreferencesRequest(bool? SmsOptIn, bool? EmailOptIn, string? AlertPhone);

/// <summary>
/// GET /payments/alert-preferences — returns the owner's current opt-in flags + alert phone.
/// Alerts default OFF (TCPA-safe); a brand-new owner reads back all-false.
/// </summary>
public class GetAlertPreferencesEndpoint(ResidentAccess access, ApplicationDbContext db) : EndpointWithoutRequest<AlertPreferencesDto>
{
    public override void Configure()
    {
        Get("/payments/alert-preferences");
        Description(x => x.WithName("GetAlertPreferences").WithTags("Payments"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        // 030 FR-024g: re-check the resident link and the community status on every request.
        var home = await access.RequireAsync(User, ResidentOperation.Read, ct);
        var propertyId = home.PropertyId;
        var owner = await db.Owners.FirstOrDefaultAsync(o => o.PropertyId == propertyId, ct);
        if (owner is null) { await SendNotFoundAsync(ct); return; }

        await SendOkAsync(new AlertPreferencesDto(owner.AlertSmsOptIn, owner.AlertEmailOptIn, owner.AlertPhone), ct);
    }
}

/// <summary>
/// PUT /payments/alert-preferences — updates the opt-in matrix. Every channel whose state changes
/// appends an immutable <see cref="AlertConsent"/> row (opt_in/opt_out) with the consent text and
/// source IP — the TCPA paper trail (FR-031). SMS may only be enabled once a phone is on file.
/// </summary>
public class UpdateAlertPreferencesEndpoint(ResidentAccess access, ApplicationDbContext db, PaymentAlertSettings settings,
    TimeProvider clock, ILogger<UpdateAlertPreferencesEndpoint> logger)
    : Endpoint<UpdateAlertPreferencesRequest, AlertPreferencesDto>
{
    public override void Configure()
    {
        Put("/payments/alert-preferences");
        Description(x => x.WithName("UpdateAlertPreferences").WithTags("Payments"));
    }

    public override async Task HandleAsync(UpdateAlertPreferencesRequest req, CancellationToken ct)
    {
        // 030 FR-024g: re-check the resident link and the community status on every request.
        // 043 FR-005: for the home that is named, which needn't be the selected one.
        var named = HttpContext.Request.Query.TryGetValue("homeId", out var value);
        if (!Guid.TryParse(value, out var homeId) && named)
        {
            // Never the selected home instead: this would change the alerts of the wrong one.
            AddError(new ValidationFailure("homeId", "homeId must be the id of a home."));
            await SendErrorsAsync(422, ct);
            return;
        }
        var home = named
            ? await access.RequireForHomeAsync(User, homeId, ResidentOperation.Write, ct)
            : await access.RequireAsync(User, ResidentOperation.Write, ct);
        var propertyId = home.PropertyId;
        var owner = await db.Owners.FirstOrDefaultAsync(o => o.PropertyId == propertyId, ct);
        if (owner is null) { await SendNotFoundAsync(ct); return; }

        var phone = string.IsNullOrWhiteSpace(req.AlertPhone) ? owner.AlertPhone : req.AlertPhone.Trim();
        var sms = req.SmsOptIn ?? owner.AlertSmsOptIn;
        var email = req.EmailOptIn ?? owner.AlertEmailOptIn;
        if (sms && string.IsNullOrWhiteSpace(phone))
        {
            AddError(new ValidationFailure("alertPhone", "A phone number is required to enable SMS alerts."));   // named as the validator does
            await SendErrorsAsync(422, ct);   // matches the global validation status (Program.cs Errors.StatusCode).
            return;
        }

        var (smsBefore, emailBefore) = (owner.AlertSmsOptIn, owner.AlertEmailOptIn);
        await settings.UpdateAsync(owner, sms, email, phone, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        if (sms != smsBefore) NotificationLog.Changed(logger, home.UserId, $"{NotificationCatalogue.PaymentFailed}_text", propertyId, smsBefore, sms, clock.GetUtcNow());
        if (email != emailBefore) NotificationLog.Changed(logger, home.UserId, NotificationCatalogue.PaymentFailed, propertyId, emailBefore, email, clock.GetUtcNow());

        await SendOkAsync(new AlertPreferencesDto(owner.AlertSmsOptIn, owner.AlertEmailOptIn, owner.AlertPhone), ct);
    }
}

public partial class UpdateAlertPreferencesValidator : Validator<UpdateAlertPreferencesRequest>
{
    // E.164: leading '+', country digit 1–9, up to 15 digits total (FR-013, stored encrypted at rest).
    [GeneratedRegex(@"^\+[1-9]\d{1,14}$")]
    private static partial Regex E164();

    public UpdateAlertPreferencesValidator()
    {
        RuleFor(x => x.AlertPhone)
            .Must(p => string.IsNullOrWhiteSpace(p) || E164().IsMatch(p.Trim()))
            .WithMessage("alertPhone must be in E.164 format, e.g. +19195551234.");
    }
}
