import { RELEASE, SENTRY_DSN } from './build-id';

export const environment = {
  production: false,
  apiBaseUrl: '/api/v1',
  // Same-origin via nginx — no cross-origin propagation needed.
  telemetryUrl: '/api/v1/telemetry',
  propagateTraceHeaderCorsUrls: [],
  stripePublishableKey: 'pk_test_51TfQKLAYiK3ygWP9zjAAjTHV50P2tM2R2AmUKEKucawE6kb0Zap9hTkmGI8ld4hiqnR763SLNrsha6V9gqj2jdop00udeBIkP9',
  sentry: { dsn: SENTRY_DSN, environment: 'docker', release: RELEASE },
};
