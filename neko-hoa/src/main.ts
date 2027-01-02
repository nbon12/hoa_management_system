import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { AppComponent } from './app/app.component';
import { environment } from './environments/environment';
import { reportError, reportMissingConfig, startErrorReporting } from './app/core/errors/error-reporting';
import { findMissingRequiredConfig } from './app/core/config/runtime-config.validator';
import { renderConfigError } from './app/core/config/config-error.render';

// Boot-time configuration guard (008-config-validation, FR-017). In production builds, a missing
// required value (API base URL, Stripe publishable key) halts bootstrap and renders a full-page
// error instead of failing later in the browser. Non-production builds are never blocked.
const missingConfig = findMissingRequiredConfig(environment);
if (missingConfig.length > 0) {
  renderConfigError(missingConfig);
  void reportMissingConfig(environment.sentry, missingConfig);
} else {
  const started = bootstrapApplication(AppComponent, appConfig);
  startErrorReporting(environment.sentry, started);
  started.catch((err) => {
    console.error(err);
    void reportError(err);
  });
}
