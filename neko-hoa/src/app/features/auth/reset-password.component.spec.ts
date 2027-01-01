import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { fireEvent, render, screen } from '@testing-library/angular';
import { until } from '../board/architectural/arc-testing';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/services/auth.service';
import { TokenService } from '../../core/services/token.service';
import { ResetPasswordComponent } from './reset-password.component';

// 042 US1: choosing a new password with a link.
const RESET = `${environment.apiBaseUrl}/account/password-reset`;
const GOOD = 'An0ther!Password';

describe('ResetPasswordComponent (042)', () => {
  let http: HttpTestingController;
  let startUrl: string;
  let fixture: Awaited<ReturnType<typeof render<ResetPasswordComponent>>>['fixture'];

  beforeEach(() => { localStorage.clear(); startUrl = location.pathname + location.search; });
  afterEach(() => { http.verify(); history.replaceState(null, '', startUrl); });

  async function open(hash = '#t=the-token') {
    history.replaceState(null, '', startUrl + hash);
    ({ fixture } = await render(ResetPasswordComponent, {
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }));
    http = TestBed.inject(HttpTestingController);
  }
  async function settled() { await new Promise(r => setTimeout(r)); fixture.detectChanges(); }
  const refuse = (url: string, status: number, code: string | null, extra = {}) =>
    http.expectOne(url).flush(code ? { code, ...extra } : null, { status, statusText: 'x' });
  async function openForm() {
    await open();
    http.expectOne(`${RESET}/check`).flush({ email: 'maya@example.com' });
    await settled();
  }
  async function save(first: string, second = first) {
    fireEvent.input(screen.getByLabelText('New password'), { target: { value: first } });
    fireEvent.input(screen.getByLabelText('New password again'), { target: { value: second } });
    fireEvent.click(screen.getByRole('button', { name: 'Save new password' }));
    await settled();
  }
  const title = (name: string) => screen.getByRole('heading', { level: 1, name });

  it('FR-004: takes the link out of the address bar, sends it only in the body, and sends no referrer', async () => {
    await open('#t=the-token');
    const check = http.expectOne(`${RESET}/check`);
    expect(location.hash).toBe('');
    expect(check.request.body).toEqual({ token: 'the-token' });
    expect(check.request.urlWithParams).not.toContain('the-token');
    expect(document.querySelector('meta[name=referrer]')?.getAttribute('content')).toBe('no-referrer');
    check.flush({ email: 'maya@example.com' });
    await settled();
    fixture.destroy();
    expect(document.querySelector('meta[name=referrer]')).toBeNull();
  });

  it('US1-AS5, AS12: names the account, saves, and leads to signing in', async () => {
    await openForm();
    expect(screen.getByText('maya@example.com', { selector: 'b' })).toBeTruthy();

    await save(GOOD);
    const req = http.expectOne(RESET);
    expect(req.request.body).toEqual({ token: 'the-token', newPassword: GOOD });
    expect(req.request.withCredentials).toBeTrue();
    expect(screen.getByRole('button', { name: 'Saving…' })).toBeTruthy();
    req.flush(null, { status: 204, statusText: 'x' });
    await settled();

    expect(screen.getByRole('status').textContent).toContain('Your password was changed. You were signed out on all your devices.');
    expect(screen.getByRole('link', { name: 'Sign in' }).getAttribute('href')).toBe('/login');
  });

  it('signs out the browser it was done in', async () => {
    await openForm();
    const auth = TestBed.inject(AuthService);
    auth.applySession({ token: 'h.e.s', expiresAt: '', user: { id: 'u', firstName: 'M', lastName: 'O', email: 'm@o', initials: 'MO', properties: [] } });
    const told = spyOn(TestBed.inject(TokenService), 'broadcastLogout');
    await save(GOOD);
    http.expectOne(RESET).flush(null);
    await settled();
    expect(auth.isLoggedIn()).toBeFalse();
    expect(told).toHaveBeenCalledTimes(1);
  });

  const broken: [string, number, string, string, string][] = [
    ['US1-AS6', 410, 'RESET_LINK_USED', "This link doesn't work any more", 'It was already used, or your password was changed after we sent it.'],
    ['US1-AS7', 410, 'RESET_LINK_EXPIRED', "This link doesn't work any more", 'It is more than 1 hour old.'],
    ['US1-AS8', 404, 'RESET_LINK_INVALID', "This link doesn't work", 'Open the link from your email again, or ask for a new one.'],
  ];
  for (const [scenario, status, code, heading, why] of broken) {
    it(`${scenario}, AS9: says why on opening, and offers a new link (${code})`, async () => {
      await open();
      refuse(`${RESET}/check`, status, code);
      await settled();
      expect(title(heading)).toBeTruthy();
      expect(screen.getByText(why)).toBeTruthy();
      expect(screen.queryByText('Your password was not changed.')).toBeNull();
      expect(screen.getByRole('link', { name: 'Send me a new link' }).getAttribute('href')).toBe('/forgot-password');
      await until(() => document.activeElement === title(heading));
    });

    it(`${scenario}, AS9: says on saving that the password was not changed (${code})`, async () => {
      await openForm();
      await save(GOOD);
      refuse(RESET, status, code);
      await settled();
      expect(screen.getByText(why)).toBeTruthy();
      expect(screen.getByText('Your password was not changed.')).toBeTruthy();
    });
  }

  it('US1-AS8: an address without a link, as after a reload, asks for nothing', async () => {
    await open('');
    await settled();
    http.expectNone(`${RESET}/check`);
    expect(title("This link doesn't work")).toBeTruthy();
  });

  for (const [first, second, field, message] of [
    ['', '', 'New password', 'Enter a new password.'],
    ['short', 'short', 'New password', 'The new password still needs at least 8 characters, an uppercase letter, a number, and a symbol.'],
    [GOOD, 'An0ther!Passwort', 'New password again', "The passwords don't match."],
  ]) {
    it(`US1-AS10: names "${message}" at its field and saves nothing`, async () => {
      await openForm();
      await save(first, second);
      http.expectNone(RESET);
      const input = screen.getByLabelText(field);
      expect(input.getAttribute('aria-invalid')).toBe('true');
      expect(document.getElementById(`${input.id}-error`)?.textContent).toBe(message);
      expect(screen.getByRole('link', { name: message })).toBeTruthy();
    });
  }

  it("US1-AS10: shows the server's own problem with a password, and the form still works", async () => {
    await openForm();
    await save(GOOD);
    refuse(RESET, 422, 'VALIDATION_ERROR', { message: 'Passwords must have a digit.' });
    await settled();
    expect(screen.getByRole('link', { name: 'Passwords must have a digit.' })).toBeTruthy();
    await save(GOOD);
    http.expectOne(RESET).flush(null);
  });

  for (const [status, message] of [[429, 'Too many requests. Wait a few minutes, then try again.'], [500, "Couldn't save. Check your connection and try again."]] as const) {
    it(`keeps what was typed when saving fails with ${status}`, async () => {
      await openForm();
      await save(GOOD);
      refuse(RESET, status, null);
      await settled();
      expect(screen.getByRole('alert').textContent).toContain(message);
      expect((screen.getByLabelText('New password') as HTMLInputElement).value).toBe(GOOD);
    });
  }

  for (const [status, message] of [[429, 'Too many requests.'], [500, "Couldn't check your link."]] as const) {
    it(`can check the link again after ${status}`, async () => {
      await open();
      refuse(`${RESET}/check`, status, null);
      await settled();
      expect(screen.getByRole('alert').textContent).toContain(message);
      fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
      http.expectOne(`${RESET}/check`).flush({ email: 'maya@example.com' });
      await settled();
      expect(screen.getByLabelText('New password')).toBeTruthy();
    });
  }

  it('takes another link opened in the same tab, and ignores the answer about the first', async () => {
    await open();
    const first = http.expectOne(`${RESET}/check`);
    history.replaceState(null, '', `${startUrl}#t=second`);
    fireEvent(window, new HashChangeEvent('hashchange'));
    const second = http.expectOne(`${RESET}/check`);
    expect(second.request.body).toEqual({ token: 'second' });
    first.flush({ email: 'first@example.com' });
    second.flush({ email: 'second@example.com' });
    await settled();
    expect(screen.getByText('second@example.com', { selector: 'b' })).toBeTruthy();
  });

  it('shows and hides what was typed', async () => {
    await openForm();
    const input = screen.getByLabelText('New password') as HTMLInputElement;
    expect(input.type).toBe('password');
    fireEvent.click(screen.getByLabelText('Show passwords'));
    fixture.detectChanges();
    expect(input.type).toBe('text');
    expect((screen.getByLabelText('New password again') as HTMLInputElement).type).toBe('text');
  });
});
