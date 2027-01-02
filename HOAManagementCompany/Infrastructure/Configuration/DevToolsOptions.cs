using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace HOAManagementCompany.Infrastructure.Configuration;

/// <summary>
/// Configuration-driven developer tooling toggles (014-post-deploy-hardening). Bound from the
/// <c>"DevTools"</c> section. These replace host-environment-name (<c>IsDevelopment()</c>) gating that
/// silently no-ops in the deployed <c>Dev</c> environment: defaults derive from
/// <see cref="StartupOptions.IsDevLike"/> (true for local <c>Development</c> and deployed <c>Dev</c>),
/// so intended Dev debuggability is actually present in Dev, while Production stays locked down.
/// </summary>
public sealed class DevToolsOptions
{
    public const string SectionName = "DevTools";

    /// <summary>
    /// Enables the test-only e2e cleanup endpoint. (Read today via raw configuration by
    /// <c>E2ECleanupEndpoint</c>; included here so the section binds cohesively.)
    /// </summary>
    public bool E2ECleanupEnabled { get; set; }

    /// <summary>
    /// Whether to keep emailed codes and links in memory for the e2e endpoints. Never in Production or
    /// Staging, whatever config says, like the endpoints themselves (016-A FR-A6, 046 FR-012).
    /// </summary>
    public static bool KeepsEmailedCodes(IConfiguration configuration, IHostEnvironment environment) =>
        configuration.GetValue<bool>($"{SectionName}:{nameof(E2ECleanupEnabled)}")
        && !environment.IsProduction() && !environment.IsStaging();

    /// <summary>
    /// When true, the global exception handler returns full exception detail in its response body.
    /// Null means "unset" — resolved at startup. 019-C FR-C5: detail is for LOCAL development only.
    /// Every other environment — the internet-reachable deployed <c>Dev</c> host included — gets a
    /// generic message plus a correlation ID, and is forced off even when configured on; the full
    /// exception stays in the server-side logs under that correlation ID.
    /// </summary>
    public bool? ExposeExceptionDetail { get; set; }

    /// <summary>
    /// Applies environment-derived defaults after binding: <see cref="ExposeExceptionDetail"/>
    /// defaults to on only in local <c>Development</c>, and is forced off in every other environment.
    /// </summary>
    public void ApplyEnvironmentDefaults(IHostEnvironment environment)
    {
        ExposeExceptionDetail ??= environment.IsDevelopment();

        if (!environment.IsDevelopment())
            ExposeExceptionDetail = false;
    }
}
