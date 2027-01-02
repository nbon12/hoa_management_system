// <!-- REPOWISE:START domain=configuration -->
// Boot-time guard for required frontend runtime configuration (008-config-validation,
// FR-017/FR-018). In production builds a missing API base URL or Stripe publishable key must
// fail loudly at startup rather than surfacing later in the browser (e.g. mid-checkout).
// <!-- REPOWISE:END -->

/** The subset of environment values the app requires to function at startup. */
export interface RuntimeConfig {
  production: boolean;
  apiBaseUrl: string;
  stripePublishableKey: string;
  /** 005 FR-032. No DSN turns error reports off, so that isn't an error. */
  sentry: { dsn: string; environment: string; release: string };
}

/**
 * Returns the names of required configuration values that are missing, blank or malformed. Enforced only
 * for production builds (FR-018) — development relies on local defaults and is never blocked.
 */
export function findMissingRequiredConfig(config: RuntimeConfig): string[] {
  if (!config.production) {
    return [];
  }

  const isBlank = (value: unknown) => typeof value !== 'string' || value.trim().length === 0;
  const required = ['apiBaseUrl', 'stripePublishableKey'] as const;
  const missing: string[] = required.filter((key) => isBlank(config[key]));

  const { dsn, environment, release } = config.sentry;
  if (!isBlank(dsn)) {
    // https://<public key>@<host>/<project>
    if (!/^https:\/\/\w+@[\w.-]+\/\d+$/.test(dsn)) missing.push('sentry.dsn');
    if (isBlank(environment)) missing.push('sentry.environment');
    if (isBlank(release)) missing.push('sentry.release');
  }
  return missing;
}
