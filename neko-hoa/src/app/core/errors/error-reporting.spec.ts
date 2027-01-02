import { ErrorHandler } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import * as Sentry from '@sentry/angular';
import { BasicTracerProvider } from '@opentelemetry/sdk-trace-web';
import { appConfig } from '../../app.config';
import { RequestTraceProcessor, resetObservabilityForTesting } from '../observability/otel.bootstrap';
import { ReportingErrorHandler, reportError, reportMissingConfig, resetErrorReportingForTesting, startErrorReporting } from './error-reporting';
import { sentryOptions } from './sentry';

// 005 FR-032: what goes wrong in the browser is reported, without personal data.
describe('error reporting', () => {
  const config = { dsn: 'https://abc123@o1.ingest.sentry.test/42', environment: 'dev', release: 'a1b2c3d' };
  const TOKEN = 'Qm9iIG9uIGEgc2hhcmVkIGxhcHRvcC1fXy0tLS0tLS0';
  const started = Promise.resolve();
  let sent: string[];

  /** The real SDK, with a transport that keeps what would be sent. */
  const load = async () => ({
    captureException: Sentry.captureException,
    sentryOptions,
    init: (options: Parameters<typeof Sentry.init>[0]) => Sentry.init({
      ...options,
      transport: transportOptions => Sentry.createTransport(transportOptions, async request => {
        sent.push(typeof request.body === 'string' ? request.body : new TextDecoder().decode(request.body));
        return { statusCode: 200 };
      }),
    }),
  });

  /** What the browser's tracing does when a request starts. */
  const requestTo = (url: string) => new BasicTracerProvider({ spanProcessors: [new RequestTraceProcessor()] })
    .getTracer('test').startSpan('HTTP GET', { attributes: { 'http.url': url } }).spanContext();

  /** The one event that was sent. */
  async function report() {
    await Sentry.flush(1000);
    expect(sent.length).toBe(1);
    return JSON.parse(sent[0].split('\n')[2]);
  }

  beforeEach(() => {
    sent = [];
    spyOn(console, 'error');
  });

  afterEach(async () => {
    await Sentry.close(100);
    resetErrorReportingForTesting();
    resetObservabilityForTesting();
    history.replaceState(null, '', '/');
  });

  it('reports an error with the environment, the release and where it happened', async () => {
    startErrorReporting(config, started, load);
    await reportError(new TypeError('x is not a function'));

    const event = await report();
    expect(event.environment).toBe('dev');
    expect(event.release).toBe('a1b2c3d');
    expect(event.exception.values[0]).toEqual(jasmine.objectContaining({ type: 'TypeError', value: 'x is not a function' }));
    expect(event.exception.values[0].stacktrace.frames.length).toBeGreaterThan(0);
  });

  it('reports /invite#t=… without the token, in the page address and in what came before', async () => {
    startErrorReporting(config, started, load);
    await reportError(null);   // Loaded, so that it sees the navigation.
    await Sentry.flush(1000);
    sent = [];
    history.pushState(null, '', `/invite?email=dana@example.com#t=${TOKEN}`);
    console.log('Dana Payer');
    await reportError(new Error(`Cannot open /invite#t=${TOKEN} for dana@example.com`));

    const event = await report();
    expect(event.request).toEqual({ url: `${location.origin}/invite`, headers: { 'User-Agent': navigator.userAgent } });
    expect(event.breadcrumbs.map((b: Sentry.Breadcrumb) => b.category)).toEqual(['navigation']);
    expect(event.breadcrumbs[0].data.to).toBe('/invite');
    expect(event.exception.values[0].value).toBe('Cannot open /invite for [email]');
    for (const personal of [TOKEN, 'dana@example.com', 'Dana Payer']) expect(sent[0]).not.toContain(personal);
  });

  it('asks Sentry not to keep the address of the person', async () => {
    startErrorReporting(config, started, load);
    await reportError(new Error('boom'));

    const event = await report();
    expect(event.user).toBeUndefined();
    expect(event.sdk.settings.infer_ip).toBe('never');
  });

  it('reports a failed request by its status, address and trace, without the answer', async () => {
    const url = 'https://api.example.com/homes?search=dana@example.com';
    const span = requestTo(url);
    startErrorReporting(config, started, load);
    await reportError(new HttpErrorResponse({ status: 500, url, error: { fullName: 'Dana Payer' } }));

    const event = await report();
    expect(event.exception.values[0].value).toBe('500 from https://api.example.com/homes');
    expect(event.contexts.trace).toEqual({ trace_id: span.traceId, span_id: span.spanId });
    expect(sent[0]).not.toContain('Dana Payer');
    expect(sent[0]).not.toContain('dana@example.com');
  });

  it('names the trace of the request that failed, though a newer one went to the same address before the report', async () => {
    const url = 'https://api.example.com/homes';
    let start!: () => void;
    startErrorReporting(config, new Promise<void>(resolve => start = resolve), load);
    const failed = requestTo(url);
    const reported = reportError(new HttpErrorResponse({ status: 500, url }));
    requestTo(url);
    start();
    await reported;

    expect((await report()).contexts.trace.trace_id).toBe(failed.traceId);
  });

  it('tells failed requests apart by status and endpoint, not by the record', async () => {
    const fingerprintOf = async (status: number, url: string) => {
      sent = [];
      await reportError(new HttpErrorResponse({ status, url }));
      return (await report()).fingerprint;
    };
    startErrorReporting(config, started, load);

    const first = await fingerprintOf(500, 'https://api/homes/1b4e28ba-2fa1-11d2-883f-123456789012/charges?page=1');
    expect(first).toEqual(['RequestFailedError', '500', 'https://api/homes/:id/charges']);
    expect(await fingerprintOf(500, 'https://api/homes/6fa459ea-ee8a-3ca4-894e-db77e160355e/charges')).toEqual(first);
    expect(await fingerprintOf(404, 'https://api/homes/1b4e28ba-2fa1-11d2-883f-123456789012/charges')).not.toEqual(first);
  });

  it('loads Sentry only once the app has started, and then reports what went wrong before', async () => {
    let start!: () => void;
    const loaded = jasmine.createSpy('load').and.callFake(load);
    startErrorReporting(config, new Promise<void>(resolve => start = resolve), loaded);
    const reported = reportError(new Error('while starting'));
    await new Promise(resolve => setTimeout(resolve));
    expect(loaded).not.toHaveBeenCalled();

    start();
    await reported;
    expect((await report()).exception.values[0].value).toBe('while starting');
  });

  it('reports a start that failed', async () => {
    const failed = Promise.reject(new Error('no start'));
    startErrorReporting(config, failed, load);
    await failed.catch(reportError);

    expect((await report()).exception.values[0].value).toBe('no start');
  });

  it('reports missing configuration, unless Sentry’s own is wrong', async () => {
    await reportMissingConfig(config, ['sentry.dsn', 'apiBaseUrl'], load);
    await Sentry.flush(1000);
    expect(sent).toEqual([]);

    await reportMissingConfig(config, ['apiBaseUrl', 'stripePublishableKey'], load);
    expect((await report()).exception.values[0].value).toBe('Missing or invalid configuration: apiBaseUrl, stripePublishableKey');
  });

  it('reports what a promise failed with', async () => {
    startErrorReporting(config, started, load);
    await reportError(Object.assign(new Error('Uncaught (in promise)'), { rejection: new RangeError('too far') }));

    expect((await report()).exception.values[0].type).toBe('RangeError');
  });

  it('sends nothing when the device is offline', async () => {
    startErrorReporting(config, started, load);
    await reportError(new HttpErrorResponse({ status: 0, url: 'https://api.example.com/homes' }));
    await Sentry.flush(1000);

    expect(sent).toEqual([]);
  });

  it('does not watch clicks: that would keep Angular busy for a second after each one', async () => {
    startErrorReporting(config, started, load);
    await reportError(null);
    const timer = spyOn(window, 'setTimeout').and.callThrough();
    document.body.click();

    expect(timer).not.toHaveBeenCalled();
  });

  it('makes no spans and sends no trace headers of its own: OpenTelemetry does', () => {
    const options = sentryOptions(config);
    expect(options.tracesSampleRate).toBeUndefined();
    expect(options.tracesSampler).toBeUndefined();
  });

  it('loads nothing without a DSN', async () => {
    const neverLoaded = jasmine.createSpy('load');
    startErrorReporting({ ...config, dsn: '' }, started, neverLoaded);
    await expectAsync(reportError(new Error('boom'))).toBeResolved();

    expect(neverLoaded).not.toHaveBeenCalled();
  });

  it('leaves the app alone when Sentry cannot be loaded', async () => {
    const warn = spyOn(console, 'warn');
    startErrorReporting(config, started, () => Promise.reject(new Error('blocked')));

    await expectAsync(reportError(new Error('boom'))).toBeResolved();
    expect(warn).toHaveBeenCalledTimes(1);
  });

  it('the app’s error handler logs the error and reports it', async () => {
    startErrorReporting(config, started, load);
    TestBed.configureTestingModule({
      providers: appConfig.providers.filter(p => 'provide' in p && p.provide === ErrorHandler),
    });
    const handler = TestBed.inject(ErrorHandler);
    expect(handler).toBeInstanceOf(ReportingErrorHandler);
    const error = new Error('in a component');
    handler.handleError(error);
    await reportError(null);
    await Sentry.flush(1000);

    expect(console.error).toHaveBeenCalledWith('ERROR', error);
    expect(sent.some(body => body.includes('in a component'))).toBeTrue();
  });
});
