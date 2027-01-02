import { render, screen } from '@testing-library/angular';
import { provideRouter } from '@angular/router';
import { provideNgxStripe } from 'ngx-stripe';
import { of, throwError } from 'rxjs';
import { useFakeStripe } from '../testing/fake-stripe';
import { OneTimeComponent } from './one-time.component';
import {
  PaymentsService, PaymentOptions, PaymentIntentResult, ConfirmResult,
} from '../../../core/services/payments.service';

const OPTIONS: PaymentOptions = {
  currentBalance: 300, creditBalance: 0, nextAssessment: 250, nextAssessmentDueDate: '2026-07-01',
  cardFeeType: 'Flat', cardFeeValue: 1.95, cardScope: 'All', surchargingEnabled: true, achFeeValue: 0,
};

const INTENT: PaymentIntentResult = {
  paymentIntentId: 'pi_test_123', clientSecret: 'pi_test_123_secret', amount: 300, fee: 1.95, total: 301.95,
};

const CONFIRMED: ConfirmResult = {
  transactionId: 't1', status: 'Succeeded', grossAmount: 300, feeAmount: 1.95, total: 301.95,
  maskedMethod: 'Visa •••• 4242', confirmationNumber: 'NEKO-ABC123', receiptId: 'r1',
};

function mockPaymentsService(): Partial<PaymentsService> {
  return {
    getPaymentOptions: jasmine.createSpy().and.resolveTo(OPTIONS),
    createIntent:      jasmine.createSpy().and.resolveTo(INTENT),
    confirmPayment:    jasmine.createSpy().and.resolveTo(CONFIRMED),
  };
}

/** Stripe's form as Stripe.js has it: confirming throws unless the form was submitted first. */
function stripeForm(comp: any, confirm: 'confirmPayment', answer: unknown, incomplete?: string) {
  let submitted = false;
  comp.paymentElement = { elements: { submit: async () => { submitted = true; return incomplete ? { error: { message: incomplete } } : {}; } } };
  return spyOn(comp.stripe, confirm).and.callFake(() => {
    if (!submitted) throw new Error('elements.submit() must be called before ' + confirm);
    return of(answer) as any;
  });
}

async function renderComponent() {
  const view = await render(OneTimeComponent, {
    providers: [
      provideRouter([]),
      // The component injects with environment.stripePublishableKey (empty in the test/prod
      // environment); a global test key lets injectStripe resolve to the (spied) StripeService.
      provideNgxStripe('pk_test_karma'),
      { provide: PaymentsService, useValue: mockPaymentsService() },
    ],
  });
  await view.fixture.whenStable();
  view.fixture.detectChanges();
  return view;
}

