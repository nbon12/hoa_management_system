using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Auth;

// 016-A FR-A3/A5: email-verification gate. Behaves uniformly regardless of account existence so it
// is not an enumeration oracle.
public class EmailVerificationService(
    ApplicationDbContext db,
    IAuthNotifier notifier,
    ILogger<EmailVerificationService> logger)
{
    public const string PurposeRegistration = "registration";
    public const string PurposeEmailChange = "email_change";

    private const int CodeExpiryMinutes = 30;
    private const int ProofExpiryMinutes = 15;
    private const int MaxAttempts = 5;

    public async Task RequestAsync(string email, string purpose, string? userId, CancellationToken ct, Guid? propertyId = null)
    {
        var normalized = Normalize(email);
        var code = AuthCrypto.NewNumericCode();
        db.EmailVerifications.Add(new EmailVerification
        {
            Email = normalized,
            Purpose = purpose,
            UserId = userId,
            PropertyId = propertyId,
            CodeHash = AuthCrypto.Hash(code),
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(CodeExpiryMinutes)
        });
        await db.SaveChangesAsync(ct);
        await notifier.SendVerificationCodeAsync(normalized, code, ct);
        logger.LogInformation("Email verification requested for purpose {Purpose}", purpose);
    }

    // Returns an opaque proof token on success, or null (generic failure — no enumeration signal).
    public async Task<string?> ConfirmAsync(string email, string code, string purpose, CancellationToken ct) =>
        (await ConfirmRowAsync(email, code, purpose, userId: null, propertyId: null, ct))?.Proof;

    // 019-C FR-C6: confirms a code requested by this user only (email change). Returns the confirmed
    // (tracked) record, or null on any failure; the caller applies the change and marks it consumed.
    public async Task<EmailVerification?> ConfirmForUserAsync(
        string email, string code, string purpose, string userId, Guid propertyId, CancellationToken ct) =>
        (await ConfirmRowAsync(email, code, purpose, userId, propertyId, ct))?.Row;

    // The most recent pending email-change request this user made, if its code is still live.
    public Task<EmailVerification?> PendingForUserAsync(string userId, string purpose, Guid propertyId, CancellationToken ct) =>
        db.EmailVerifications
            .Where(v => v.UserId == userId && v.PropertyId == propertyId && v.Purpose == purpose && v.ConfirmedAt == null
                        && v.ExpiresAt > DateTimeOffset.UtcNow)
            .OrderByDescending(v => v.CreatedAt)
            .FirstOrDefaultAsync(ct);

    private async Task<(EmailVerification Row, string Proof)?> ConfirmRowAsync(
        string email, string code, string purpose, string? userId, Guid? propertyId, CancellationToken ct)
    {
        var normalized = Normalize(email);
        var query = db.EmailVerifications
            .Where(v => v.Email == normalized && v.Purpose == purpose && v.ConfirmedAt == null);
        if (userId is not null)
            query = query.Where(v => v.UserId == userId);
        if (propertyId is not null)
            query = query.Where(v => v.PropertyId == propertyId);
        var row = await query
            .OrderByDescending(v => v.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (row is null || !row.CodeIsActive || row.AttemptCount >= MaxAttempts)
            return null;

        if (!AuthCrypto.HashesEqual(row.CodeHash, AuthCrypto.Hash(code)))
        {
            row.AttemptCount++;
            await db.SaveChangesAsync(ct);
            return null;
        }

        var proof = AuthCrypto.NewProofToken();
        row.ConfirmedAt = DateTimeOffset.UtcNow;
        row.ProofHash = AuthCrypto.Hash(proof);
        row.ProofExpiresAt = DateTimeOffset.UtcNow.AddMinutes(ProofExpiryMinutes);
        await db.SaveChangesAsync(ct);
        return (row, proof);
    }

    // Returns the (tracked) verified record for a proof token, or null. The caller marks it consumed
    // after the dependent operation (registration / email change) succeeds.
    public async Task<EmailVerification?> ResolveProofAsync(string proofToken, string purpose, CancellationToken ct)
    {
        var proofHash = AuthCrypto.Hash(proofToken);
        var row = await db.EmailVerifications
            .FirstOrDefaultAsync(v => v.ProofHash == proofHash && v.Purpose == purpose, ct);
        return row is not null && row.ProofIsActive ? row : null;
    }

    public static string Normalize(string email) => email.Trim().ToLowerInvariant();
}
