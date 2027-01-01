using System.Net;
using HOAManagementCompany.Infrastructure.Payments;
using Stripe;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Payments;

/// <summary>Only an answer about this resident may end their draft; anything of ours must be retried (US2 scenario 10).</summary>
public class StripeRefusalsTests
{
    private static StripeException Error(HttpStatusCode status, string? type, string? code, string? param, string message = "No.") =>
        new(status, new StripeError { Type = type, Code = code, Param = param, Message = message }, message);

    [Theory]
    [InlineData(402, "card_error", "card_declined", null, true, false)]
    [InlineData(400, "invalid_request_error", "amount_too_small", "amount", true, true)]
    [InlineData(400, "invalid_request_error", "resource_missing", "customer", true, true)]
    [InlineData(400, "invalid_request_error", "resource_missing", "payment_method", false, true)]   // looked up next
    [InlineData(400, "invalid_request_error", "parameter_unknown", "foo", false, true)]             // looked up next
    [InlineData(400, "idempotency_error", null, null, false, false)]
    [InlineData(401, "invalid_request_error", null, null, false, false)]
    [InlineData(403, "invalid_request_error", null, null, false, false)]
    [InlineData(429, "invalid_request_error", "rate_limit", null, false, false)]
    [InlineData(500, "api_error", null, null, false, false)]
    public void Classifies(int status, string type, string? code, string? param, bool final, bool mayBeMethod)
    {
        var error = Error((HttpStatusCode)status, type, code, param);
        Assert.Equal(final, StripeRefusals.IsFinal(error));
        Assert.Equal(mayBeMethod, StripeRefusals.MayBeTheMethod(error));
    }

    [Theory]
    [InlineData("customer")]
    [InlineData("payment_method")]
    public void AKeyForTheWrongMode_IsOurMistake(string param)
    {
        var error = Error(HttpStatusCode.BadRequest, "invalid_request_error", "resource_missing", param,
            "No such object; a similar object exists in live mode, but a test mode key was used to make this request.");
        Assert.False(StripeRefusals.IsFinal(error));
        Assert.False(StripeRefusals.MayBeTheMethod(error));
    }
}
