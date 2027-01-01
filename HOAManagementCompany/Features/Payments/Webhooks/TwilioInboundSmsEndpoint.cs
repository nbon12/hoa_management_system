using FastEndpoints;
using HOAManagementCompany.Features.Payments.Alerts;
using Microsoft.Extensions.Options;
using Twilio.Security;

namespace HOAManagementCompany.Features.Payments.Webhooks;

/// <summary>
/// POST /payments/webhooks/twilio/sms — replies to our alert texts (FR-031). A STOP turns SMS alerts off
/// and records the opt-out; anything else is acknowledged and ignored. Twilio itself answers the sender.
/// Anonymous: authenticity comes from Twilio's signature. Answers 404 until
/// <see cref="TwilioOptions.InboundSmsEnabled"/>.
/// </summary>
public class TwilioInboundSmsEndpoint(
    IOptions<TwilioOptions> options, SmsOptOutService optOuts) : EndpointWithoutRequest
{
    public override void Configure()
    {
        Post("/payments/webhooks/twilio/sms");
        AllowAnonymous();
        // As for the Stripe webhook: a signature-authenticated system path, never in the shared limiter.
        Description(x => x.WithName("TwilioInboundSms").WithTags("Payments").DisableRateLimiting());
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var twilio = options.Value;
        if (!twilio.InboundSmsEnabled) { await SendNotFoundAsync(ct); return; }

        var form = HttpContext.Request.HasFormContentType
            ? (await HttpContext.Request.ReadFormAsync(ct)).ToDictionary(f => f.Key, f => f.Value.ToString())
            : [];
        var signature = HttpContext.Request.Headers["X-Twilio-Signature"].FirstOrDefault();
        if (string.IsNullOrEmpty(signature)   // The validator throws on an empty one.
            || !new RequestValidator(twilio.AuthToken).Validate(twilio.InboundSmsUrl, form, signature))
        {
            await SendForbiddenAsync(ct);
            return;
        }

        if (SmsOptOutService.IsStop(form.GetValueOrDefault("Body")) && form.TryGetValue("From", out var phone))
        {
            var count = await optOuts.OptOutAsync(phone, $"Replied {form["Body"].Trim()} to a text from NekoHOA.", ct);
            Logger.LogInformation("audit payments.alerts.sms-stop opted out {Count} owner(s)", count);
        }
        await SendStringAsync("<Response/>", contentType: "text/xml", cancellation: ct);   // No reply of our own.
    }
}
