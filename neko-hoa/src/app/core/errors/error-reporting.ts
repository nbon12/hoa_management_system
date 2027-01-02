// <!-- REPOWISE:START domain=observability -->
// Error reports to Sentry from the browser (005 FR-032). The SDK is loaded after the app starts, and only if
// this deployment has a DSN, so it costs the first page nothing. OpenTelemetry owns tracing (FR-023): Sentry
// makes no spans here, and a report of a failed request names the trace that the API continued.
// <!-- REPOWISE:END -->
import { ErrorHandler, Injectable } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { traceOfRequest } from '../observability/otel.bootstrap';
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
  /** Looked up at once: by the time the report is sent, a newer request may have gone to the same address. */
  readonly trace = traceOfRequest(this.response.url ?? '');

  constructor(readonly response: HttpErrorResponse) {
    super(`${response.status} from ${bareAddress(response.url ?? '')}`);
  }

  /**
   * What makes two failures the same problem: the status and the endpoint, whichever record it was about. By
   * itself Sentry goes by the stack, which is the same for all of them.
   */
  get fingerprint(): string[] {
    const endpoint = bareAddress(this.response.url ?? '').replace(/[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}|\b\d+\b(?=\/|$)/gi, ':id');
    return [this.name, `${this.response.status}`, endpoint];
  }
}

let sentry: Promise<Sentry> | undefined;

/** Loads Sentry, if there is a DSN, once the app has started or failed to. Never throws. */
export function startErrorReporting(
  config: ErrorReportingConfig, appStarted: Promise<unknown>, load: () => Promise<Sentry> = () => import('./sentry'),
): void {
  if (!config.dsn.trim() || sentry) return;
  sentry = appStarted.catch(() => undefined).then(load).then(sdk => {
    sdk.init(sdk.sentryOptions(config));
    return sdk;
  });
  sentry.catch(() => console.warn('[errors] Error reporting could not be loaded.'));
}

/** Resolves once the report is handed over. An error from before Sentry was loaded waits for it. */
export async function reportError(error: unknown): Promise<void> {
  // A promise's failure arrives wrapped by zone.js.
  const cause = (error as { rejection?: unknown } | null)?.rejection ?? error;
  if (cause instanceof HttpErrorResponse && cause.status === 0) return;   // Offline, or the page was left. Nothing of ours failed.
  const report = cause instanceof HttpErrorResponse ? new RequestFailedError(cause) : cause;
  try {
    (await sentry)?.captureException(report);
  } catch { /* A report that fails must not become an error of its own. */ }
}

/** Reports that the app can't start because configuration is missing, unless that is the configuration to report with. */
export async function reportMissingConfig(config: ErrorReportingConfig, missing: string[], load?: () => Promise<Sentry>): Promise<void> {
  if (missing.some(key => key.startsWith('sentry.'))) return;
  startErrorReporting(config, Promise.resolve(), load);
  await reportError(new Error(`Missing or invalid configuration: ${missing.join(', ')}`));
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
