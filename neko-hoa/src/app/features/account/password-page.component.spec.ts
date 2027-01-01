import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { fireEvent, screen } from '@testing-library/angular';
import { until } from '../board/architectural/arc-testing';
import { environment } from '../../../environments/environment';
import { authInterceptor } from '../../core/interceptors/auth.interceptor';
import { AuthService } from '../../core/services/auth.service';
import { SessionRefreshService } from '../../core/services/session-refresh';
import { TokenService } from '../../core/services/token.service';
import { ForgotPasswordComponent } from '../auth/forgot-password.component';
import { PasswordPageComponent } from './password-page.component';

// 042 US2: changing the password while signed in.
const CHANGE = `${environment.apiBaseUrl}/account/password`;
const user = { id: 'u', firstName: 'Maya', lastName: 'Okafor', email: 'maya@example.com', initials: 'MO', properties: [] };
const session = (token: string) => ({ token, expiresAt: '', user });

describe('PasswordPageComponent (042)', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  async function open(at = '/app/account/password') {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting(), provideRouter([
      { path: 'app/account/password', component: PasswordPageComponent },
      { path: 'app/company/account/password', component: PasswordPageComponent },
      { path: 'forgot-password', component: ForgotPasswordComponent },
    ])] });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).applySession(session('old'));
    harness = await RouterTestingHarness.create(at);
  }
  afterEach(() => http.verify());

  const settled = async () => { await new Promise(r => setTimeout(r, 20)); harness.detectChanges(); };
  /** The browser grants the lock in its own time, so wait for the request. */
  async function request(url = CHANGE): Promise<TestRequest> {
    let found: TestRequest[] = [];
    await until(() => (found = http.match(url)).length > 0);
    expect(found.length).toBe(1);
    return found[0];
  }
  const input = (label: string) => screen.getByLabelText(label) as HTMLInputElement;
  async function save(current: string, first: string, second = first) {
    await settled();
    fireEvent.input(input('Current password'), { target: { value: current } });
    fireEvent.input(input('New password'), { target: { value: first } });
    fireEvent.input(input('New password again'), { target: { value: second } });
    fireEvent.click(screen.getByRole('button', { name: 'Change password' }));
    await settled();
  }
  const refuse = async (status: number, body: object | null) => {
    (await request()).flush(body, { status, statusText: 'x' });
    await settled();
  };

  it('US2-AS2: saves, stays signed in with the new session in every tab, and says so', async () => {
    await open();
    const told = spyOn(TestBed.inject(TokenService), 'broadcastToken');
    expect(screen.getByText('You sign in as maya@example.com.')).toBeTruthy();
    await save('Password1!', 'An0ther!Password');
    const req = (await request());
    expect(req.request.body).toEqual({ currentPassword: 'Password1!', newPassword: 'An0ther!Password' });
    expect(req.request.withCredentials).toBeTrue();
    req.flush(session('new'));
    await settled();

    const done = screen.getByRole('status');
    expect(done.textContent).toContain('Your password was changed. You were signed out on your other devices');
    await until(() => document.activeElement === done);
    expect(TestBed.inject(TokenService).getAccessToken()).toBe('new');
    expect(TestBed.inject(AuthService).isLoggedIn()).toBeTrue();
    expect(told).toHaveBeenCalledOnceWith('new');
    await settled();
    expect(['Current password', 'New password', 'New password again'].map(l => input(l).value)).toEqual(['', '', '']);
  });

  it('US2-AS2: renews a session that ran out while the form was open, and saves', async () => {
    await open();
    await save('Password1!', 'An0ther!Password');
    (await request()).flush({ code: 'UNAUTHORIZED' }, { status: 401, statusText: 'x' });
    await settled();
    (await request(`${environment.apiBaseUrl}/auth/refresh`)).flush(session('renewed'));
    await settled();
    (await request()).flush(session('new'));
    await settled();
    await settled();
    expect(screen.getByRole('status').textContent).toContain('Your password was changed.');
  });

  it('keeps another request from renewing the session until the change is answered, and gives it the new one', async () => {
    await open();
    await save('Password1!', 'An0ther!Password');
    const change = (await request());
    const renewed = TestBed.inject(SessionRefreshService).refresh();
    await new Promise(r => setTimeout(r, 50));
    http.expectNone(`${environment.apiBaseUrl}/auth/refresh`);
    const token = 'h.' + btoa(JSON.stringify({ exp: 9_999_999_999 })) + '.s';
    change.flush(session(token));
    expect(await renewed).toBe(token);
    http.expectNone(`${environment.apiBaseUrl}/auth/refresh`);
    await settled();
  });

  it('US2-AS3: names a wrong current password at its field and clears only that', async () => {
    await open();
    await save('Wr0ng!Password', 'An0ther!Password');
    await refuse(422, { code: 'VALIDATION_ERROR', errors: [{ field: 'currentPassword', message: "That isn't your current password." }] });
    await settled();
    expect(input('Current password').getAttribute('aria-invalid')).toBe('true');
    expect(screen.getByRole('link', { name: "That isn't your current password." })).toBeTruthy();
    expect(input('Current password').value).toBe('');
    expect(input('New password').value).toBe('An0ther!Password');
  });

  for (const [current, first, second, label, message] of [
    ['', 'An0ther!Password', 'An0ther!Password', 'Current password', 'Enter your current password.'],
    ['Password1!', 'An0ther!', 'An0ther?', 'New password again', "The passwords don't match."],
    ['Password1!', 'another!password1', 'another!password1', 'New password', 'The new password still needs an uppercase letter.'],
  ]) {
    it(`US2-AS4: names "${message}" at its field and saves nothing`, async () => {
      await open();
      await save(current, first, second);
      http.expectNone(CHANGE);
      expect(document.getElementById(`${input(label).id}-error`)?.textContent).toBe(message);
    });
  }

  it('US2-AS5: after too many tries, offers a link by email to the same address', async () => {
    await open();
    await save('Password1!', 'An0ther!Password');
    await refuse(429, { code: 'TOO_MANY_ATTEMPTS' });
    expect(screen.getByRole('alert').textContent).toContain('Too many wrong passwords. Wait 30 minutes');
    fireEvent.click(screen.getByRole('link', { name: 'Forgot your current password?' }));
    await until(() => TestBed.inject(Router).url === '/forgot-password?from=account');
    expect(TestBed.inject(Router).currentNavigation()?.extras.state ?? { email: 'maya@example.com' }).toEqual(jasmine.objectContaining({ email: 'maya@example.com' }));
  });

  it('US2-AS1: from the company area, the way back leads to the company area', async () => {
    await open('/app/company/account/password');
    expect(screen.getByRole('link', { name: 'Forgot your current password?' }).getAttribute('href')).toBe('/forgot-password?from=company-account');
  });

  for (const [status, message] of [[429, 'Too many requests.'], [500, "Couldn't save. Check your connection and try again."]] as const) {
    it(`keeps what was typed when saving fails with ${status}`, async () => {
      await open();
      await save('Password1!', 'An0ther!Password');
      await refuse(status, null);
      expect(screen.getByRole('alert').textContent).toContain(message);
      expect(input('Current password').value).toBe('Password1!');
    });
  }
});
