using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Common;
using HOAManagementCompany.Features.Property.Models;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Property;

// <!-- REPOWISE:START domain=property -->
// Property, owner, directory fields, address history; scoped by JWT propertyId.
// <!-- REPOWISE:END -->

public class PropertyService(
    ApplicationDbContext db,
    EmailVerificationService emailVerification,
    UserManager<ApplicationUser> userManager,
    PasswordService passwords,
    AccountNotices notices,
    ILogger<PropertyService> logger)
{
    public async Task<PropertyDto> GetPropertyAsync(Guid propertyId, CancellationToken ct = default)
    {
        var p = await db.Properties.Include(x => x.Community).FirstOrDefaultAsync(x => x.Id == propertyId, ct)
            ?? throw new DomainException("NOT_FOUND", "Property not found.", 404);
        // 039 FR-016: the community's rule. The home's own late fee columns are no longer used.
        var rule = await db.CommunityDuesSettings.AsNoTracking().FirstOrDefaultAsync(s => s.CommunityId == p.CommunityId && s.LateFeeEnabled, ct);
        return MapProperty(p, rule);
    }

    public async Task<OwnerDto> GetOwnerAsync(Guid propertyId, string? userId = null, CancellationToken ct = default)
    {
        var owner = await db.Owners.FirstOrDefaultAsync(o => o.PropertyId == propertyId, ct)
            ?? throw new DomainException("NOT_FOUND", "Owner not found.", 404);
        var property = await db.Properties.Include(x => x.Community).FirstOrDefaultAsync(x => x.Id == propertyId, ct)
            ?? throw new DomainException("NOT_FOUND", "Property not found.", 404);
        return MapOwner(owner, property, await PendingEmailAsync(userId, propertyId, ct));
    }

    // A pending change belongs to the user AND the home it was asked for (review finding on #102).
    private async Task<string?> PendingEmailAsync(string? userId, Guid propertyId, CancellationToken ct) =>
        userId is null ? null
            : (await emailVerification.PendingForUserAsync(userId, EmailVerificationService.PurposeEmailChange, propertyId, ct))?.Email;

    public async Task<OwnerDto> PatchOwnerAsync(Guid propertyId, string userId, OwnerPatchRequest req, CancellationToken ct = default)
    {
        var owner = await db.Owners.FirstOrDefaultAsync(o => o.PropertyId == propertyId, ct)
            ?? throw new DomainException("NOT_FOUND", "Owner not found.", 404);
        var property = await db.Properties.Include(x => x.Community).FirstOrDefaultAsync(x => x.Id == propertyId, ct)
            ?? throw new DomainException("NOT_FOUND", "Property not found.", 404);

        var mailingChanged = req.MailingAddress is not null && req.MailingAddress != owner.MailingAddress;

        if (req.FirstName is not null) owner.FirstName = req.FirstName;
        if (req.LastName is not null) owner.LastName = req.LastName;
        if (req.OwnerName2 is not null) owner.OwnerName2 = req.OwnerName2;
        // 019-C FR-C6: a new email never takes effect here. A code goes to the new address, and the
        // change is applied only by ConfirmOwnerEmailAsync once the owner proves they control it.
        var requestedEmail = req.Email is null ? null : EmailVerificationService.Normalize(req.Email);
        var emailChangeRequested = requestedEmail is not null
            && !string.Equals(requestedEmail, owner.Email.Trim(), StringComparison.OrdinalIgnoreCase);
        // Stored as E.164; an empty string clears the number. The validator has already rejected
        // anything that cannot be normalized.
        if (req.Phone is not null) owner.Phone = req.Phone.Trim().Length == 0 ? null : PhoneNumbers.ToE164(req.Phone);
        if (req.MailingToProperty.HasValue) owner.MailingToProperty = req.MailingToProperty.Value;
        if (req.MailingAddress is not null) owner.MailingAddress = req.MailingAddress;
        if (req.PaperlessStatements.HasValue) owner.PaperlessStatements = req.PaperlessStatements.Value;
        if (req.SmsReminders.HasValue) owner.SmsReminders = req.SmsReminders.Value;
        owner.UpdatedAt = DateTimeOffset.UtcNow;

        if (mailingChanged)
            db.AddressHistories.Add(new AddressHistory
            {
                PropertyId = propertyId,
                EventType = "change",
                Address = req.MailingAddress!,
                EffectiveDate = DateOnly.FromDateTime(DateTime.Today)
            });

        await db.SaveChangesAsync(ct);

        if (emailChangeRequested)
        {
            await emailVerification.RequestAsync(requestedEmail!, EmailVerificationService.PurposeEmailChange, userId, ct, propertyId);
            logger.LogInformation("Owner email change requested for property {PropertyId}; awaiting verification", propertyId);
        }

        return MapOwner(owner, property, await PendingEmailAsync(userId, propertyId, ct));
    }

    /// <summary>
    /// 019-C FR-C6: applies a pending owner email change once the code sent to the new address is
    /// confirmed by the same user who asked for it. The owner record takes the verified address, and
    /// so does the signed-in account's login identity when that login was the owner's old address —
    /// profile and sign-in never diverge. Refuses a login move onto an address another account signs in with.
    /// </summary>
    public async Task<OwnerDto> ConfirmOwnerEmailAsync(Guid propertyId, string userId, OwnerEmailConfirmRequest req, CancellationToken ct = default)
    {
        // 042 FR-015: the sign-in email may move with this, and a link sent to it replaces the password.
        await passwords.RequireCurrentAsync(userId, req.CurrentPassword, ct);

        var owner = await db.Owners.FirstOrDefaultAsync(o => o.PropertyId == propertyId, ct)
            ?? throw new DomainException("NOT_FOUND", "Owner not found.", 404);
        var property = await db.Properties.Include(x => x.Community).FirstOrDefaultAsync(x => x.Id == propertyId, ct)
            ?? throw new DomainException("NOT_FOUND", "Property not found.", 404);

        var verification = await emailVerification.ConfirmForUserAsync(
                req.Email, req.Code, EmailVerificationService.PurposeEmailChange, userId, propertyId, ct)
            ?? throw new DomainException("INVALID_OR_EXPIRED", "The code is invalid or has expired.", 400);
        var newEmail = verification.Email;

        var user = await userManager.FindByIdAsync(userId)
            ?? throw new DomainException("NOT_FOUND", "Account not found.", 404);

        // One SaveChanges commits the owner, the spent code and (when synced) the login identity
        // together: Identity's user store shares this scoped DbContext, so UpdateAsync saves all
        // pending changes in one implicit transaction (a bare transaction is not allowed under the
        // retrying execution strategy).
        Guid? notice = null;
        var oldOwnerEmail = owner.Email;
        owner.Email = newEmail;
        owner.UpdatedAt = DateTimeOffset.UtcNow;
        verification.ConsumedAt = DateTimeOffset.UtcNow;

        if (string.Equals(user.Email, oldOwnerEmail, StringComparison.OrdinalIgnoreCase))
        {
            // Only a login that moves can collide with another account's sign-in (review on #102):
            // a contact address that matches someone else's login is fine when this login stays put.
            var holder = await userManager.FindByEmailAsync(newEmail);
            if (holder is not null && holder.Id != user.Id)
            {
                db.ChangeTracker.Clear();
                throw new DomainException("EMAIL_IN_USE", "Another account already signs in with that email address.", 409);
            }
            notice = notices.QueueSignInMoved(user, user.Email!);
            // Keep the login identity in step with the verified address (UserName mirrors Email).
            user.Email = newEmail;
            user.NormalizedEmail = userManager.NormalizeEmail(newEmail);
            user.EmailConfirmed = true;
            if (string.Equals(user.UserName, oldOwnerEmail, StringComparison.OrdinalIgnoreCase))
            {
                user.UserName = newEmail;
                user.NormalizedUserName = userManager.NormalizeName(newEmail);
            }
            var result = await userManager.UpdateAsync(user);
            if (!result.Succeeded)
            {
                db.ChangeTracker.Clear();
                throw new DomainException("EMAIL_IN_USE", "Another account already signs in with that email address.", 409);
            }
        }
        else
        {
            await db.SaveChangesAsync(ct);
        }

        if (notice is { } saved)
            await notices.SendAsync(saved);
        logger.LogInformation("Owner email change verified and applied for property {PropertyId}", propertyId);
        return MapOwner(owner, property, null);
    }

    public async Task<IEnumerable<AddressHistoryDto>> GetAddressHistoryAsync(Guid propertyId, CancellationToken ct = default)
    {
        return await db.AddressHistories
            .Where(h => h.PropertyId == propertyId)
            .OrderByDescending(h => h.EffectiveDate)
            .Select(h => new AddressHistoryDto(h.Id, h.EventType, h.Address, h.EffectiveDate))
            .ToListAsync(ct);
    }

    public async Task<IEnumerable<DirectoryFieldDto>> GetDirectoryFieldsAsync(Guid propertyId, CancellationToken ct = default)
    {
        return await db.DirectoryFields
            .Where(d => d.PropertyId == propertyId)
            .Select(d => new DirectoryFieldDto(d.Id, d.FieldKey, d.Label, d.Shared))
            .ToListAsync(ct);
    }

    public async Task<DirectoryFieldDto> PatchDirectoryFieldAsync(Guid propertyId, string key, DirectoryFieldPatchRequest req, CancellationToken ct = default)
    {
        var field = await db.DirectoryFields.FirstOrDefaultAsync(d => d.PropertyId == propertyId && d.FieldKey == key, ct)
            ?? throw new DomainException("NOT_FOUND", $"Directory field '{key}' not found.", 404);

        field.Shared = req.Shared;
        await db.SaveChangesAsync(ct);
        return new DirectoryFieldDto(field.Id, field.FieldKey, field.Label, field.Shared);
    }

    private static PropertyDto MapProperty(Domain.Entities.Property p, CommunityDuesSettings? lateFee) => new(p.Id, p.AccountNumber, p.CommunityId.ToString(), p.Community.CommunityName, p.Address, p.City, p.State, p.Zip, p.Lot, p.Phase, p.Section, p.Block, p.FiscalYear, p.YearBuilt, p.Status, p.MonthlyAssessment, p.AnnualAssessment, p.AssessmentDueDay, lateFee?.LateFeeAmount ?? 0m, lateFee?.LateFeeDays ?? 0, p.FinanceChargeRate);

    private static OwnerDto MapOwner(Owner o, Domain.Entities.Property p, string? pendingEmail) => new(
        o.Id, o.FirstName, o.LastName, o.OwnerName2, o.Email, o.Phone,
        o.MailingToProperty, o.MailingAddress, o.PaperlessStatements, o.SmsReminders, o.VotingRights,
        p.AccountNumber, p.Community.CommunityName, $"{p.Address}, {p.City}, {p.State} {p.Zip}",
        p.CreatedAt.ToString("yyyy-MM-dd"), pendingEmail);
}
