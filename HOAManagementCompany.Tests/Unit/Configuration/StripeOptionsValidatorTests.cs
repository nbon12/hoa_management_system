using HOAManagementCompany.Features.Payments;
using HOAManagementCompany.Infrastructure.Configuration;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Configuration;

public class StripeOptionsValidatorTests
{
    private static readonly StripeOptionsValidator Validator = new();

    private static StripeOptions Valid() => new()
    {
        SecretKey = "sk_test_placeholder",
        PublishableKey = "pk_test_placeholder",
        WebhookSigningSecret = "whsec_placeholder",
        WebhookToleranceSeconds = 300,
    };

    [Fact]
    public void DefaultValidConfig_Passes() => Assert.True(Validator.Validate(Valid()).IsValid);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingSecretKey_Fails(string value)
    {
        var o = Valid();
        o.SecretKey = value;
        Assert.False(Validator.Validate(o).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingPublishableKey_Fails(string value)
    {
        var o = Valid();
        o.PublishableKey = value;
        Assert.False(Validator.Validate(o).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingWebhookSigningSecret_Fails(string value)
    {
        var o = Valid();
        o.WebhookSigningSecret = value;
        Assert.False(Validator.Validate(o).IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositiveWebhookTolerance_Fails(long seconds)
    {
        var o = Valid();
        o.WebhookToleranceSeconds = seconds;
        Assert.False(Validator.Validate(o).IsValid);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(300)]
    public void PositiveWebhookTolerance_Passes(long seconds)
    {
        var o = Valid();
        o.WebhookToleranceSeconds = seconds;
        Assert.True(Validator.Validate(o).IsValid);
    }

    // ── 046 US3-AS5: live keys only in Production, and never next to a test key ──────────────

    private static StripeOptions With(string secret, string publishable, bool liveKeysAllowed)
    {
        var o = Valid();
        (o.SecretKey, o.PublishableKey, o.LiveKeysAllowed) = (secret, publishable, liveKeysAllowed);
        return o;
    }

    [Theory]
    [InlineData("sk_live_abc", "pk_live_def", "Stripe:SecretKey is a live key")]
    [InlineData("rk_live_abc", "pk_live_def", "Stripe:SecretKey is a live key")]
    [InlineData("sk_test_abc", "pk_live_def", "Stripe:PublishableKey is a live key")]
    public void ALiveKeyOutsideProduction_Fails_WithoutShowingIt(string secret, string publishable, string expected)
    {
        var result = Validator.Validate(With(secret, publishable, liveKeysAllowed: false));

        Assert.Contains(result.Errors, e => e.ErrorMessage.StartsWith(expected, StringComparison.Ordinal));
        Assert.DoesNotContain(result.Errors, e => e.ErrorMessage.Contains("abc") || e.ErrorMessage.Contains("def"));
    }

    [Theory]
    [InlineData("sk_live_abc", "pk_test_def")]
    [InlineData("sk_test_abc", "pk_live_def")]
    public void KeysOfDifferentModes_Fail(string secret, string publishable)
    {
        var result = Validator.Validate(With(secret, publishable, liveKeysAllowed: true));

        Assert.Equal("Stripe:SecretKey and Stripe:PublishableKey must both be live keys or both be test keys.",
            Assert.Single(result.Errors).ErrorMessage);
    }

    [Theory]
    [InlineData("sk_live_abc", "pk_live_def")]
    [InlineData("rk_live_abc", "pk_live_def")]
    [InlineData("sk_test_abc", "pk_test_def")]
    public void Production_TakesAPairOfEitherMode(string secret, string publishable) =>
        Assert.True(Validator.Validate(With(secret, publishable, liveKeysAllowed: true)).IsValid);
}
