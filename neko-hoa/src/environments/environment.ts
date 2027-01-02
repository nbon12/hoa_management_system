import { RELEASE, SENTRY_DSN } from './build-id';

export const environment = {
  production: true,
  apiBaseUrl: 'https://api.nekohoa.com/api/v1',
  telemetryUrl: 'https://api.nekohoa.com/api/v1/telemetry',
  propagateTraceHeaderCorsUrls: ['https://api.nekohoa.com'],
  // Set at deploy time (pk_live_... in production).
  stripePublishableKey: '',
  sentry: { dsn: SENTRY_DSN, environment: 'production', release: RELEASE },
};
