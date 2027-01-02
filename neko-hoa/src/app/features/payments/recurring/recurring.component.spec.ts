import { render, screen, fireEvent } from '@testing-library/angular';
import { provideRouter } from '@angular/router';
import { provideNgxStripe } from 'ngx-stripe';
import { of } from 'rxjs';
import { useFakeStripe } from '../testing/fake-stripe';
import { RecurringComponent } from './recurring.component';
import {
  PaymentsService, RecurringInfo, SetupIntentResult, DraftRow,
} from '../../../core/services/payments.service';

const ENROLLED: RecurringInfo = {
  id: 'rec1', amountType: 'assessment', fixedAmount: null, method: 'card', draftDay: 1,
  status: 'active', processingFee: 1.95, maskedMethod: 'Visa •••• 4242',
  nextDraftDate: '2026-07-01', nextDraftAmount: 251.95, mandateAcceptedAt: '2026-06-07T00:00:00Z',
};

const SETUP: SetupIntentResult = {
  setupIntentId: 'seti_1', clientSecret: 'seti_1_secret', publishableKey: 'pk_test_x',
};

const DRAFTS: DraftRow[] = [
  { id: 'd1', date: '2026-06-01', source: 'Visa •••• 4242', amount: 251.95, status: 'Paid', transactionStatus: 'Succeeded' },
  { id: 'd2', date: '2026-07-01', source: 'Visa •••• 4242', amount: 251.95, status: 'Scheduled', transactionStatus: null },
];

/** A PaymentsService double; `recurring` defaults to null (not enrolled) unless overridden. */
function mockPaymentsService(recurring: RecurringInfo | null = null): Partial<PaymentsService> {
  return {
    getRecurring:      jasmine.createSpy('getRecurring').and.resolveTo(recurring),
    getDrafts:         jasmine.createSpy('getDrafts').and.resolveTo(DRAFTS),
    createSetupIntent: jasmine.createSpy('createSetupIntent').and.resolveTo(SETUP),
    saveRecurring:     jasmine.createSpy('saveRecurring').and.resolveTo(ENROLLED),
    cancelRecurring:   jasmine.createSpy('cancelRecurring').and.resolveTo(undefined),
  };
}

/** Stripe's form as Stripe.js has it: confirming throws unless the form was submitted first. */
function stripeForm(comp: any, confirm: 'confirmSetup', answer: unknown, incomplete?: string) {
  let submitted = false;
  comp.paymentElement = { elements: { submit: async () => { submitted = true; return incomplete ? { error: { message: incomplete } } : {}; } } };
  return spyOn(comp.stripe, confirm).and.callFake(() => {
    if (!submitted) throw new Error('elements.submit() must be called before ' + confirm);
    return of(answer) as any;
  });
}

async function renderComponent(recurring: RecurringInfo | null = null) {
  const svc = mockPaymentsService(recurring);
  const view = await render(RecurringComponent, {
    providers: [
      provideRouter([]),
      // Component injects with environment.stripePublishableKey (empty in test/prod env);
      // a global test key lets injectStripe resolve a (spyable) Stripe instance.
      provideNgxStripe('pk_test_karma'),
      { provide: PaymentsService, useValue: svc },
    ],
  });
  await view.fixture.whenStable();
  view.fixture.detectChanges();
  return { ...view, svc };
}

