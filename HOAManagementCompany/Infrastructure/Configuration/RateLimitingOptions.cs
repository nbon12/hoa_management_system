// <!-- REPOWISE:START domain=rate-limiting -->
// Strongly-typed rate-limit configuration bound from the "RateLimiting" section. Drives the
// per-client `auth` (by resolved client IP) and `payments` (by authenticated user) fixed-window
// limiters in Program.cs, plus the shared `"unknown"` fallback bucket. Thresholds are env-tunable
// without code changes (014 FR-004); the trusted-edge settings let the app trust the Cloudflare
// `CF-Connecting-IP` header only on requests that carry the edge-injected shared secret (FR-002).
// <!-- REPOWISE:END -->

namespace HOAManagementCompany.Infrastructure.Configuration;

/// <summary>
/// Per-client rate-limit thresholds and trusted-edge identity resolution settings (014-post-deploy-hardening).
/// Bound from the <c>"RateLimiting"</c> configuration section and validated at startup.
/// </summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Per-client-IP permit count per minute for the <c>auth</c> policy (login + refresh).</summary>
    public int AuthPermitsPerMinute { get; set; } = 20;

    /// <summary>Per-authenticated-user permit count per minute for the <c>payments</c> policy.</summary>
    public int PaymentsPermitsPerMinute { get; set; } = 20;

    /// <summary>Per-user permits per minute for board write endpoints (027 votes, info requests, outcomes, settings).</summary>
    public int BoardWritesPermitsPerMinute { get; set; } = 30;

    /// <summary>Per-user permits per minute for resident architectural-request writes (029: drafts, uploads, submit, reply, withdraw, revise).</summary>
    public int ResidentWritesPermitsPerMinute { get; set; } = 30;

    /// <summary>Per-user permits per minute for document search and document links (033).</summary>
    public int DocumentReadsPermitsPerMinute { get; set; } = 60;

    /// <summary>033: steps an open Documents page asks for while it converts what is waiting.</summary>
    public int ConversionStepsPermitsPerMinute { get; set; } = 60;

    /// <summary>MCP requests per person per minute (034). One question takes several calls.</summary>
    public int McpPermitsPerMinute { get; set; } = 120;

    /// <summary>OAuth client registrations per client address per minute (034).</summary>
    public int OAuthPermitsPerMinute { get; set; } = 300;

    /// <summary>Permit count per minute for the shared <c>"unknown"</c> partition (un-attributable requests).</summary>
    public int UnknownPermitsPerMinute { get; set; } = 30;

    /// <summary>
    /// Per-client permits per minute for the global default limiter (019-C FR-C4), which covers every
    /// endpoint without a named policy. Keyed by signed-in user, else trusted-edge client IP, else
    /// the shared "unknown" bucket.
    /// </summary>
    public int GlobalPermitsPerMinute { get; set; } = 600;

    /// <summary>Trusted-edge verification used to safely resolve the real client IP.</summary>
    public TrustedEdgeOptions TrustedEdge { get; set; } = new();
}

/// <summary>
/// Identifies the trusted Cloudflare edge. When a request carries <see cref="SecretHeaderName"/>
/// equal to <see cref="SecretHeaderValue"/> (injected by a Cloudflare Transform Rule at the edge),
/// the <c>CF-Connecting-IP</c> header is trusted as the true client IP. Otherwise the request is
/// treated as un-attributable. Both values are unset for local <c>Development</c>/<c>Test</c>, where
/// no edge exists; the secret is supplied from a managed secret store in deployed environments and
/// is never committed.
/// </summary>
public sealed class TrustedEdgeOptions
{
    /// <summary>Header name the edge injects to prove the request transited Cloudflare (e.g. <c>X-Edge-Auth</c>).</summary>
    public string? SecretHeaderName { get; set; }

    /// <summary>Expected secret value for <see cref="SecretHeaderName"/>; sourced from secret config.</summary>
    public string? SecretHeaderValue { get; set; }

    /// <summary>True when both the header name and value are configured.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(SecretHeaderName) && !string.IsNullOrWhiteSpace(SecretHeaderValue);
}
