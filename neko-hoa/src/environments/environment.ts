import { RELEASE, SENTRY_DSN, STRIPE_PUBLISHABLE_KEY } from './build-id';

export const environment = {
  production: true,
  apiBaseUrl: 'https://api.nekohoa.com/api/v1',
  telemetryUrl: 'https://api.nekohoa.com/api/v1/telemetry',
  propagateTraceHeaderCorsUrls: ['https://api.nekohoa.com'],
  // From the environment of `npm run build:production` (scripts/generate-build-id.mjs).
  stripePublishableKey: STRIPE_PUBLISHABLE_KEY,
  sentry: { dsn: SENTRY_DSN, environment: 'production', release: RELEASE },
};