describe('RecurringComponent', () => {
  useFakeStripe();

  it('loads and renders the drafts history once ready', async () => {
    await renderComponent();
    expect(screen.getByTestId('drafts-table')).toBeTruthy();
    expect(screen.queryByText('No drafts yet.')).toBeNull();
    // Both draft rows are shown.
    expect(screen.getAllByText('Visa •••• 4242').length).toBeGreaterThan(0);
  });

  it('shows the enrolled status card with masked method and next draft (no raw data)', async () => {
    await renderComponent(ENROLLED);
    expect(screen.getByTestId('enrolled-pill')).toBeTruthy();
    expect(screen.getByTestId('status-state').textContent).toContain('Active');
    expect(screen.getByTestId('masked-method').textContent).toContain('Visa •••• 4242');
    expect(screen.getByTestId('next-draft-amount').textContent).toContain('251.95');
  });

  it('offers "Set up auto-pay" when the resident is not enrolled', async () => {
    await renderComponent(null);
    expect(screen.queryByTestId('enrolled-pill')).toBeNull();
    expect(screen.getByTestId('setup-toggle').textContent).toContain('Set up auto-pay');
  });

  it('has NO raw card or bank inputs (SC-001 regression guard)', async () => {
    const { fixture } = await renderComponent(null);
    // Reveal the full setup form so any legacy raw-instrument fields would be in the DOM.
    fixture.componentInstance.setupMode.set(true);
    fixture.componentInstance.clientSecret.set(SETUP.clientSecret);
    fixture.detectChanges();

    expect(screen.queryByText('Card number')).toBeNull();
    expect(screen.queryByText('CVC')).toBeNull();
    expect(screen.queryByText('Routing number')).toBeNull();
    expect(screen.queryByText('Account number')).toBeNull();
    expect(screen.queryByPlaceholderText(/4242 4242/)).toBeNull();
    // The vaulting happens inside Stripe's hosted Payment Element, not our inputs.
    expect(document.querySelector('ngx-stripe-payment')).toBeTruthy();
  });

  it('creates a SetupIntent when setup begins so the Element can mount', async () => {
    const { fixture, svc } = await renderComponent(null);
    const comp = fixture.componentInstance;

    await comp.beginSetup();
    fixture.detectChanges();

    expect(svc.createSetupIntent).toHaveBeenCalled();
    expect(comp.clientSecret()).toBe(SETUP.clientSecret);
    expect(comp.setupMode()).toBeTrue();
  });

  it('blocks save until the mandate is accepted (FR-009)', async () => {
    const { fixture } = await renderComponent(null);
    const comp = fixture.componentInstance;

    await comp.beginSetup();
    (comp as any).paymentElement = { elements: {} };
    comp.mandateAccepted = false;
    const confirmSetup = spyOn(comp.stripe, 'confirmSetup');

    await comp.save();

    expect(confirmSetup).not.toHaveBeenCalled();
    expect(comp.error()).toContain('authorization');
  });

  it('vaults via confirmSetup then persists the enrollment + mandate', async () => {
    const { fixture, svc } = await renderComponent(null);
    const comp = fixture.componentInstance;

    await comp.beginSetup();
    (comp as any).paymentElement = { elements: {} };
    comp.amountType.set('fixed');
    comp.fixedAmount = '150';
    comp.draftDay = 5;
    comp.mandateAccepted = true;
    stripeForm(comp, 'confirmSetup', { setupIntent: { status: 'succeeded' } });

    await comp.save();

    expect(comp.stripe.confirmSetup).toHaveBeenCalled();
    expect(svc.saveRecurring).toHaveBeenCalled();
    const req = (svc.saveRecurring as jasmine.Spy).calls.mostRecent().args[0];
    expect(req.amountType).toBe('fixed');
    expect(req.fixedAmount).toBe(150);
    expect(req.draftDay).toBe(5);
    expect(req.setupIntentId).toBe('seti_1');
    expect(req.mandateAccepted).toBeTrue();
    expect(req.mandateVersion).toBeTruthy();
    expect(comp.saved()).toBeTrue();
  });

  it('043 US3-AS5: links to the payment alerts in the notification settings', async () => {
    const { fixture } = await renderComponent(null);
    fixture.detectChanges();
    const link = (fixture.nativeElement as HTMLElement).querySelector('a[href="/app/account/notifications"]');
    expect(link?.textContent).toContain('Choose your payment alerts');
  });

  it('rejects a fixed amount of zero or less', async () => {
    const { fixture, svc } = await renderComponent(null);
    const comp = fixture.componentInstance;

    await comp.beginSetup();
    (comp as any).paymentElement = { elements: {} };
    comp.amountType.set('fixed');
    comp.fixedAmount = '0';
    comp.mandateAccepted = true;
    spyOn(comp.stripe, 'confirmSetup');

    await comp.save();

    expect(comp.stripe.confirmSetup).not.toHaveBeenCalled();
    expect(svc.saveRecurring).not.toHaveBeenCalled();
    expect(comp.error()).toContain('greater than zero');
  });

  it('surfaces a Stripe confirmSetup error without persisting', async () => {
    const { fixture, svc } = await renderComponent(null);
    const comp = fixture.componentInstance;

    await comp.beginSetup();
    (comp as any).paymentElement = { elements: {} };
    comp.mandateAccepted = true;
    stripeForm(comp, 'confirmSetup', { error: { message: 'Your card was declined.', setup_intent: { status: 'requires_payment_method' } } });

    await comp.save();

    expect(svc.saveRecurring).not.toHaveBeenCalled();
    expect(comp.error()).toContain('declined');
  });

  it('says what is missing in the card form, and saves nothing', async () => {
    const { fixture, svc } = await renderComponent(null);
    const comp = fixture.componentInstance;
    await comp.beginSetup();
    comp.mandateAccepted = true;
    const confirm = stripeForm(comp, 'confirmSetup', {}, 'Your card number is incomplete.');

    await comp.save();

    expect(confirm).not.toHaveBeenCalled();
    expect(svc.saveRecurring).not.toHaveBeenCalled();
    expect(comp.error()).toBe('Your card number is incomplete.');
  });

  it('after Stripe has the card, a failed save is retried without asking Stripe again', async () => {
    const { fixture, svc } = await renderComponent(null);
    const comp = fixture.componentInstance;
    await comp.beginSetup();
    comp.mandateAccepted = true;
    const confirm = stripeForm(comp, 'confirmSetup', { setupIntent: { status: 'succeeded' } });
    (svc.saveRecurring as jasmine.Spy).and.returnValues(Promise.reject(new Error('offline')), Promise.resolve(ENROLLED));

    await comp.save();
    fixture.detectChanges();
    expect(comp.error()).toBe('Save failed. Please try again.');
    // No form that could be edited without effect.
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('ngx-stripe-payment')).toBeNull();
    expect(page.querySelector('[data-testid="vaulted"]')?.textContent).toContain('Save again to turn auto-pay on');
    await comp.save();

    expect(confirm).toHaveBeenCalledTimes(1);
    expect(svc.saveRecurring).toHaveBeenCalledTimes(2);
    expect(comp.error()).toBe('');
    expect(comp.saved()).toBeTrue();
  });

  it('after a failed save, a different card starts a new setup with Stripe', async () => {
    const { fixture, svc } = await renderComponent(null);
    const comp = fixture.componentInstance;
    await comp.beginSetup();
    comp.mandateAccepted = true;
    const confirm = stripeForm(comp, 'confirmSetup', { setupIntent: { status: 'succeeded' } });
    (svc.saveRecurring as jasmine.Spy).and.returnValues(Promise.reject(new Error('offline')), Promise.resolve(ENROLLED));
    await comp.save();

    (svc.createSetupIntent as jasmine.Spy).and.resolveTo({ ...SETUP, setupIntentId: 'seti_2' });
    await comp.beginSetup();
    await comp.save();

    expect(confirm).toHaveBeenCalledTimes(2);
    expect((svc.saveRecurring as jasmine.Spy).calls.mostRecent().args[0].setupIntentId).toBe('seti_2');
  });

  it('auto-pay that was saved counts as saved, also when its history cannot be loaded', async () => {
    const { fixture, svc } = await renderComponent(null);
    const comp = fixture.componentInstance;
    await comp.beginSetup();
    comp.mandateAccepted = true;
    stripeForm(comp, 'confirmSetup', { setupIntent: { status: 'succeeded' } });
    (svc.getDrafts as jasmine.Spy).and.rejectWith(new Error('offline'));

    await comp.save();

    expect(svc.saveRecurring).toHaveBeenCalledTimes(1);
    expect(comp.saved()).toBeTrue();
    expect(comp.vaulted()).toBeFalse();
    expect(comp.error()).toBe('');
  });

  it('a card that Stripe stored counts, also when its answer was lost', async () => {
    const { fixture, svc } = await renderComponent(null);
    const comp = fixture.componentInstance;
    await comp.beginSetup();
    comp.mandateAccepted = true;
    stripeForm(comp, 'confirmSetup', { error: { type: 'api_connection_error', message: 'Network error' } });
    const ask = spyOn(comp.stripe, 'retrieveSetupIntent').and.returnValue(of({ setupIntent: { status: 'succeeded' } }) as any);

    await comp.save();

    expect(ask).toHaveBeenCalledOnceWith(SETUP.clientSecret);
    expect(svc.saveRecurring).toHaveBeenCalledTimes(1);
    expect(comp.saved()).toBeTrue();
  });

  it('a card from an earlier try is never saved without asking', async () => {
    const { fixture, svc } = await renderComponent(null);
    const comp = fixture.componentInstance;
    await comp.beginSetup();
    comp.mandateAccepted = true;
    stripeForm(comp, 'confirmSetup', { error: { message: 'Already confirmed', setup_intent: { status: 'succeeded' } } });

    await comp.save();

    expect(svc.saveRecurring).not.toHaveBeenCalled();
    expect(comp.saved()).toBeFalse();
    expect(comp.vaulted()).toBeTrue();
    expect(comp.error()).toContain('Stripe already has the card or bank account from your earlier try.');

    await comp.save();
    expect(svc.saveRecurring).toHaveBeenCalledTimes(1);
  });

  it('cancels auto-pay after confirmation and reloads the (now empty) enrollment', async () => {
    const { fixture, svc } = await renderComponent(ENROLLED);
    const comp = fixture.componentInstance;
    spyOn(window, 'confirm').and.returnValue(true);
    (svc.getRecurring as jasmine.Spy).and.resolveTo(null);

    await comp.confirmCancel();

    expect(svc.cancelRecurring).toHaveBeenCalled();
    expect(comp.rec()).toBeNull();
  });

  it('does not cancel when the resident dismisses the confirm dialog', async () => {
    const { fixture, svc } = await renderComponent(ENROLLED);
    const comp = fixture.componentInstance;
    spyOn(window, 'confirm').and.returnValue(false);

    await comp.confirmCancel();

    expect(svc.cancelRecurring).not.toHaveBeenCalled();
  });
});
