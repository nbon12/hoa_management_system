import { APP_INITIALIZER, ApplicationConfig, ErrorHandler, provideZoneChangeDetection } from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideNgxStripe } from 'ngx-stripe';
import { routes } from './app.routes';
import { ReportingErrorHandler } from './core/errors/error-reporting';
import { authInterceptor } from './core/interceptors/auth.interceptor';
import { initObservability } from './core/observability/otel.bootstrap';
import { SessionRefreshService, sessionRefreshInitializer } from './core/services/session-refresh';
import { TokenService } from './core/services/token.service';
import { environment } from '../environments/environment';

export const appConfig: ApplicationConfig = {
  providers: [
    // Angular 21 bootstraps zoneless by default; this app still relies on zone.js-driven change
    // detection (zone.js polyfill + OTel ZoneContextManager), so opt back in explicitly.
    provideZoneChangeDetection(),
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withInterceptors([authInterceptor])),
    { provide: ErrorHandler, useClass: ReportingErrorHandler },   // 005 FR-032
    // Stripe.js loader. The publishable key (pk_…) is browser-safe and supplied per environment
    // (set at deploy time for prod); components obtain a Stripe instance via injectStripe(key).
    provideNgxStripe(),
    // Initialize OpenTelemetry during startup. The factory is synchronous and guarded,
    // so it can never throw or block app bootstrap (FR-030).
    {
      provide: APP_INITIALIZER,
      multi: true,
      useFactory: () => () => {
        initObservability({
          telemetryUrl: environment.telemetryUrl,
          propagateTraceHeaderCorsUrls: environment.propagateTraceHeaderCorsUrls,
        });
      },
    },
    // 020-D FR-D1 (research D-R2): hint-gated silent refresh — returning users re-hydrate the
    // session from the HttpOnly cookie before protected routes render; anonymous visits skip
    // the call entirely.
    {
      provide: APP_INITIALIZER,
      multi: true,
      useFactory: sessionRefreshInitializer,
      deps: [TokenService, SessionRefreshService],
    },
  ],
};
