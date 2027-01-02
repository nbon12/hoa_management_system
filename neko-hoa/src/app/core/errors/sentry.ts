// Everything that needs the SDK, in a file of its own that is loaded after the app starts. It names what it
// uses, so that the rest of the SDK, such as session replay, stays out of the bundle.
import { breadcrumbsIntegration, type BrowserOptions, type ExhaustiveDataCollection } from '@sentry/angular';
import { traceOfRequest } from '../observability/otel.bootstrap';
import { RequestFailedError, type ErrorReportingConfig } from './error-reporting';
import { scrubBreadcrumb, scrubEvent } from './scrub';

export { captureException, init } from '@sentry/angular';

/** The SDK's other integrations watch the console and sessions, or wrap what zone.js already wraps. */
const INTEGRATIONS = ['EventFilters', 'InboundFilters', 'FunctionToString', 'GlobalHandlers', 'LinkedErrors', 'Dedupe', 'HttpContext'];

// Everything here is on unless it is turned off. The type makes the build fail when the SDK adds a category.
const COLLECT_NOTHING = {
  userInfo: false, cookies: false, httpHeaders: { request: false, response: false }, httpBodies: [], urlQueryParams: false,
  graphQL: { document: false, variables: false }, genAI: { inputs: false, outputs: false }, mcp: { inputs: false, outputs: false },
  databaseQueryData: false, queues: false, hostName: false, stackFrameVariables: false, frameContextLines: 0,
} satisfies ExhaustiveDataCollection;

export function sentryOptions(config: ErrorReportingConfig): BrowserOptions {
  return {
    dsn: config.dsn,
    environment: config.environment,
    release: config.release,
    dataCollection: COLLECT_NOTHING,
    sendClientReports: false,
    integrations: defaults => [
      ...defaults.filter(integration => INTEGRATIONS.includes(integration.name)),
      // Without clicks: watching them starts a timer of a second for each one, and Angular waits for it.
      breadcrumbsIntegration({ dom: false }),
    ],
    beforeBreadcrumb: scrubBreadcrumb,
    beforeSend: (event, hint) => {
      const error = hint.originalException;
      const trace = error instanceof RequestFailedError ? traceOfRequest(error.response.url ?? '') : undefined;
      return scrubEvent({
        ...event,
        ...(error instanceof RequestFailedError && { fingerprint: error.fingerprint }),
        ...(trace && { contexts: { ...event.contexts, trace: { trace_id: trace.traceId, span_id: trace.spanId } } }),
      });
    },
  };
}
