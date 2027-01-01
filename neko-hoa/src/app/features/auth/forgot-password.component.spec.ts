import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { fireEvent, screen } from '@testing-library/angular';
import { until } from '../board/architectural/arc-testing';
import { environment } from '../../../environments/environment';
import { CompanySignInComponent } from './company-sign-in.component';
import { ForgotPasswordComponent } from './forgot-password.component';
import { LoginComponent } from './login.component';

// 042 US1: asking for a link.
const REQUEST = `${environment.apiBaseUrl}/account/password-reset/request`;

@Component({ standalone: true, template: '<h1>Password page</h1>' })
class PasswordStubComponent {}

describe('ForgotPasswordComponent (042)', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [
      provideHttpClient(), provideHttpClientTesting(),
      provideRouter([
        { path: 'login', component: LoginComponent },
        { path: 'company/sign-in', component: CompanySignInComponent },
        { path: 'forgot-password', component: ForgotPasswordComponent },
        { path: 'app/account/password', component: PasswordStubComponent },
        { path: 'app/company/account/password', component: PasswordStubComponent },
      ]),
    ] });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });
  afterEach(() => http.verify());

  const url = () => TestBed.inject(Router).url;
  const type = (email: string) => fireEvent.input(screen.getByLabelText('Email'), { target: { value: email } });
  const press = (name: string) => { fireEvent.click(screen.getByRole('button', { name })); harness.detectChanges(); };
  async function settled() { await new Promise(r => setTimeout(r)); harness.detectChanges(); }
  async function send(email: string) { type(email); press('Send the link'); await settled(); }

  for (const from of ['/login', '/company/sign-in']) {
    it(`US1-AS1: opens from ${from} and leads back there`, async () => {
      await harness.navigateByUrl(from);
      fireEvent.click(screen.getByRole('link', { name: 'Forgot password' }));
      await until(() => url().startsWith('/forgot-password'));
      harness.detectChanges();
      expect(screen.getByRole('heading', { level: 1, name: 'Forgot your password?' })).toBeTruthy();

      fireEvent.click(screen.getByRole('link', { name: 'Back to sign in' }));
      await until(() => url() === from);
    });
  }

  for (const [from, back] of [['account', '/app/account/password'], ['company-account', '/app/company/account/password']]) {
    it(`leads back to ${back}`, async () => {
      await harness.navigateByUrl(`/forgot-password?from=${from}`);
      fireEvent.click(screen.getByRole('link', { name: 'Back to Password' }));
      await until(() => url() === back);
    });
  }

  it('knows the address the Password page passes on', async () => {
    await harness.navigateByUrl('/login');
    await TestBed.inject(Router).navigateByUrl('/forgot-password', { state: { email: 'maya@example.com' } });
    history.replaceState({ email: 'maya@example.com' }, '');
    await TestBed.inject(Router).navigateByUrl('/login');
    history.replaceState({ email: 'maya@example.com' }, '');
    const component = TestBed.runInInjectionContext(() => TestBed.createComponent(ForgotPasswordComponent));
    component.detectChanges();
    expect(component.componentInstance.email).toBe('maya@example.com');
    history.replaceState(null, '');
  });

  it('US1-AS3: says the same for every address, and moves the focus to it', async () => {
    await harness.navigateByUrl('/forgot-password');
    await send('  maya@example.com ');
    const req = http.expectOne(REQUEST);
    expect(req.request.body).toEqual({ email: 'maya@example.com' });
    expect(screen.getByRole('button', { name: 'Sending…' })).toBeTruthy();
    req.flush({ status: 'if_eligible_a_link_was_sent' }, { status: 202, statusText: 'Accepted' });
    await settled();

    expect(screen.getByRole('status').textContent).toContain('If maya@example.com has an account, a link is on its way. It works for 1 hour.');
    const title = screen.getByRole('heading', { level: 1, name: 'Check your email' });
    await until(() => document.activeElement === title);
  });

  it('US1-AS4: names something that is not an email at its field and sends nothing', async () => {
    await harness.navigateByUrl('/forgot-password');
    await send('maya@');
    http.expectNone(REQUEST);
    expect(screen.getByLabelText('Email').getAttribute('aria-invalid')).toBe('true');
    expect(screen.getByRole('link', { name: 'Enter a valid email address.' })).toBeTruthy();
  });

  it('names an address the server refuses', async () => {
    await harness.navigateByUrl('/forgot-password');
    await send('a@b');
    http.expectOne(REQUEST).flush({ code: 'VALIDATION_ERROR' }, { status: 422, statusText: 'x' });
    await settled();
    expect(screen.getByLabelText('Email').getAttribute('aria-invalid')).toBe('true');
  });

  it('sends it again, and lets another address be typed', async () => {
    await harness.navigateByUrl('/forgot-password');
    await send('maya@example.com');
    http.expectOne(REQUEST).flush({});
    await settled();

    press('Send it again');
    await settled();
    http.expectOne(REQUEST).flush({}, { status: 429, statusText: 'x' });
    await settled();
    expect(screen.getByRole('alert').textContent).toContain('Too many requests. Wait a few minutes, then try again.');

    press('Use a different email');
    expect((screen.getByLabelText('Email') as HTMLInputElement)).toBeTruthy();
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('keeps the address when there is no connection', async () => {
    await harness.navigateByUrl('/forgot-password');
    await send('maya@example.com');
    http.expectOne(REQUEST).error(new ProgressEvent('offline'));
    await settled();
    expect(screen.getByRole('alert').textContent).toContain("Couldn't send the request. Check your connection and try again.");
    expect((screen.getByLabelText('Email') as HTMLInputElement).value).toBe('maya@example.com');
  });
});