describe('OneTimeComponent', () => {
  useFakeStripe();

  it('renders and starts on step 1', async () => {
    const { fixture } = await renderComponent();
    expect(fixture.componentInstance.currentStep()).toBe(1);
    expect(screen.getByText('Step 1 — How much?')).toBeTruthy();
  });

  it('builds amount presets from the backend options (FR-007)', async () => {
    const { fixture } = await renderComponent();
    const comp = fixture.componentInstance;
    const presets = comp.presets();
    expect(presets.find(p => p.id === 'current')!.amount).toBe(300);
    expect(presets.find(p => p.id === 'next')!.amount).toBe(250);
    expect(presets.find(p => p.id === 'both')!.amount).toBe(550);
    expect(screen.getByText('Current')).toBeTruthy();
    expect(screen.getByText('Next due')).toBeTruthy();
  });

  it('says when the next dues are due', async () => {
    const { fixture } = await renderComponent();
    expect(fixture.componentInstance.presets().find(p => p.id === 'next')!.sub).toBe('due Jul 1, 2026');
  });

  it('038 FR-010: offers a retired home only what it owes', async () => {
    const { fixture } = await renderComponent();
    fixture.componentInstance.options.set({ ...OPTIONS, nextAssessment: 0, nextAssessmentDueDate: null });
    fixture.detectChanges();
    expect(fixture.componentInstance.presets().map(p => p.id)).toEqual(['current']);
    expect(screen.queryByText('Next due')).toBeNull();
  });

  it('has NO raw card or bank inputs (SC-001 regression guard)', async () => {
    await renderComponent();
    // The legacy mock collected PAN/CVC/routing/account in plain inputs — those must be gone.
    expect(screen.queryByText('Card number')).toBeNull();
    expect(screen.queryByText('CVC')).toBeNull();
    expect(screen.queryByText('Routing number')).toBeNull();
    expect(screen.queryByText('Account number')).toBeNull();
    expect(screen.queryByPlaceholderText(/4242 4242/)).toBeNull();
  });

  it('shows the server-authoritative fee and total on review (not recomputed)', async () => {
    const { fixture } = await renderComponent();
    const comp = fixture.componentInstance;
    // Jump to review with the intent the server returned.
    comp.intent.set(INTENT);
    comp.clientSecret.set(INTENT.clientSecret);
    comp.currentStep.set(3);
    fixture.detectChanges();

    expect(screen.getByTestId('summary-fee').textContent).toContain('1.95');
    expect(screen.getByTestId('summary-total').textContent).toContain('301.95');
  });

  it('selecting a method creates a PaymentIntent for the chosen amount', async () => {
    const { fixture } = await renderComponent();
    const comp = fixture.componentInstance;
    const svc = fixture.debugElement.injector.get(PaymentsService);

    comp.selectedPreset.set('current');
    comp.selectMethod('ach');
    await fixture.whenStable();

    expect(svc.createIntent).toHaveBeenCalledWith(300, 'ach');
    expect(comp.clientSecret()).toBe(INTENT.clientSecret);
  });

  it('confirms via Stripe.js then records on the backend and shows the receipt', async () => {
    const { fixture } = await renderComponent();
    const comp = fixture.componentInstance;
    const svc = fixture.debugElement.injector.get(PaymentsService);

    // Arrange a ready-to-confirm review state without mounting the real Stripe iframe.
    comp.intent.set(INTENT);
    comp.clientSecret.set(INTENT.clientSecret);
    comp.currentStep.set(3);
    stripeForm(comp, 'confirmPayment', { paymentIntent: { status: 'succeeded' } });

    await comp.next(); // step 3 → submit

    expect(comp.stripe.confirmPayment).toHaveBeenCalled();
    expect(svc.confirmPayment).toHaveBeenCalledWith('pi_test_123');
    expect(comp.currentStep()).toBe(4);
    expect(comp.result()!.confirmationNumber).toBe('NEKO-ABC123');

    fixture.detectChanges();
    expect(screen.getByTestId('confirmation-number').textContent).toContain('NEKO-ABC123');
  });

  it('surfaces a Stripe confirmation error and stays on review', async () => {
    const { fixture } = await renderComponent();
    const comp = fixture.componentInstance;

    comp.intent.set(INTENT);
    comp.clientSecret.set(INTENT.clientSecret);
    comp.currentStep.set(3);
    stripeForm(comp, 'confirmPayment', { error: { message: 'Your card was declined.', payment_intent: { status: 'requires_payment_method' } } });

    await comp.next();

    expect(comp.currentStep()).toBe(3);
    expect(comp.error()).toContain('declined');
  });

  it('says what is missing in the card form, and charges nothing', async () => {
    const { fixture } = await renderComponent();
    const comp = fixture.componentInstance;
    comp.intent.set(INTENT);
    comp.clientSecret.set(INTENT.clientSecret);
    comp.currentStep.set(3);
    const confirm = stripeForm(comp, 'confirmPayment', {}, 'Your card number is incomplete.');

    await comp.next();

    expect(confirm).not.toHaveBeenCalled();
    expect(comp.currentStep()).toBe(3);
    expect(comp.error()).toBe('Your card number is incomplete.');
    expect(comp.loading()).toBeFalse();
  });

  it('after a charge, a failed record is retried without charging again', async () => {
    const { fixture } = await renderComponent();
    const comp = fixture.componentInstance;
    const svc = fixture.debugElement.injector.get(PaymentsService);
    comp.intent.set(INTENT);
    comp.clientSecret.set(INTENT.clientSecret);
    comp.currentStep.set(3);
    const charge = stripeForm(comp, 'confirmPayment', { paymentIntent: { status: 'succeeded' } });
    (svc.confirmPayment as jasmine.Spy).and.returnValues(Promise.reject(new Error('offline')), Promise.resolve(CONFIRMED));

    await comp.next();
    fixture.detectChanges();

    expect(screen.getByRole('alert').textContent).toContain("Your payment was sent, but we couldn't get your receipt.");
    expect(screen.queryByRole('button', { name: /Back/ })).toBeNull();
    screen.getByRole('button', { name: 'Get the receipt' }).click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(charge).toHaveBeenCalledTimes(1);
    expect((svc.confirmPayment as jasmine.Spy).calls.allArgs()).toEqual([['pi_test_123'], ['pi_test_123']]);
    expect(screen.getByTestId('confirmation-number').textContent).toContain('NEKO-ABC123');
  });

  it('nobody can go back while the payment is being sent, and its own intent is recorded', async () => {
    const { fixture } = await renderComponent();
    const comp = fixture.componentInstance;
    const svc = fixture.debugElement.injector.get(PaymentsService);
    comp.intent.set(INTENT);
    comp.clientSecret.set(INTENT.clientSecret);
    comp.currentStep.set(3);
    stripeForm(comp, 'confirmPayment', { paymentIntent: { status: 'succeeded' } });

    const sending = comp.next();
    fixture.detectChanges();
    expect((screen.getByRole('button', { name: /Back/ }) as HTMLButtonElement).disabled).toBeTrue();
    comp.intent.set({ ...INTENT, paymentIntentId: 'pi_other' });
    await sending;

    expect(svc.confirmPayment).toHaveBeenCalledOnceWith('pi_test_123');
  });

  async function reviewing() {
    const { fixture } = await renderComponent();
    const comp = fixture.componentInstance;
    comp.intent.set(INTENT);
    comp.clientSecret.set(INTENT.clientSecret);
    comp.currentStep.set(3);
    return { fixture, comp, svc: fixture.debugElement.injector.get(PaymentsService) };
  }

  it('a charge whose answer was lost counts as paid', async () => {
    const { comp, svc } = await reviewing();
    stripeForm(comp, 'confirmPayment', { error: { type: 'api_connection_error', message: 'Network error' } });
    const ask = spyOn(comp.stripe, 'retrievePaymentIntent').and.returnValue(of({ paymentIntent: { status: 'succeeded' } }) as any);

    await comp.next();

    expect(ask).toHaveBeenCalledOnceWith(INTENT.clientSecret);
    expect(svc.confirmPayment).toHaveBeenCalledOnceWith('pi_test_123');
    expect(comp.currentStep()).toBe(4);
  });

  it('when nobody can tell whether it was charged, the owner stays on this payment, and the next try finds out', async () => {
    const { fixture, comp, svc } = await reviewing();
    const charge = stripeForm(comp, 'confirmPayment', { error: { type: 'api_connection_error', message: 'Network error' } });
    const form = (comp as any).paymentElement;
    spyOn(comp.stripe, 'retrievePaymentIntent').and.returnValue(throwError(() => new Error('offline')));

    await comp.next();
    fixture.detectChanges();

    expect(svc.confirmPayment).not.toHaveBeenCalled();
    expect(screen.getByRole('alert').textContent).toContain("We can't tell whether your payment was sent.");
    expect(screen.queryByRole('button', { name: /Back/ })).toBeNull();

    (comp as any).paymentElement = form;   // Drawing the page put the real one there, which has no form without Stripe.
    // Stripe refuses to confirm an intent that already succeeded, and says so in the error.
    charge.and.returnValue(of({ error: { code: 'payment_intent_unexpected_state', payment_intent: { status: 'succeeded' } } }) as any);
    await comp.next();

    expect(svc.confirmPayment).toHaveBeenCalledOnceWith('pi_test_123');
    expect(comp.currentStep()).toBe(4);
  });
});
