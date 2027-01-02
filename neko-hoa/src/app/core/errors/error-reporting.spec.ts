import { ErrorHandler } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import * as Sentry from '@sentry/angular';
import { BasicTracerProvider } from '@opentelemetry/sdk-trace-web';
import { appConfig } from '../../app.config';
import { RequestTraceProcessor, resetObservabilityForTesting } from '../observability/otel.bootstrap';
import { ReportingErrorHandler, reportError, resetErrorReportingForTesting, startErrorReporting } from './error-reporting';
import { sentryOptions } from './sentry';

// 005 FR-032: what goes wrong in the browser is reported, without personal data.
describe('error reporting', () => {
  const config = { dsn: 'https://abc123@o1.ingest.sentry.test/42', environment: 'dev', release: 'a1b2c3d' };
  const TOKEN = 'Qm9iIG9uIGEgc2hhcmVkIGxhcHRvcC1fXy0tLS0tLS0';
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
    startErrorReporting(config, load);
    await reportError(new TypeError('x is not a function'));

    const event = await report();
    expect(event.environment).toBe('dev');
    expect(event.release).toBe('a1b2c3d');
    expect(event.exception.values[0]).toEqual(jasmine.objectContaining({ type: 'TypeError', value: 'x is not a function' }));
    expect(event.exception.values[0].stacktrace.frames.length).toBeGreaterThan(0);
  });

  it('reports /invite#t=… without the token, in the page address and in what came before', async () => {
    startErrorReporting(config, load);
    await reportError(null);   // Loaded, so that it sees the navigation.
    await Sentry.flush(1000);
    sent = [];
    history.pushState(null, '', `/invite?email=dana@example.com#t=${TOKEN}`);
    console.log('Dana Payer');
    await reportError(new Error(`Cannot open /invite#t=${TOKEN} for dana@example.com`));

    const event = await report();
    expect(event.request).toEqual({ url: `${location.origin}/invite` });
    expect(event.breadcrumbs.map((b: Sentry.Breadcrumb) => b.category)).toEqual(['navigation']);
    expect(event.breadcrumbs[0].data.to).toBe('/invite');
    expect(event.exception.values[0].value).toBe('Cannot open /invite for [email]');
    for (const personal of [TOKEN, 'dana@example.com', 'Dana Payer']) expect(sent[0]).not.toContain(personal);
  });

  it('asks Sentry not to keep the address of the person', async () => {
    startErrorReporting(config, load);
    await reportError(new Error('boom'));

    const event = await report();
    expect(event.user).toBeUndefined();
    expect(event.sdk.settings.infer_ip).toBe('never');
  });

  it('reports a failed request by its status, address and trace, without the answer', async () => {
    const url = 'https://api.example.com/homes?search=dana@example.com';
    const span = new BasicTracerProvider({ spanProcessors: [new RequestTraceProcessor()] })
      .getTracer('test').startSpan('HTTP GET', { attributes: { 'http.url': url } }).spanContext();
    startErrorReporting(config, load);
    await reportError(new HttpErrorResponse({ status: 500, url, error: { fullName: 'Dana Payer' } }));

    const event = await report();
    expect(event.exception.values[0].value).toBe('500 from https://api.example.com/homes');
    expect(event.contexts.trace).toEqual({ trace_id: span.traceId, span_id: span.spanId });
    expect(sent[0]).not.toContain('Dana Payer');
    expect(sent[0]).not.toContain('dana@example.com');
  });

  it('reports what a promise failed with', async () => {
    startErrorReporting(config, load);
    await reportError(Object.assign(new Error('Uncaught (in promise)'), { rejection: new RangeError('too far') }));

    expect((await report()).exception.values[0].type).toBe('RangeError');
  });

  it('sends nothing when the device is offline', async () => {
    startErrorReporting(config, load);
    await reportError(new HttpErrorResponse({ status: 0, url: 'https://api.example.com/homes' }));
    await Sentry.flush(1000);

    expect(sent).toEqual([]);
  });

  it('does not watch clicks: that would keep Angular busy for a second after each one', async () => {
    startErrorReporting(config, load);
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
    startErrorReporting({ ...config, dsn: '' }, neverLoaded);
    await expectAsync(reportError(new Error('boom'))).toBeResolved();

    expect(neverLoaded).not.toHaveBeenCalled();
  });

  it('leaves the app alone when Sentry cannot be loaded', async () => {
    const warn = spyOn(console, 'warn');
    startErrorReporting(config, () => Promise.reject(new Error('blocked')));

    await expectAsync(reportError(new Error('boom'))).toBeResolved();
    expect(warn).toHaveBeenCalledTimes(1);
  });

  it('the app’s error handler logs the error and reports it', async () => {
    startErrorReporting(config, load);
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
