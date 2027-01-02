import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { fireEvent, render, screen } from '@testing-library/angular';
import { environment } from '../../../environments/environment';
import { UnsubscribeComponent } from './unsubscribe.component';

// 043 US4: turning a kind of email off with the link in it.
const OFF = `${environment.apiBaseUrl}/notifications/unsubscribe`;
const ABOUT = { type: 'announcements', label: 'Announcements', place: 'Willow Bend', on: true };

describe('UnsubscribeComponent (043)', () => {
  let http: HttpTestingController;
  let startUrl: string;
  let fixture: Awaited<ReturnType<typeof render<UnsubscribeComponent>>>['fixture'];

  beforeEach(() => { startUrl = location.pathname + location.search; });
  afterEach(() => { http.verify(); history.replaceState(null, '', startUrl); });

  async function open(hash = '#t=the-token') {
    history.replaceState(null, '', startUrl + hash);
    ({ fixture } = await render(UnsubscribeComponent, { providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] }));
    http = TestBed.inject(HttpTestingController);
  }
  async function settled() { await new Promise(r => setTimeout(r)); fixture.detectChanges(); }
  async function answer(url: string, body: object) { http.expectOne(url).flush(body); await settled(); }
  async function refuse(url: string, status = 0, code = '') {
    const request = http.expectOne(url);
    if (status) request.flush({ code }, { status, statusText: 'x' });
    else request.error(new ProgressEvent('error'));
    await settled();
  }
  async function openWorking() { await open(); await answer(`${OFF}/check`, ABOUT); }
  const title = (name: string) => expect(screen.getByRole('heading', { level: 1, name })).toBeTruthy();
  const press = async (name: string) => { fireEvent.click(screen.getByRole('button', { name })); await settled(); };
  const toSettings = () => screen.getByRole('link', { name: 'See all your notification settings' }).getAttribute('href');

  it('takes the link out of the address bar, sends it only in the body, and sends no referrer', async () => {
    await open();
    expect(location.hash).toBe('');
    title('Checking your link');
    const check = http.expectOne(`${OFF}/check`);
    expect(check.request.body).toEqual({ token: 'the-token' });
    expect(document.querySelector('meta[name=referrer]')?.getAttribute('content')).toBe('no-referrer');
    check.flush(ABOUT);
    await settled();
    fixture.destroy();
    expect(document.querySelector('meta[name=referrer]')).toBeNull();
  });

  it('US4-AS3, US4-AS4: says what it is about, and turns it off only when asked to', async () => {
    await openWorking();
    title('Turn off these emails?');
    expect(screen.getByText('Announcements')).toBeTruthy();
    expect(screen.getByText('Willow Bend')).toBeTruthy();
    http.expectNone(OFF);

    await press('Turn off these emails');
    expect(screen.getByRole('button', { name: 'Turning off…' })).toBeTruthy();
    await press('Turning off…');   // one request, however often it is pressed
    const off = http.expectOne(OFF);
    expect(off.request.body).toEqual({ token: 'the-token' });
    off.flush({ ...ABOUT, on: false });
    await settled();
    title('These emails are off');
    await settled();
    expect(document.activeElement?.textContent).toBe('These emails are off');
    expect(toSettings()).toBe('/app/account/notifications');
  });

  it('says so when they were already off', async () => {
    await open();
    await answer(`${OFF}/check`, { ...ABOUT, on: false });
    title('These emails are already off');
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('US4-AS5: a link that doesn’t work leads to the settings', async () => {
    await open();
    await refuse(`${OFF}/check`, 404, 'UNSUBSCRIBE_LINK_INVALID');
    title("This link doesn't work");
    expect(toSettings()).toBe('/app/account/notifications');
  });

  it('US4-AS5: without a link, it asks for the one in the email', async () => {
    await open('');
    await settled();
    title("This link doesn't work");
  });

  it('offers to try again when the link can’t be checked', async () => {
    await open();
    await refuse(`${OFF}/check`);
    title("Couldn't check your link");
    await press('Try again');
    await refuse(`${OFF}/check`, 429);
    expect(screen.getByText(/Too many requests/)).toBeTruthy();
    await press('Try again');
    await answer(`${OFF}/check`, ABOUT);
    title('Turn off these emails?');
  });

  it('says that nothing was turned off when saving fails', async () => {
    await openWorking();
    await press('Turn off these emails');
    await refuse(OFF);
    title('Turn off these emails?');
    expect(screen.getByRole('alert').textContent).toContain("Couldn't turn them off.");
    await press('Turn off these emails');
    await refuse(OFF, 404, 'UNSUBSCRIBE_LINK_INVALID');
    title("This link doesn't work");
  });

  it('opens another link in the same tab', async () => {
    await openWorking();
    history.replaceState(null, '', startUrl + '#t=another');
    window.dispatchEvent(new HashChangeEvent('hashchange'));
    await settled();
    const check = http.expectOne(`${OFF}/check`);
    expect(check.request.body).toEqual({ token: 'another' });
    check.flush({ ...ABOUT, label: 'Events' });
    await settled();
    expect(screen.getByText('Events')).toBeTruthy();
  });
});
