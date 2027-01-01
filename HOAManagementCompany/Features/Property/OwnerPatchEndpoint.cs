using FastEndpoints;
using HOAManagementCompany.Features.Common;
using FluentValidation;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Property.Models;
using HOAManagementCompany.Features.Residents;

namespace HOAManagementCompany.Features.Property;

public class OwnerPatchEndpoint(ResidentAccess access, PropertyService propertyService) : Endpoint<OwnerPatchRequest, OwnerDto>
{
    public override void Configure()
    {
        Patch("/property/owner");
        // 019-C FR-C6: an email change sends mail to an address the caller picks, so this write has
        // the per-user `resident-writes` limit, not just the global backstop.
        Description(x => x.WithName("PatchOwner").WithTags("Property").RequireRateLimiting("resident-writes"));
    }

    public override async Task HandleAsync(OwnerPatchRequest req, CancellationToken ct)
    {
        // 030 FR-024g: re-check the resident link and the community status on every request.
        var home = await access.RequireAsync(User, ResidentOperation.Write, ct);
        var propertyId = home.PropertyId;
        try { await SendOkAsync(await propertyService.PatchOwnerAsync(propertyId, home.UserId, req, ct), ct); }
        catch (DomainException ex) { HttpContext.Response.StatusCode = ex.StatusCode;
        await HttpContext.Response.WriteAsJsonAsync(new { code = ex.Code, message = ex.Message }, ct); }
    }
}

// 019-C FR-C6: every editable field is bounded. Only the fields on OwnerPatchRequest can change;
// account number, voting rights, community and the rest are not bindable (unknown JSON is ignored).
public class OwnerPatchValidator : Validator<OwnerPatchRequest>
{
    public const int NameMax = 100;
    public const int SecondOwnerMax = 200;
    public const int EmailMax = 254;
    public const int MailingAddressMax = 500;

    public OwnerPatchValidator()
    {
        When(x => x.FirstName is not null, () => RuleFor(x => x.FirstName!).NotEmpty().MaximumLength(NameMax));
        When(x => x.LastName is not null, () => RuleFor(x => x.LastName!).NotEmpty().MaximumLength(NameMax));
        When(x => x.OwnerName2 is not null, () => RuleFor(x => x.OwnerName2!).MaximumLength(SecondOwnerMax));
        When(x => x.Email is not null, () => RuleFor(x => x.Email!).NotEmpty().MaximumLength(EmailMax).EmailAddress());
        When(x => x.MailingAddress is not null, () => RuleFor(x => x.MailingAddress!).MaximumLength(MailingAddressMax));
        When(x => !string.IsNullOrWhiteSpace(x.Phone), () => RuleFor(x => x.Phone!)
            .Must(p => PhoneNumbers.ToE164(p) is not null)
            .WithMessage("phone must be a valid phone number, e.g. +19195551234 or (919) 555-1234."));
    }
}

// 019-C FR-C6: completes an owner email change. The code was sent to the new address by
// PATCH /property/owner; only the user who asked can confirm it, and only then does it apply.
public class OwnerEmailConfirmEndpoint(ResidentAccess access, PropertyService propertyService)
    : Endpoint<OwnerEmailConfirmRequest, OwnerDto>
{
    public override void Configure()
    {
        Post("/property/owner/email/confirm");
        Description(x => x.WithName("ConfirmOwnerEmail").WithTags("Property").RequireRateLimiting("resident-writes"));
    }

    public override async Task HandleAsync(OwnerEmailConfirmRequest req, CancellationToken ct)
    {
        var home = await access.RequireAsync(User, ResidentOperation.Write, ct);
        await SendOkAsync(await propertyService.ConfirmOwnerEmailAsync(home.PropertyId, home.UserId, req, ct), ct);
    }
}

public class OwnerEmailConfirmValidator : Validator<OwnerEmailConfirmRequest>
{
    public OwnerEmailConfirmValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(OwnerPatchValidator.EmailMax).EmailAddress();
        RuleFor(x => x.Code).NotEmpty().Length(6);
        RuleFor(x => x.CurrentPassword).NotEmpty().OverridePropertyName("currentPassword");
    }
}
