import { TestBed } from '@angular/core/testing';
import { Router, ActivatedRouteSnapshot, RouterStateSnapshot } from '@angular/router';
import { provideRouter } from '@angular/router';
import { authGuard } from './auth.guard';
import { AuthService } from '../services/auth.service';

function runGuard(isLoggedIn: boolean, url = '/app') {
  const fakeAuth = { isLoggedIn: () => isLoggedIn } as Partial<AuthService>;
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      { provide: AuthService, useValue: fakeAuth },
    ],
  });
  return TestBed.runInInjectionContext(() =>
    authGuard({} as ActivatedRouteSnapshot, { url } as RouterStateSnapshot)
  );
}

describe('authGuard', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('returns true when user is logged in', () => {
    const result = runGuard(true);
    expect(result).toBeTrue();
  });

  it('returns UrlTree (redirect) when user is not logged in', () => {
    const result = runGuard(false);
    // UrlTree has a toString() method or is a UrlTree instance
    expect(result).toBeTruthy();
    expect(typeof result).not.toBe('boolean');
  });

  // 043 FR-010
  it('keeps the address of the notification settings, which every email links to', () => {
    expect(String(runGuard(false, '/app/account/notifications'))).toBe('/login?returnUrl=%2Fapp%2Faccount%2Fnotifications');
    TestBed.resetTestingModule();
    expect(String(runGuard(false, '/app/account/notifications/../password'))).toBe('/login');
  });

  // 034 US1-S2
  it('keeps the request of an AI app through sign-in, and nothing else', () => {
    expect(String(runGuard(false, '/connect?client_id=c&state=1'))).toBe('/login?returnUrl=%2Fconnect%3Fclient_id%3Dc%26state%3D1');
    TestBed.resetTestingModule();
    expect(String(runGuard(false, '/app/dashboard'))).toBe('/login');
  });
});
