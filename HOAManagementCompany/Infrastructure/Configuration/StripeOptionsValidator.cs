using FluentValidation;
using HOAManagementCompany.Features.Payments;

namespace HOAManagementCompany.Infrastructure.Configuration;

/// <summary>
/// Validates <see cref="StripeOptions"/> at startup. Stripe credentials are required in every
/// environment (presence, not authenticity — a placeholder satisfies the check; 008 FR-004). Live keys are
/// for Production only, and never together with a test key (046 FR-014). Messages never show a key.
/// </summary>
public sealed class StripeOptionsValidator : AbstractValidator<StripeOptions>
{
    public StripeOptionsValidator()
    {
        RuleFor(x => x.SecretKey).NotEmpty()
            .WithMessage("Stripe:SecretKey is required.");
        RuleFor(x => x.PublishableKey).NotEmpty()
            .WithMessage("Stripe:PublishableKey is required.");
        RuleFor(x => x.WebhookSigningSecret).NotEmpty()
            .WithMessage("Stripe:WebhookSigningSecret is required.");
        RuleFor(x => x.WebhookToleranceSeconds).GreaterThan(0L)
            .WithMessage("Stripe:WebhookToleranceSeconds must be greater than 0.");

        RuleFor(x => x.SecretKey)
            .Must((o, key) => o.LiveKeysAllowed || Mode(key) != "live")
            .WithMessage("Stripe:SecretKey is a live key, which only Production may use.");
        RuleFor(x => x.PublishableKey)
            .Must((o, key) => o.LiveKeysAllowed || Mode(key) != "live")
            .WithMessage("Stripe:PublishableKey is a live key, which only Production may use.");
        RuleFor(x => x.PublishableKey)
            .Must((o, key) => Mode(key) is not { } mode || Mode(o.SecretKey) is not { } secretMode || mode == secretMode)
            .WithMessage("Stripe:SecretKey and Stripe:PublishableKey must both be live keys or both be test keys.");
    }

    /// <summary>"live" or "test" from a key's second part (sk_live_…), or null if it isn't shaped like a key.</summary>
    private static string? Mode(string? key) =>
        key?.Split('_') is [_, "live" or "test", ..] parts ? parts[1] : null;
}
