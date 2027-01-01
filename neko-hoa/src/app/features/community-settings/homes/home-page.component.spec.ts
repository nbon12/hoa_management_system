import { TestBed } from '@angular/core/testing';
import { Router, convertToParamMap, provideRouter } from '@angular/router';
import { fireEvent, render, screen } from '@testing-library/angular';
import { AuthService } from '../../../core/services/auth.service';
import { CommunitySettingsService } from '../../../core/services/community-settings.service';
import { Home, HomeDetail, HomesService } from '../../../core/services/homes.service';
import { ToastService } from '../../../core/services/toast.service';
import { JORDAN, RESIDENT_PROPERTY, authServiceStub, refused } from '../../../../storybook/company-fixtures';
import { HOMES, RETIRED, homeDetail, homesRoute } from '../../../../storybook/homes-fixtures';
import { parseAmount } from '../../../shared/amount';
import { HomePageComponent, parseDay } from './home-page.component';

describe('HomePageComponent (038 US1)', () => {
  let svc: jasmine.SpyObj<HomesService>;
  let navigate: jasmine.Spy;
  let settings: jasmine.SpyObj<CommunitySettingsService>;
  const LIST = ['/app/company/communities', 'c-sh', 'settings', 'homes'];

  async function open(params: Record<string, string> = {}, detail: HomeDetail | object = homeDetail(), mode: 'company' | 'board' = 'company', user = JORDAN, route = homesRoute(params, mode)) {
    svc = jasmine.createSpyObj<HomesService>('HomesService', ['get', 'add', 'edit', 'retire', 'bringBack']);
    if ('home' in detail) svc.get.and.resolveTo(detail as HomeDetail); else svc.get.and.rejectWith(detail);
    settings = jasmine.createSpyObj<CommunitySettingsService>('CommunitySettingsService', ['inviteResident', 'getResidentProperty']);
    settings.getResidentProperty.and.resolveTo({ ...RESIDENT_PROPERTY, address: '20 Lantern Way', residents: [RESIDENT_PROPERTY.residents[0]] });
    settings.inviteResident.and.resolveTo({ invitationId: 'i', state: 'Pending', expiresAt: null });
    svc.add.and.resolveTo(HOMES[3]);
    svc.edit.and.resolveTo(HOMES[2]);
    const r = await render(HomePageComponent, {
      providers: [provideRouter([]), route, { provide: HomesService, useValue: svc }, { provide: CommunitySettingsService, useValue: settings }, { provide: AuthService, useValue: authServiceStub(user) }],
      configureTestBed: bed => { navigate = spyOn(bed.inject(Router), 'navigate').and.resolveTo(true); },
    });
    await settle(r);
    return r;
  }
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    await new Promise(done => setTimeout(done));
  }
  const box = (name: RegExp) => screen.getByRole<HTMLInputElement>('textbox', { name });
  const type = (name: RegExp, value: string) => fireEvent.input(box(name), { target: { value } });
  const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));
  const toasts = () => TestBed.inject(ToastService).toasts().map(t => t.message);
  afterEach(() => TestBed.inject(ToastService).clear());

  it('US1-AS2: adds a home with what was typed, then goes back to the list', async () => {
    const r = await open();
    expect(screen.getByRole('heading', { level: 1, name: 'Add a home' })).toBeTruthy();
    type(/Street address/, '18 Lantern Way');
    type(/City/, 'Fairmont');
    type(/State/, 'NC');
    type(/ZIP code/, '27513');
    type(/^Owner$/, 'Samuel Okafor');
    type(/Monthly dues/, '$1,185.50');

    press('Add home');
    await settle(r);

    expect(svc.add).toHaveBeenCalledOnceWith('c-sh', {
      address: '18 Lantern Way', city: 'Fairmont', state: 'NC', zip: '27513', ownerName: 'Samuel Okafor', secondOwner: '', ownerEmail: '', monthlyDues: 1185.5, dueDay: 1,
    });
    expect(toasts()).toEqual(['18 Lantern Way was added.']);
    expect(navigate).toHaveBeenCalledWith(LIST);
  });

  it('US1-AS5: an edit sends only what changed', async () => {
    const r = await open({ homeId: 'h16' });
    expect(screen.getByRole('heading', { level: 1, name: '16 Lantern Way' })).toBeTruthy();
    expect([box(/^Owner$/).value, box(/Monthly dues/).value, box(/Due day/).value]).toEqual(['Priya Raman', '185.00', '1']);
    type(/Monthly dues/, '200');
    type(/Owner email/, '');

    press('Save changes');
    await settle(r);

    expect(svc.edit).toHaveBeenCalledOnceWith('c-sh', 'h16', { monthlyDues: 200, ownerEmail: '' });
    expect(toasts()).toEqual(['Changes to 16 Lantern Way were saved.']);
  });

  it('sends nothing when nothing changed', async () => {
    await open({ homeId: 'h16' });
    press('Save changes');
    expect(svc.edit).not.toHaveBeenCalled();
    expect(navigate).toHaveBeenCalledWith(LIST);
  });

  it('US1-AS6: shows each problem at its field, and keeps what was typed', async () => {
    const r = await open();
    svc.add.and.rejectWith({ error: { code: 'VALIDATION_ERROR', message: 'x', errors: [{ field: 'address', message: 'Enter the street address.' }, { field: 'dueDay', message: 'Due day must be 1 to 28.' }] } });
    type(/City/, 'Fairmont');
    type(/Due day/, '29');

    press('Add home');
    await settle(r);

    expect(screen.getByText('Fix 2 problems to continue')).toBeTruthy();
    for (const [field, message] of [[/Street address/, 'Enter the street address.'], [/Due day/, 'Due day must be 1 to 28.']] as const) {
      const input = box(field);
      expect(input.getAttribute('aria-invalid')).toBe('true');
      expect(document.getElementById(input.getAttribute('aria-describedby')!.split(' ').at(-1)!)?.textContent).toBe(message);
    }
    expect(box(/City/).value).toBe('Fairmont');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('US1-AS7: shows why the server refused the address', async () => {
    const r = await open();
    svc.add.and.rejectWith({ error: { code: 'HOME_EXISTS', message: '18 Lantern Way is already a home in Sakura Heights.' } });
    press('Add home');
    await settle(r);
    expect(screen.getByRole('alert').textContent).toContain('18 Lantern Way is already a home in Sakura Heights.');
  });

  for (const [what, err, text] of [
    ['too many requests', refused(429, 'RATE_LIMITED'), 'Too many requests. Wait a few minutes, then try again.'],
    ['a lost connection', new Error('offline'), "Couldn't save. Check your connection and try again."],
  ] as const) {
    it(`explains ${what}`, async () => {
      const r = await open();
      svc.add.and.rejectWith(err);
      press('Add home');
      await settle(r);
      expect(screen.getByRole('alert').textContent).toContain(text);
    });
  }

  it('sends one request when the button is pressed twice', async () => {
    const r = await open();
    let done!: (h: Home) => void;
    svc.add.and.returnValue(new Promise(resolve => { done = resolve; }));
    press('Add home');
    r.fixture.detectChanges();
    press('Saving…');
    done(HOMES[3]);
    await settle(r);
    expect(svc.add).toHaveBeenCalledTimes(1);
  });

  it('Cancel goes back without saving', async () => {
    await open({ homeId: 'h16' });
    press('Cancel');
    expect(svc.edit).not.toHaveBeenCalled();
    expect(navigate).toHaveBeenCalledWith(LIST);
  });

  it('shows the account number, access and balance', async () => {
    await open({ homeId: 'h16' });
    for (const text of ['H-7K2MQ9XD', 'No resident', '$20.00']) expect(screen.getByText(text)).toBeTruthy();
  });

  it('US3-AS5: invites the owner from the home\'s page', async () => {
    const r = await open({ homeId: 'h16' });
    press('Invite owner');
    r.fixture.detectChanges();
    fireEvent.click(screen.getAllByRole('button', { name: 'Invite owner' }).at(-1)!);
    await settle(r);
    expect(settings.inviteResident).toHaveBeenCalledOnceWith('c-sh', 'h16', 'priya@example.com');
    expect(toasts()).toEqual(['Priya Raman was invited.']);
    expect(svc.get).toHaveBeenCalledTimes(2);
  });

  it('keeps unsaved edits: the owner can be invited only once they are saved', async () => {
    const r = await open({ homeId: 'h16' });
    type(/Owner email/, 'new@example.com');
    r.fixture.detectChanges();
    const button = screen.getByRole('button', { name: 'Invite owner' });
    expect(button.getAttribute('aria-disabled')).toBe('true');
    expect(document.getElementById(button.getAttribute('aria-describedby')!)?.textContent).toContain('Save your changes first.');
    fireEvent.click(button);
    r.fixture.detectChanges();
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(box(/Owner email/).value).toBe('new@example.com');
  });

  it('US3-AS6: offers to invite again once the invitation expired', async () => {
    await open({ homeId: 'h22' }, homeDetail(HOMES[4]));
    expect(screen.getByRole('button', { name: 'Invite again' })).toBeTruthy();
  });

  it('asks for an email first when there is none, and goes to that field from "Add email"', async () => {
    const route = homesRoute({ homeId: 'h18' }) as { useValue: { snapshot: { queryParamMap: unknown } } };
    route.useValue.snapshot.queryParamMap = convertToParamMap({ field: 'ownerEmail' });
    await open({ homeId: 'h18' }, homeDetail(HOMES[3]), 'company', JORDAN, route as never);
    expect(screen.getByText('Add an owner email to invite them.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Invite owner' })).toBeNull();
    expect(document.activeElement).toBe(box(/Owner email/));
  });

  it('US3-AS7: says what changing the email does to an invitation, and to access', async () => {
    await open({ homeId: 'h14' }, homeDetail(HOMES[1]));
    expect(screen.getByText(/that invitation stops working/)).toBeTruthy();
  });

  it('says that changing the email doesn\'t change access', async () => {
    await open({ homeId: 'h12' }, homeDetail(HOMES[0]));
    expect(screen.getByText("Changing it doesn't change who can see the home in the app.")).toBeTruthy();
  });

  it('US4-AS1: retires the home only once confirmed', async () => {
    const r = await open({ homeId: 'h16' });
    svc.retire.and.resolveTo(RETIRED);
    press('Retire home');
    r.fixture.detectChanges();
    expect(screen.getByRole('dialog', { name: 'Retire 16 Lantern Way?' })).toBeTruthy();
    expect(svc.retire).not.toHaveBeenCalled();
    fireEvent.click(screen.getAllByRole('button', { name: 'Retire home' }).at(-1)!);
    await settle(r);
    expect(svc.retire).toHaveBeenCalledOnceWith('c-sh', 'h16');
    expect(toasts()).toEqual(['16 Lantern Way was retired.']);
    expect(svc.get).toHaveBeenCalledTimes(2);
  });

  it('US4-AS1: retiring waits until edits are saved, because it reloads the home', async () => {
    const r = await open({ homeId: 'h16' });
    type(/Monthly dues/, '200');
    r.fixture.detectChanges();
    const button = screen.getByRole('button', { name: 'Retire home' });
    expect(button.getAttribute('aria-disabled')).toBe('true');
    fireEvent.click(button);
    r.fixture.detectChanges();
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(box(/Monthly dues/).value).toBe('200');
  });

  it('US4-AS3: a retired home is shown without the form, and can be brought back', async () => {
    const r = await open({ homeId: 'h20' }, homeDetail(RETIRED));
    await settle(r);
    // US4-AS7: who still has access.
    expect(settings.getResidentProperty).toHaveBeenCalledOnceWith('c-sh', 'h20');
    expect(screen.getByRole('button', { name: 'Remove Jane Alvarez from 20 Lantern Way' })).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'This home is retired' })).toBeTruthy();
    expect(screen.queryByRole('textbox')).toBeNull();
    expect(screen.queryByRole('button', { name: /Invite/ })).toBeNull();
    expect(screen.getByText('Lee Novak')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Bring back' })).toBeTruthy();
  });

  it('US1-AS10: shows the home without a form, or a balance, to someone who may only look', async () => {
    await open({ homeId: 'h20' }, homeDetail({ ...RETIRED, secondOwner: 'Kim Novak' }, { canWrite: false, balance: null }));
    expect(screen.queryByRole('textbox')).toBeNull();
    expect(screen.queryByText('Balance')).toBeNull();
    expect(screen.queryByRole('button', { name: /Bring back|Retire/ })).toBeNull();
    for (const text of ['Lee Novak', 'Kim Novak', 'lee@example.com', '$185.00', 'Fairmont, NC 27513']) expect(screen.getByText(text)).toBeTruthy();
  });

  it('US1-AS10: a current home in an archived community has nothing to change either', async () => {
    await open({ homeId: 'h16' }, homeDetail(HOMES[2], { canWrite: false, balance: null }));
    expect(screen.getByText('Priya Raman')).toBeTruthy();
    expect(screen.queryByRole('textbox')).toBeNull();
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('doesn\'t pull the person back if they left while it was saving', async () => {
    const r = await open();
    let done!: (h: Home) => void;
    svc.add.and.returnValue(new Promise(resolve => { done = resolve; }));
    press('Add home');
    r.fixture.destroy();
    done(HOMES[3]);
    await new Promise(next => setTimeout(next));
    expect(toasts()).toEqual(['18 Lantern Way was added.']);
    expect(navigate).not.toHaveBeenCalled();
  });

  it('US1-AS8: names nothing about a home of another community', async () => {
    await open({ homeId: 'h99' }, refused(403, 'FORBIDDEN'));
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
    expect(screen.getByRole('heading', { level: 1, name: 'Home' })).toBeTruthy();
  });

  it('a refusal while saving closes the form', async () => {
    const r = await open();
    svc.add.and.rejectWith(refused(403, 'FORBIDDEN'));
    press('Add home');
    await settle(r);
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });

  it('offers to try again when the home couldn\'t load', async () => {
    const r = await open({ homeId: 'h16' }, new Error('offline'));
    svc.get.and.resolveTo(homeDetail());
    press('Try again');
    await settle(r);
    expect(screen.getByRole('heading', { level: 1, name: '16 Lantern Way' })).toBeTruthy();
  });

  it('in board mode, asks which community when several are managed and none is chosen', async () => {
    await open({}, homeDetail(), 'board');
    expect(navigate).toHaveBeenCalledWith(['/app/board/communities']);
  });

  it('in board mode, uses the only community this person manages', async () => {
    const r = await open({}, homeDetail(), 'board', { ...JORDAN, memberships: [JORDAN.memberships[0]] });
    press('Add home');
    await settle(r);
    expect(svc.add.calls.mostRecent().args[0]).toBe('c-sh');
    expect(navigate).toHaveBeenCalledWith(['/app/board/settings', 'homes']);
  });

  it('reads amounts and days as typed, and turns the rest into values the server refuses', () => {
    expect(['185', '$1,185.00', ' 0.5 ', '1,234,567', '185,00', '1,18', '', 'abc', '-5', '1e3', '1.2.3'].map(parseAmount)).toEqual([185, 1185, 0.5, 1234567, -1, -1, -1, -1, -1, -1, -1]);
    expect(['1', ' 28 ', '', 'x', '1.5', '2026'].map(parseDay)).toEqual([1, 28, 0, 0, 0, 0]);
  });
});
