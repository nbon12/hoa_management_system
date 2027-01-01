using System.Security.Claims;
using System.Text.Json;
using FastEndpoints;
using FluentValidation;
using HOAManagementCompany.Features.Auth.Models;
using HOAManagementCompany.Features.Board;
using HOAManagementCompany.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace HOAManagementCompany.Features.Auth;

// 042 (contracts/account-recovery.md). Under /account and not /auth, because the app renews an
// expired session for every route except those under /auth.

public sealed record PasswordLinkRequest(string Email);

public sealed record PasswordLinkResponse(string Status);

public sealed record PasswordLinkCheckRequest(string Token);

public sealed record PasswordLinkCheckResponse(string Email);

public sealed record PasswordResetRequest(string Token, string NewPassword);

public sealed record PasswordChangeRequest(string CurrentPassword, string NewPassword);

/// <summary>POST /account/password-reset/request — the same answer, after the same time, for every address.</summary>
public class PasswordLinkRequestEndpoint(PasswordService passwords) : Endpoint<PasswordLinkRequest, PasswordLinkResponse>
{
    private static readonly TimeSpan AnswerAfter = TimeSpan.FromSeconds(1);

    public override void Configure()
    {
        Post("/account/password-reset/request");
        AllowAnonymous();
        Description(x => x.WithName("PasswordLinkRequest").WithTags("Auth").RequireRateLimiting("auth"));
    }

    public override async Task HandleAsync(PasswordLinkRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        // FR-002: the person is answered at a fixed time, even while the email is still being sent, so
        // the time says nothing about the account. The request itself ends when the work is done.
        var work = passwords.RequestLinkAsync(req.Email);
        try
        {
            await Task.Delay(AnswerAfter, ct);
            // With its length declared, the answer is whole as soon as it is written.
            var answer = JsonSerializer.SerializeToUtf8Bytes(new PasswordLinkResponse("if_eligible_a_link_was_sent"), JsonSerializerOptions.Web);
            HttpContext.MarkResponseStart();
            HttpContext.Response.StatusCode = StatusCodes.Status202Accepted;
            HttpContext.Response.ContentType = "application/json";
            HttpContext.Response.ContentLength = answer.Length;
            await HttpContext.Response.Body.WriteAsync(answer, ct);
            await HttpContext.Response.CompleteAsync();
        }
        finally
        {
            await work;
        }
    }
}

/// <summary>POST /account/password-reset/check — whose password a working link changes.</summary>
public class PasswordLinkCheckEndpoint(PasswordService passwords) : Endpoint<PasswordLinkCheckRequest, PasswordLinkCheckResponse>
{
    public override void Configure()
    {
        Post("/account/password-reset/check");
        AllowAnonymous();
        Description(x => x.WithName("PasswordLinkCheck").WithTags("Auth").RequireRateLimiting("auth"));
    }

    public override async Task HandleAsync(PasswordLinkCheckRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        await SendOkAsync(new PasswordLinkCheckResponse(await passwords.CheckLinkAsync(req.Token, ct)), ct);
    }
}

/// <summary>POST /account/password-reset — sets the password with a link, and signs in nobody.</summary>
public class PasswordResetEndpoint(PasswordService passwords, IOptions<RefreshCookieOptions> cookieOptions) : Endpoint<PasswordResetRequest>
{
    public override void Configure()
    {
        Post("/account/password-reset");
        AllowAnonymous();
        Description(x => x.WithName("PasswordReset").WithTags("Auth").RequireRateLimiting("auth"));
    }

    public override async Task HandleAsync(PasswordResetRequest req, CancellationToken ct)
    {
        await passwords.ResetAsync(req.Token, req.NewPassword, ct);
        RefreshCookie.Clear(HttpContext, cookieOptions.Value);
        await SendNoContentAsync(ct);
    }
}

/// <summary>POST /account/password — changes the caller's password and keeps this browser signed in.</summary>
public class PasswordChangeEndpoint(PasswordService passwords, IOptions<RefreshCookieOptions> cookieOptions, IConfiguration config)
    : Endpoint<PasswordChangeRequest, AuthResponse>
{
    public override void Configure()
    {
        Post("/account/password");
        Description(x => x.WithName("PasswordChange").WithTags("Auth").RequireRateLimiting("auth"));
    }

    public override async Task HandleAsync(PasswordChangeRequest req, CancellationToken ct)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")!.Value;
        var home = Guid.TryParse(User.FindFirst("propertyId")?.Value, out var id) ? id : (Guid?)null;
        var result = await passwords.ChangeAsync(userId, home, req.CurrentPassword, req.NewPassword, ct);
        RefreshCookie.Append(HttpContext, result.RefreshToken, cookieOptions.Value, config.GetValue("Jwt:RefreshTokenExpiryDays", 30));
        await SendOkAsync(result.Response, ct);
    }
}

public class PasswordLinkRequestValidator : Validator<PasswordLinkRequest>
{
    public PasswordLinkRequestValidator() =>
        RuleFor(x => x.Email).NotEmpty().MaximumLength(256).EmailAddress().OverridePropertyName("email");
}

public class PasswordLinkCheckValidator : Validator<PasswordLinkCheckRequest>
{
    public PasswordLinkCheckValidator() => RuleFor(x => x.Token).NotEmpty().MaximumLength(100).OverridePropertyName("token");
}

// Identity checks the password rules on save, and names each broken one.
public class PasswordResetValidator : Validator<PasswordResetRequest>
{
    public PasswordResetValidator()
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(100).OverridePropertyName("token");
        RuleFor(x => x.NewPassword).NotEmpty().MaximumLength(200).OverridePropertyName("newPassword");
    }
}

public class PasswordChangeValidator : Validator<PasswordChangeRequest>
{
    public PasswordChangeValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(200).OverridePropertyName("currentPassword");
        RuleFor(x => x.NewPassword).NotEmpty().MaximumLength(200).OverridePropertyName("newPassword");
    }
}
