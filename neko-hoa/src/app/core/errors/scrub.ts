import type { Breadcrumb, ErrorEvent } from '@sentry/angular';
import { bareAddress, scrubText } from './scrub-text';

/**
 * Keeps which page was opened and which request was made. Clicks and console output go: the first name the
 * element by its label, and that can be a person ("Remove Dana Payer"); the second can be anything.
 */
export function scrubBreadcrumb(crumb: Breadcrumb): Breadcrumb | null {
  const { type, category, level, timestamp, data } = crumb;
  if (category === 'navigation') {
    return { type, category, level, timestamp, data: { from: bareAddress(`${data?.['from']}`), to: bareAddress(`${data?.['to']}`) } };
  }
  if (category === 'xhr' || category === 'fetch') {
    return {
      type, category, level, timestamp,
      data: { method: data?.['method'], url: bareAddress(`${data?.['url']}`), status_code: data?.['status_code'] },
    };
  }
  return null;
}

/** The report that is sent: only the parts named here, so a part the SDK adds later stays out. */
export function scrubEvent(event: ErrorEvent): ErrorEvent {
  const { trace, browser, os, device } = event.contexts ?? {};
  return {
    type: event.type,
    event_id: event.event_id,
    timestamp: event.timestamp,
    platform: event.platform,
    level: event.level,
    environment: event.environment,
    release: event.release,
    sdk: event.sdk,
    fingerprint: event.fingerprint,
    contexts: { ...(trace && { trace }), ...(browser && { browser }), ...(os && { os }), ...(device && { device }) },
    message: event.message === undefined ? undefined : scrubText(event.message),
    transaction: event.transaction === undefined ? undefined : bareAddress(event.transaction),
    request: event.request?.url ? { url: bareAddress(event.request.url) } : undefined,
    breadcrumbs: event.breadcrumbs,   // Scrubbed one by one as they were made.
    exception: event.exception && {
      values: event.exception.values?.map(({ type, value, mechanism, stacktrace }) => ({
        type,
        value: value === undefined ? undefined : scrubText(value),
        mechanism: mechanism && { type: mechanism.type, handled: mechanism.handled },
        stacktrace: stacktrace && {
          frames: stacktrace.frames?.map(({ filename, function: name, lineno, colno, in_app }) => ({
            filename: filename === undefined ? undefined : bareAddress(filename), function: name, lineno, colno, in_app,
          })),
        },
      })),
    },
  };
}
