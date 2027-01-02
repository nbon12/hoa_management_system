import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { environment } from '../../../environments/environment';
import { NotificationSettings } from '../../core/services/notification-settings.service';
import { LIVES_THERE, ON_THE_BOARD, settingsOf } from '../../../storybook/notification-fixtures';
import { NotificationsPageComponent } from './notifications-page.component';

// 043 US1 and US3: the page where a person chooses their emails.
const URL = `${environment.apiBaseUrl}/account/notifications`;
const TEXTS = `${environment.apiBaseUrl}/payments/alert-preferences?homeId=h1`;
const OFFLINE = new ProgressEvent('error');

describe('NotificationsPageComponent (043)', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<NotificationsPageComponent>;

  const settled = async () => { await new Promise(r => setTimeout(r, 0)); fixture.detectChanges(); await fixture.whenStable(); };
  async function open(settings: NotificationSettings | null = settingsOf(LIVES_THERE, ON_THE_BOARD)) {
    ({ fixture } = await render(NotificationsPageComponent, { providers: [provideHttpClient(), provideHttpClientTesting()] }));
    http = TestBed.inject(HttpTestingController);
    if (settings) await answer(http.expectOne({ method: 'GET', url: URL }), settings);
  }
  async function answer(request: TestRequest, body: object) { request.flush(body); await settled(); }
  async function fail(request: TestRequest, status = 0, code = '') {
    if (status) request.flush({ code }, { status, statusText: 'x' });
    else request.error(OFFLINE);
    await settled();
  }
  afterEach(() => http.verify());

  const card = (name: string) => screen.getByRole('region', { name });
  const box = (name: RegExp, place = 'Willow Bend') => within(card(place)).getByRole('checkbox', { name }) as HTMLInputElement;
  const put = () => http.expectOne({ method: 'PUT', url: URL });
  async function click(name: RegExp, place?: string) { fireEvent.click(box(name, place)); await settled(); }

  it('US1-AS1, US1-AS2: shows a card for each place, as the server says it is, and what is always on', async () => {
    await open();
    expect(screen.getByText(/Emails go to maya@example.com/)).toBeTruthy();
    expect([box(/^Announcements/).checked, box(/^Events/).checked, box(/^By email/).checked]).toEqual([true, false, true]);
    expect(within(card('Willow Bend')).getByText('You live here')).toBeTruthy();
    expect(within(card('Harbor Row')).getByText('You are on the board')).toBeTruthy();
    expect(within(card('Harbor Row')).getAllByRole('checkbox').length).toBe(2);
    expect(within(card('Always on')).getByText('Violations at your home.')).toBeTruthy();
    expect(within(card('Always on')).queryByRole('checkbox')).toBeNull();
  });

  it('US1-AS3, US1-AS5: saves a switch as it changes, and says so', async () => {
    await open();
    await click(/^Announcements/);
    let request = put();
    expect(request.request.body).toEqual({ type: 'announcements', placeId: 'c1', on: false });
    await answer(request, request.request.body);
    expect(box(/^Announcements/).checked).toBeFalse();
    expect(screen.getByText('✓ Saved').getAttribute('role')).toBe('status');

    await click(/^Announcements/);
    expect(screen.queryByText('✓ Saved')).toBeNull();
    request = put();
    expect(request.request.body.on).toBeTrue();
    await answer(request, request.request.body);
    expect(box(/^Announcements/).checked).toBeTrue();
  });

  it('US1-AS6: names the place whose switch was changed', async () => {
    await open();
    await click(/^Application ran out of time/, 'Harbor Row');
    const request = put();
    expect(request.request.body).toEqual({ type: 'review_ended', placeId: 'c2', on: false });
    await answer(request, request.request.body);
  });

  it('US1-AS8: a change that fails goes back, and the page says what is true', async () => {
    await open();
    await click(/^Events/);
    expect(box(/^Events/).checked).toBeTrue();
    await fail(put());
    expect(box(/^Events/).checked).toBeFalse();
    expect(screen.getByText(/Couldn't save\. This is still off\. Check your connection/)).toBeTruthy();

    await click(/^By email/);
    await fail(put(), 429);
    expect(box(/^By email/).checked).toBeTrue();
    expect(screen.getByText(/This is still on\. Too many requests/)).toBeTruthy();
  });

  it('saves quick clicks in order, so the last one stays', async () => {
    await open();
    await click(/^Events/);
    await click(/^Events/);
    const first = put();
    expect(first.request.body.on).toBeTrue();
    await fail(first);   // the failure of an older click doesn't speak for the newer one
    expect(screen.queryByText(/Couldn't save/)).toBeNull();
    const second = put();
    expect(second.request.body.on).toBeFalse();
    await answer(second, second.request.body);
    expect(box(/^Events/).checked).toBeFalse();
    expect(screen.getByText('✓ Saved')).toBeTruthy();
  });

  it('US2-AS3: when a role ended meanwhile, shows what is left', async () => {
    await open();
    await click(/^Decision due soon/, 'Harbor Row');
    await fail(put(), 403, 'FORBIDDEN');
    await answer(http.expectOne({ method: 'GET', url: URL }), settingsOf(LIVES_THERE));
    expect(screen.queryByRole('region', { name: 'Harbor Row' })).toBeNull();
    expect(screen.getByText(/Your homes or roles changed/)).toBeTruthy();
  });

  it('US1-AS10: says so when nothing can be turned off', async () => {
    await open(settingsOf());
    expect(screen.getByText("You don't get any emails that you can turn off.")).toBeTruthy();
    expect(card('Always on')).toBeTruthy();
  });

  it('offers to try again when the settings don’t load', async () => {
    await open(null);
    expect(screen.getByText('Loading your settings…')).toBeTruthy();
    await fail(http.expectOne(URL));
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await answer(http.expectOne(URL), settingsOf(LIVES_THERE));
    expect(card('Willow Bend')).toBeTruthy();
  });

  it('US3-AS2, US3-AS3: failed-payment emails belong to one home', async () => {
    const home = LIVES_THERE.homes[0];
    await open(settingsOf({ ...LIVES_THERE, homes: [home, { ...home, homeId: 'h2', address: '14 Lantern Way', emailOn: false }] }));
    const [first, second] = within(card('Willow Bend')).getAllByRole('checkbox', { name: /^By email/ }) as HTMLInputElement[];
    expect([first.checked, second.checked]).toEqual([true, false]);
    fireEvent.click(second);
    await settled();
    const request = put();
    expect(request.request.body).toEqual({ type: 'payment_failed', placeId: 'h2', on: true });
    await answer(request, request.request.body);
    await answer(http.expectOne(URL), settingsOf({ ...LIVES_THERE, homes: [home, { ...home, homeId: 'h2', emailOn: true }] }));
    expect([first.checked, second.checked]).toEqual([true, true]);
  });

  it('US3-AS3: changing failed-payment emails for one home leaves the other home as it was', async () => {
    const home = LIVES_THERE.homes[0];
    await open(settingsOf({ ...LIVES_THERE, homes: [{ ...home, emailOn: true }, { ...home, homeId: 'h2', address: '14 Lantern Way', emailOn: true }] }));
    const [first, second] = within(card('Willow Bend')).getAllByRole('checkbox', { name: /^By email/ }) as HTMLInputElement[];
    expect([first.checked, second.checked]).toEqual([true, true]);
    fireEvent.click(second);
    await settled();
    const request = put();
    expect(request.request.body).toEqual({ type: 'payment_failed', placeId: 'h2', on: false });
    await answer(request, request.request.body);
    await answer(http.expectOne(URL), settingsOf({ ...LIVES_THERE, homes: [home, { ...home, homeId: 'h2', emailOn: false }] }));
    const [firstAfter, secondAfter] = within(card('Willow Bend')).getAllByRole('checkbox', { name: /^By email/ }) as HTMLInputElement[];
    expect([firstAfter.checked, secondAfter.checked]).toEqual([true, false]);
  });

  it('006 US3-AS9: after a STOP reply, saving the email alerts shows texts as off', async () => {
    const home = { ...LIVES_THERE.homes[0], textOn: true, phone: '+19195551234' };
    await open(settingsOf({ ...LIVES_THERE, homes: [home] }));
    expect(screen.getByText('By text: on, to +19195551234')).toBeTruthy();

    await click(/^By email/);
    const request = put();
    expect(request.request.body).toEqual({ type: 'payment_failed', placeId: 'h1', on: false });   // nothing about texts
    await answer(request, request.request.body);
    await answer(http.expectOne(URL), settingsOf({ ...LIVES_THERE, homes: [{ ...home, emailOn: false, textOn: false }] }));
    expect(screen.getByText('By text: off')).toBeTruthy();
    expect(box(/^By email/).checked).toBeFalse();

    // When that can't be read, the change is saved all the same.
    await click(/^By email/);
    const again = put();
    await answer(again, again.request.body);
    await fail(http.expectOne(URL));
    expect(box(/^By email/).checked).toBeTrue();
    expect(screen.getByText('✓ Saved')).toBeTruthy();
  });

  describe('texts (US3-AS4)', () => {
    const setUp = () => screen.getByRole('button', { name: 'Set up texts for 12 Lantern Way' });
    async function submit(phone: string) {
      fireEvent.input(screen.getByLabelText('Mobile number'), { target: { value: phone } });
      fireEvent.click(screen.getByRole('button', { name: 'Turn on texts' }));
      await settled();
    }
    async function openForm() { await open(); fireEvent.click(setUp()); await settled(); }

    it('turns them on with a number, after showing what the person agrees to', async () => {
      await openForm();
      expect(screen.getByText(/I agree to receive SMS payment alerts from NekoHOA/)).toBeTruthy();
      await submit(' +19195551234 ');
      const request = http.expectOne({ method: 'PUT', url: TEXTS });
      expect(request.request.body).toEqual({ smsOptIn: true, alertPhone: '+19195551234' });   // nothing about email
      await answer(request, { smsOptIn: true, emailOptIn: true, alertPhone: '+19195551234' });
      expect(screen.getByText('By text: on, to +19195551234')).toBeTruthy();
      expect(screen.getByText('✓ Saved')).toBeTruthy();
      await settled();
      expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Turn off texts for 12 Lantern Way' }));
    });

    for (const phone of ['', '919 555 1234']) {
      it(`names the problem with "${phone}" at the field, and sends nothing`, async () => {
        await openForm();
        await submit(phone);
        expect(screen.getByLabelText('Mobile number').getAttribute('aria-invalid')).toBe('true');
        expect(screen.getAllByText(/Enter the number with its country code/).length).toBe(2);
        expect(screen.getByText('By text: off')).toBeTruthy();
      });
    }

    it('keeps what was typed when the server refuses it or can’t be reached', async () => {
      await openForm();
      await submit('+19195551234');
      await fail(http.expectOne(TEXTS));
      expect(screen.getByText("Couldn't save. Check your connection and try again.")).toBeTruthy();
      await submit('+19195551234');
      await fail(http.expectOne(TEXTS), 422, 'VALIDATION_ERROR');
      expect(screen.getByLabelText('Mobile number').getAttribute('aria-invalid')).toBe('true');
      await submit('+19195551234');
      await fail(http.expectOne(TEXTS), 403, 'FORBIDDEN');
      expect(screen.getByText('You no longer have this home.')).toBeTruthy();
      fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
      await settled();
      expect(setUp()).toBeTruthy();
    });

    it('turns them off, or says that they are still on', async () => {
      await open(settingsOf({ ...LIVES_THERE, homes: [{ ...LIVES_THERE.homes[0], textOn: true, phone: '+19195551234' }] }));
      const off = () => fireEvent.click(screen.getByRole('button', { name: 'Turn off texts for 12 Lantern Way' }));
      off();
      await fail(http.expectOne(TEXTS), 429);
      expect(screen.getByText(/Texts are still on\. Too many requests/)).toBeTruthy();
      off();
      const request = http.expectOne(TEXTS);
      expect(request.request.body).toEqual({ smsOptIn: false, alertPhone: null });
      await answer(request, { smsOptIn: false, emailOptIn: true, alertPhone: '+19195551234' });
      expect(screen.getByText('By text: off')).toBeTruthy();
    });
  });
});
