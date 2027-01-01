import { Router, provideRouter } from '@angular/router';
import { SAVE_FAILED_MESSAGE } from '../../../shared/refusal-messages';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { AuthService } from '../../../core/services/auth.service';
import { BalancesService, HomeLedger } from '../../../core/services/balances.service';
import { authServiceStub, refused } from '../../../../storybook/company-fixtures';
import { LOOK_ONLY, ROSA, balancesRoute, entry, homeLedger } from '../../../../storybook/balances-fixtures';
import { HomeLedgerPageComponent } from './home-ledger-page.component';

describe('HomeLedgerPageComponent (039 US3, US4)', () => {
  let svc: jasmine.SpyObj<BalancesService>;
  let navigate: jasmine.Spy;

  async function open(result: HomeLedger | object = homeLedger(), user = ROSA) {
    svc = jasmine.createSpyObj<BalancesService>('BalancesService', ['ledger', 'add', 'undo']);
    if ('items' in result) svc.ledger.and.resolveTo(result as HomeLedger); else svc.ledger.and.rejectWith(result);
    const r = await render(HomeLedgerPageComponent, {
      providers: [provideRouter([]), balancesRoute('h14'), { provide: BalancesService, useValue: svc }, { provide: AuthService, useValue: authServiceStub(user) }],
      configureTestBed: bed => { navigate = spyOn(bed.inject(Router), 'navigate').and.resolveTo(true); },
    });
    await settle(r);
    return r;
  }
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    await new Promise(done => setTimeout(done));
    r.fixture.detectChanges();
  }
  const textOf = (cell: Element) => {
    const copy = cell.cloneNode(true) as Element;
    copy.querySelector('.list__cell-label')?.remove();
    return copy.textContent!.replace(/\s+/g, ' ').trim();
  };
  const rows = () => screen.getAllByRole('row').slice(1).map(tr => Array.from(tr.querySelectorAll('th, td')).map(textOf));
  const press = (name: string | RegExp) => fireEvent.click(screen.getByRole('button', { name }));
  const type = (name: RegExp, value: string) => fireEvent.input(within(dialog()).getByLabelText(name), { target: { value } });
  const dialog = () => screen.getByRole('dialog');
  const said = () => screen.getAllByRole('status').map(s => s.textContent!.trim()).join('');

  it('US3-AS4: shows every entry with who made it, why, the amount and the balance after it', async () => {
    await open();

    expect(svc.ledger).toHaveBeenCalledOnceWith('c-sh', 'h14', 0);
    expect(screen.getByRole('heading', { level: 1, name: '14 Lantern Way' })).toBeTruthy();
    expect(screen.getByText('Theo and Ana Lindqvist · owes $235.00 · next dues $185.00 on Jan 1, 2027')).toBeTruthy();
    expect(rows()).toEqual([
      ['Late fee for December 2026 dues', 'Dec 16, 2026', 'Automatic', '$25.00', '$235.00', 'Undo'],
      ['December 2026 dues', 'Dec 1, 2026', 'Automatic', '$185.00', '$210.00', 'Undo'],
      ['Undo: Lost pool pass Reason: Charged to the wrong home', 'Nov 20, 2026', 'Rosa Valdez', '−$25.00', '$25.00', ''],
      ['Lost pool pass UndoneReason: Resident reported it lost', 'Nov 18, 2026', 'Rosa Valdez', '$25.00', '$50.00', ''],
      ['Lost gate key Reason: Replaced at the office', 'Nov 16, 2026', 'Rosa Valdez', '$25.00', '$25.00', 'Undo'],
      ['Check 1042, received Nov 7, 2026 Reason: Check received by mail', 'Nov 9, 2026', 'Rosa Valdez', '−$85.00', '$0.00', 'Undo'],
      ['Online payment', 'Nov 5, 2026', 'Online payment', '−$100.00', '$85.00', ''],
      ['November 2026 dues', 'Nov 1, 2026', 'Automatic', '$185.00', '$185.00', 'Undo'],
    ]);
  });

  it('US4-AS11: offers a board member or accountant nothing to change', async () => {
    await open(LOOK_ONLY);
    expect(screen.queryByRole('button')).toBeNull();
    expect(screen.queryByRole('columnheader', { name: 'Actions' })).toBeNull();
  });

  it('US4-AS1: adds a charge, says what the home owes now, and shows the newest entries', async () => {
    const r = await open(homeLedger({ total: 60 }));
    press(/^Next/);
    await settle(r);
    expect(svc.ledger.calls.mostRecent().args[2]).toBe(25);
    svc.add.and.resolveTo({ entryId: 'e9', balance: 310 });
    press('Add a charge');
    await settle(r);
    expect(within(dialog()).getByText("For the record. The owner doesn't see it.")).toBeTruthy();
    type(/^Amount/, '$75.00');
    type(/^Description/, 'Replacement gate key');
    type(/^Reason/, 'Second key');
    press('Add charge');
    await settle(r);

    const [community, home, sent] = svc.add.calls.mostRecent().args;
    expect([community, home]).toEqual(['c-sh', 'h14']);
    expect(sent).toEqual({ kind: 'charge', id: jasmine.stringMatching(/^[0-9a-f-]{36}$/) as unknown as string, amount: 75, description: 'Replacement gate key', reason: 'Second key' });
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(said()).toContain('A $75.00 charge was added to 14 Lantern Way. It now owes $310.00.');
    expect(svc.ledger.calls.mostRecent().args[2]).toBe(0);
  });

  it('US4-AS3, US4-AS4: adds a credit, and records a check', async () => {
    const r = await open();
    svc.add.and.resolveTo({ entryId: 'e9', balance: -20 });
    press('Add a credit');
    await settle(r);
    type(/^Amount/, '20');
    type(/^Description/, 'Pool closed');
    type(/^Reason/, 'Board decision');
    press('Add credit');
    await settle(r);
    expect(svc.add.calls.mostRecent().args[2]).toEqual(jasmine.objectContaining({ kind: 'credit', amount: 20, description: 'Pool closed', reason: 'Board decision' }));
    expect(said()).toContain('A $20.00 credit was added to 14 Lantern Way. It now is $20.00 in credit.');

    svc.add.and.resolveTo({ entryId: 'e9', balance: 0 });
    press('Record a check');
    await settle(r);
    type(/^Amount/, '235');
    type(/^Check number/, '1043');
    type(/^Date received/, '2026-12-30');
    press('Record check');
    await settle(r);
    expect(svc.add.calls.mostRecent().args[2]).toEqual(jasmine.objectContaining({ kind: 'check', amount: 235, checkNumber: '1043', receivedOn: '2026-12-30' }));
    expect(said()).toContain('Check 1043 for $235.00 was recorded for 14 Lantern Way. It now owes nothing.');
  });

  it('US4-AS5: lists every problem, links each to its field, and keeps what was typed', async () => {
    const r = await open();
    svc.add.and.rejectWith({ error: { code: 'VALIDATION_ERROR', message: 'x', errors: [{ field: 'amount', message: 'Enter an amount.' }, { field: 'reason', message: 'Enter a reason.' }] } });
    press('Add a charge');
    await settle(r);
    type(/^Amount/, 'lots');
    type(/^Description/, 'Gate key');
    press('Add charge');
    await settle(r);

    expect((svc.add.calls.mostRecent().args[2]).amount).toBe(-1);
    expect(within(dialog()).getByText('Fix 2 problems to continue')).toBeTruthy();
    expect(within(dialog()).getByLabelText(/^Amount/).getAttribute('aria-invalid')).toBe('true');
    expect((within(dialog()).getByLabelText(/^Description/) as HTMLInputElement).value).toBe('Gate key');
    fireEvent.click(within(dialog()).getByRole('link', { name: 'Enter a reason.' }));
    expect(document.activeElement).toBe(within(dialog()).getByLabelText(/^Reason/));
  });

  for (const [button, submit, problems] of [
    ['Add a charge', 'Add charge', { amount: /^Amount/, description: /^Description/, reason: /^Reason/ }],
    ['Add a credit', 'Add credit', { amount: /^Amount/, description: /^Description/, reason: /^Reason/ }],
    ['Record a check', 'Record check', { amount: /^Amount/, checkNumber: /^Check number/, receivedOn: /^Date received/ }],
  ] as [string, string, Record<string, RegExp>][]) {
    it(`US4-AS5: names every problem at its field in "${button}"`, async () => {
      const r = await open();
      svc.add.and.rejectWith({ error: { code: 'VALIDATION_ERROR', message: 'x', errors: Object.keys(problems).map(field => ({ field, message: `Wrong ${field}.` })) } });
      press(button);
      await settle(r);
      press(submit);
      await settle(r);
      for (const [field, label] of Object.entries(problems)) {
        const control = within(dialog()).getByLabelText(label);
        expect(control.getAttribute('aria-invalid')).withContext(field).toBe('true');
        const described = control.getAttribute('aria-describedby')!.split(' ').map(id => document.getElementById(id)!.textContent).join(' ');
        expect(described).withContext(field).toContain(`Wrong ${field}.`);
      }
      expect(said()).not.toMatch(/was (added|recorded)/);
    });
  }

  it('US4-AS12: an archived community refuses the entry, and leaves only Close', async () => {
    const r = await open();
    svc.add.and.rejectWith({ error: { code: 'COMMUNITY_ARCHIVED', message: "This community is archived, so it can't be changed." } });
    press('Add a charge');
    await settle(r);
    press('Add charge');
    await settle(r);
    expect(within(dialog()).getByRole('alert').textContent).toContain("This community is archived, so it can't be changed.");
    expect(within(dialog()).getAllByRole('button').map(b => b.textContent)).toEqual(['Close']);
  });

  it('US4-AS6: pressing the button twice sends one entry', async () => {
    const r = await open();
    svc.add.and.returnValue(new Promise(() => undefined));
    press('Add a charge');
    await settle(r);
    press('Add charge');
    r.fixture.detectChanges();
    fireEvent.click(within(dialog()).getByRole('button', { name: /^Add charge|Saving|Adding/ }));
    expect(svc.add).toHaveBeenCalledTimes(1);
  });

  it('US4-AS6: undoing again after a lost answer sends the same id', async () => {
    const r = await open();
    svc.undo.and.rejectWith(refused(500, 'INTERNAL_ERROR'));
    press(/^Undo Lost gate key/);
    await settle(r);
    type(/^Reason/, 'Wrong home');
    press('Undo entry');
    await settle(r);
    press('Undo entry');
    await settle(r);
    const [first, second] = svc.undo.calls.allArgs().map(a => a[3].id);
    expect(second).toBe(first);
  });

  it('US4-AS6, US4-AS7: trying again from the same dialog sends the same id, and keeps the form', async () => {
    const r = await open();
    press('Record a check');
    await settle(r);
    type(/^Check number/, '1043');
    svc.add.and.rejectWith(new Error('offline'));
    press('Record check');
    await settle(r);
    svc.add.and.rejectWith({ error: { code: 'CHECK_RECORDED', message: "Check 1043 for $235.00 is already on this home's ledger. Nothing was added." } });
    press('Record check');
    await settle(r);

    const [first, second] = svc.add.calls.allArgs().map(a => a[2].id);
    expect(second).toBe(first);
    expect(within(dialog()).getByText(/already on this home's ledger/)).toBeTruthy();
    expect((within(dialog()).getByLabelText(/^Check number/) as HTMLInputElement).value).toBe('1043');
    press('Cancel');
    await settle(r);
    press('Record a check');
    await settle(r);
    press('Record check');
    expect(svc.add.calls.mostRecent().args[2].id).not.toBe(first);
  });

  it('US4-AS10: a home retired meanwhile leaves only Close, and the ledger is read again', async () => {
    const r = await open();
    svc.add.and.rejectWith({ error: { code: 'HOME_RETIRED', message: "This home was retired, so it can't be charged." } });
    press('Add a charge');
    await settle(r);
    press('Add charge');
    await settle(r);
    expect(within(dialog()).getAllByRole('button').map(b => b.textContent)).toEqual(['Close']);

    svc.ledger.and.resolveTo(homeLedger({ retired: true, nextDues: null }));
    press('Close');
    await settle(r);
    expect(screen.queryByRole('button', { name: 'Add a charge' })).toBeNull();
    for (const name of ['Record a check', 'Add a credit', 'Undo Lost gate key, Nov 16, 2026']) expect(screen.getByRole('button', { name })).toBeTruthy();
    expect(screen.getByText(/It isn't charged any more/)).toBeTruthy();
  });

  it('US4-AS8: undoes an entry with a reason, after saying what it does', async () => {
    const r = await open();
    press('Undo Lost gate key, Nov 16, 2026');
    await settle(r);
    expect(dialog().textContent).toContain('A new entry of −$25.00 is added, so the home owes $210.00.');
    press('Undo entry');
    await settle(r);
    expect(svc.undo).not.toHaveBeenCalled();
    expect(within(dialog()).getByText('Enter a reason.')).toBeTruthy();

    svc.undo.and.resolveTo({ entryId: 'e9', balance: 210 });
    type(/^Reason/, 'Wrong home');
    press('Undo entry');
    await settle(r);
    expect(svc.undo).toHaveBeenCalledOnceWith('c-sh', 'h14', 'e4', { id: jasmine.any(String) as unknown as string, reason: 'Wrong home' });
    expect(said()).toContain('“Lost gate key” was undone. 14 Lantern Way now owes $210.00.');
  });

  it('US4-AS8: keeps the keyboard focus on the page when the Undo button is gone', async () => {
    const r = await open();
    const undo = screen.getByRole('button', { name: /^Undo Lost gate key/ });
    undo.focus();
    undo.click();
    await settle(r);
    svc.undo.and.resolveTo({ entryId: 'e9', balance: 210 });
    svc.ledger.and.resolveTo(homeLedger({ items: homeLedger().items.map(e => ({ ...e, canUndo: false })) }));
    const focus = spyOn(screen.getByRole('heading', { level: 1, hidden: true }), 'focus').and.callThrough();
    type(/^Reason/, 'Wrong home');
    press('Undo entry');
    await settle(r);
    await settle(r);
    expect(screen.queryByRole('button', { name: /^Undo/ })).toBeNull();
    expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1 }));
    expect(focus).toHaveBeenCalledOnceWith({ preventScroll: true });
  });

  it('US4-AS8: says that undoing a credit can make dues late', async () => {
    const r = await open(homeLedger({ items: [entry('c1', 'Pool closed', '2026-12-03', -20, 215, { canUndo: true })], total: 1 }));
    press(/^Undo Pool closed/);
    await settle(r);
    expect(dialog().textContent).toContain('Dues this credit paid count as unpaid again, and can get a late fee.');
  });

  it('US4-AS8: says what undoing dues or a check means', async () => {
    const r = await open();
    press(/^Undo December 2026 dues/);
    await settle(r);
    expect(dialog().textContent).toContain('A late fee for this month stays. Undo it too if it was wrong.');
    press('Cancel');
    await settle(r);
    press(/^Undo Check 1042/);
    await settle(r);
    expect(dialog().textContent).toContain('A new entry of $85.00 is added, so the home owes $320.00.');
    expect(dialog().textContent).toContain('Dues this check paid count as unpaid again');
  });

  for (const [what, error, message, buttons] of [
    ['undid it first', { error: { code: 'CANT_UNDO', message: 'Someone already undid this entry.' } }, 'Someone already undid this entry.', ['Close']],
    ['lost the right to', refused(403, 'FORBIDDEN'), "You can't change this ledger any more.", ['Close']],
    ['went too fast', refused(429, 'RATE_LIMITED'), 'Too many', ['Undo entry', 'Cancel']],
    ['got a server error', refused(500, 'INTERNAL_ERROR'), SAVE_FAILED_MESSAGE, ['Undo entry', 'Cancel']],
  ] as const) {
    it(`US4-AS9: says why an entry wasn't undone when somebody ${what}`, async () => {
      const r = await open();
      svc.undo.and.rejectWith(error);
      press(/^Undo Lost gate key/);
      await settle(r);
      type(/^Reason/, 'Wrong home');
      press('Undo entry');
      await settle(r);
      expect(within(dialog()).getByRole('alert').textContent).toContain(message);
      expect(within(dialog()).getAllByRole('button').map(b => b.textContent)).toEqual([...buttons]);
    });
  }

  it('says when the first dues are charged to a home with no entries', async () => {
    await open(homeLedger({ items: [], total: 0, balance: 0, ownerName: '' }));
    expect(screen.getByText('Nothing has been charged or paid yet.')).toBeTruthy();
    expect(screen.getByText('The first dues are $185.00 on Jan 1, 2027.')).toBeTruthy();
    expect(screen.getByText(/^No owner · owes nothing/)).toBeTruthy();
  });

  it('names a person whose name wasn\'t recorded as unknown', async () => {
    await open(homeLedger({ items: [entry('e1', 'Key', '2026-12-01', 5, 5, { enteredBy: '' })], total: 1 }));
    expect(rows()[0][2]).toBe('Unknown');
  });

  it('US3-AS5: says so when the server refuses, without naming the home', async () => {
    await open(refused(403, 'FORBIDDEN'));
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
    expect(screen.getByRole('heading', { level: 1 }).textContent).toBe('Ledger');
  });

  it('offers to load again when it couldn\'t', async () => {
    const r = await open(new Error('offline'));
    svc.ledger.and.resolveTo(homeLedger());
    press('Try again');
    await settle(r);
    expect(rows().length).toBe(8);
  });

  it('asks which community first when none is chosen', async () => {
    await open(homeLedger(), { ...ROSA, memberships: [] });
    expect(navigate).toHaveBeenCalledWith(['/app/board/communities']);
  });
});
