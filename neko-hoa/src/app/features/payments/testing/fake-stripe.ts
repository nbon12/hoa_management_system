/**
 * Replaces Stripe.js with an inert fake for every test in the calling `describe`.
 *
 * `provideNgxStripe` otherwise downloads the real script from js.stripe.com. The real `Stripe()` starts
 * timers and requests inside Angular's zone, so `fixture.whenStable()` waits for Stripe's network and a
 * slow response times the test out (#315). ngx-stripe skips the download when `window.Stripe` exists.
 */
export function useFakeStripe(): void {
  const win = window as unknown as { Stripe?: unknown };
  let hadStripe: boolean;
  let original: unknown;

  beforeEach(() => {
    hadStripe = Object.prototype.hasOwnProperty.call(win, 'Stripe');
    original = win.Stripe;
    const element = { mount() {}, on() {}, update() {}, destroy() {} };
    const elements = { create: () => element, getElement: () => element, update() {} };
    win.Stripe = () => ({ registerAppInfo() {}, elements: () => elements });
  });

  afterEach(() => {
    if (hadStripe) {
      win.Stripe = original;
    } else {
      delete win.Stripe;
    }
  });
}
