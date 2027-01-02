namespace HOAManagementCompany.Features.Payments;

/// <summary>
/// Strongly-typed configuration for the payments feature (006-stripe-payments).
/// Bound from the <c>Stripe</c>, <c>Payments</c>, <c>Jobs</c>, <c>Twilio</c>, and
/// <c>Ses</c> config sections. Secrets live in appsettings.Secrets.json (local) or
/// environment variables (deployed); appsettings.json carries only non-secret defaults.
/// </summary>
public sealed class StripeOptions
{
    public const string SectionName = "Stripe";

    /// <summary>Restricted API key (rk_…) preferred over a secret key (sk_…). Server-only.</summary>
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>Publishable key (pk_…) — safe to expose to the browser.</summary>
    public string PublishableKey { get; set; } = string.Empty;

    /// <summary>Signing secret (whsec_…) for verifying webhook payloads.</summary>
    public string WebhookSigningSecret { get; set; } = string.Empty;

    /// <summary>Allowed clock skew (seconds) for webhook timestamp/replay tolerance (FR-030).</summary>
    public long WebhookToleranceSeconds { get; set; } = 300;

    /// <summary>
    /// 046 FR-014: live keys move real money, so only Production may have them. Resolved from the host
    /// environment at startup, over anything that configuration says.
    /// </summary>
    public bool LiveKeysAllowed { get; set; }

    public void ApplyEnvironment(IHostEnvironment environment) => LiveKeysAllowed = environment.IsProduction();
}

/// <summary>Per-deployment payment policy defaults seeded into <c>HoaPaymentConfig</c> (FR-004b).</summary>
public sealed class PaymentsOptions
{
    public const string SectionName = "Payments";

    /// <summary>NACHA variable-amount notice lead time before a draft (FR-011c).</summary>
    public int VariableNoticeLeadDays { get; set; } = 10;

    /// <summary>Hours after which a still-Pending ACH transaction is swept by reconcile (FR-033).</summary>
    public int ReconcilePendingAchAfterHours { get; set; } = 96;

    public FeeOptions DefaultFee { get; set; } = new();
    public NsfOptions Nsf { get; set; } = new();

    public sealed class FeeOptions
    {
        /// <summary>"Flat" or "Percentage".</summary>
        public string CardFeeType { get; set; } = "Percentage";

        /// <summary>Flat amount (e.g. 1.95) or rate (e.g. 0.03).</summary>
        public decimal CardFeeValue { get; set; }

        /// <summary>"AllCards" or "CreditOnly". Percentage requires CreditOnly.</summary>
        public string CardScope { get; set; } = "CreditOnly";

        public decimal AchFeeValue { get; set; }

        public bool SurchargingEnabled { get; set; }
    }

    public sealed class NsfOptions
    {
        public bool Enabled { get; set; }
        public decimal Amount { get; set; }
    }
}

/// <summary>Auth for Cloud Scheduler-triggered internal job endpoints (run-drafts, reconcile).</summary>
public sealed class JobsOptions
{
    public const string SectionName = "Jobs";

    /// <summary>Shared secret expected in the <c>X-Scheduler-Secret</c> header (OIDC is the alt path).</summary>
    public string SchedulerSharedSecret { get; set; } = string.Empty;
}

/// <summary>Twilio SMS credentials (US3 alerts). Alerts are disabled when unset.</summary>
public sealed class TwilioOptions
{
    public const string SectionName = "Twilio";

    public string AccountSid { get; set; } = string.Empty;
    public string ApiKeySid { get; set; } = string.Empty;
    public string ApiKeySecret { get; set; } = string.Empty;
    public string FromNumber { get; set; } = string.Empty;

    /// <summary>
    /// Test-credential Auth Token (Stage 2 sandbox, 007). When set and <see cref="ApiKeySid"/> is
    /// empty, the adapter authenticates with <c>Init(AccountSid, AuthToken)</c> basic auth so Twilio
    /// honors magic numbers (test mode). In production API-key auth is used for sending, and this token
    /// is set only to verify inbound replies (<see cref="InboundSmsUrl"/>).
    /// </summary>
    public string AuthToken { get; set; } = string.Empty;

    /// <summary>
    /// The public URL Twilio posts replies to, exactly as entered in the Twilio console: it is part of
    /// what Twilio signs. Inbound SMS is off until this and <see cref="AuthToken"/> are both set.
    /// </summary>
    public string InboundSmsUrl { get; set; } = string.Empty;

    public bool InboundSmsEnabled =>
        !string.IsNullOrWhiteSpace(InboundSmsUrl) && !string.IsNullOrWhiteSpace(AuthToken);

    /// <summary>
    /// Whether the auth the adapter would send with is complete. Production uses API-key auth
    /// (<see cref="ApiKeySid"/> + <see cref="ApiKeySecret"/>). The Stage 2 sandbox, with no API key, uses
    /// basic auth (<see cref="AuthToken"/>). A token that is there for inbound replies doesn't make up for a
    /// missing API-key secret.
    /// </summary>
    public bool HasSendingAuth =>
        !string.IsNullOrWhiteSpace(string.IsNullOrWhiteSpace(ApiKeySid) ? AuthToken : ApiKeySecret);

    /// <summary>Configured when an account + from-number plus a usable auth pair are present.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(AccountSid)
        && !string.IsNullOrWhiteSpace(FromNumber)
        && HasSendingAuth;
}

/// <summary>
/// Amazon SES (SESv2) email settings for alerts, receipts, and auth codes (026). Disabled when
/// <see cref="Region"/> and <see cref="FromEmail"/> are unset.
/// </summary>
public sealed class SesOptions
{
    public const string SectionName = "Ses";

    /// <summary>AWS region system name the sender identity is verified in, e.g. <c>us-east-1</c>.</summary>
    public string Region { get; set; } = string.Empty;

    /// <summary>Verified sender address, e.g. <c>no-reply@mail.nekohoa.com</c>.</summary>
    public string FromEmail { get; set; } = string.Empty;

    public string FromName { get; set; } = "NekoHOA";

    /// <summary>
    /// Optional static IAM access key ID (send-only user). Must be paired with
    /// <see cref="SecretAccessKey"/>; when both are blank the AWS default credential chain is used.
    /// </summary>
    public string AccessKeyId { get; set; } = string.Empty;

    /// <summary>Optional static IAM secret access key. Server-only; never logged.</summary>
    public string SecretAccessKey { get; set; } = string.Empty;

    /// <summary>
    /// When true, the adapter refuses any recipient outside the SES mailbox simulator domain
    /// (<c>simulator.amazonses.com</c>) before making a network call (Stage 2 sandbox, 026 FR-005).
    /// SES credentials have no test/live distinction, so this flag is the sole no-deliver guardrail —
    /// it is <b>false</b> in production. The Stage 2 harness refuses to send unless this is true.
    /// </summary>
    public bool SimulatorOnly { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Region) && !string.IsNullOrWhiteSpace(FromEmail);
}
