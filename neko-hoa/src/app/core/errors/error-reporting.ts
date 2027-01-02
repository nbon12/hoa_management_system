// <!-- REPOWISE:START domain=observability -->
// Error reports to Sentry from the browser (005 FR-032). The SDK is loaded after the app starts, and only if
// this deployment has a DSN, so it costs the first page nothing. OpenTelemetry owns tracing (FR-023): Sentry
// makes no spans here, and a report of a failed request names the trace that the API continued.
// <!-- REPOWISE:END -->
import { ErrorHandler, Injectable } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { bareAddress } from './scrub-text';

export interface ErrorReportingConfig {
  /** Where reports go. Empty: nothing is loaded or sent. It is public by design, like Stripe's publishable key. */
  dsn: string;
  environment: string;
  /** The commit that was built. */
  release: string;
}

type Sentry = typeof import('./sentry');

/** A failed request, without the answer's body that the original error holds. */
export class RequestFailedError extends Error {
  override readonly name = 'RequestFailedError';

  constructor(readonly response: HttpErrorResponse) {
    super(`${response.status} from ${bareAddress(response.url ?? '')}`);
  }
}

let sentry: Promise<Sentry> | undefined;

/** Loads Sentry, if there is a DSN. Never throws and never holds up the start of the app. */
export function startErrorReporting(config: ErrorReportingConfig, load: () => Promise<Sentry> = () => import('./sentry')): void {
  if (!config.dsn.trim() || sentry) return;
  sentry = load().then(sdk => {
    sdk.init(sdk.sentryOptions(config));
    return sdk;
  });
  sentry.catch(() => console.warn('[errors] Error reporting could not be loaded.'));
}

/** Resolves once the report is handed over. An error from before Sentry was loaded waits for it. */
export async function reportError(error: unknown): Promise<void> {
  // A promise's failure arrives wrapped by zone.js.
  const cause = (error as { rejection?: unknown } | null)?.rejection ?? error;
  const failedRequest = cause instanceof HttpErrorResponse;
  if (failedRequest && cause.status === 0) return;   // Offline, or the page was left. Nothing of ours failed.
  try {
    (await sentry)?.captureException(failedRequest ? new RequestFailedError(cause) : cause);
  } catch { /* A report that fails must not become an error of its own. */ }
}

/** Test hook. */
export function resetErrorReportingForTesting(): void {
  sentry = undefined;
}

/** Angular's handler, which logs, and a report. */
@Injectable()
export class ReportingErrorHandler extends ErrorHandler {
  override handleError(error: unknown): void {
    super.handleError(error);
    void reportError(error);
  }
}
