import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { fireEvent, render, screen } from '@testing-library/angular';
import { until } from '../features/board/architectural/arc-testing';
import { CurrentUser } from '../core/models';
import { AccountMenuComponent } from './account-menu.component';

@Component({ standalone: true, template: '' })
class BlankComponent {}

// 042 FR-013, US2-AS1: the menu under the initials.
const user = { id: 'u', firstName: 'Maya', lastName: 'Okafor', email: 'maya@example.com', initials: 'MO', lastActiveMode: 'Resident', memberships: [] } as CurrentUser;

describe('AccountMenuComponent (042)', () => {
  const signOut = jasmine.createSpy('signOut');
  beforeEach(() => signOut.calls.reset());

  const setup = (companyArea = false) => render(AccountMenuComponent, {
    inputs: { user, companyArea }, on: { signOut }, providers: [provideRouter([{ path: '**', component: BlankComponent }])],
  });
  const button = () => screen.getByRole('button', { name: /Maya Okafor, your account$/ });
  const items = () => screen.getAllByRole('menuitem').map(i => i.textContent?.trim());

  it('offers Notification settings, Password and Sign out, and says whose account it is', async () => {
    await setup();
    expect(button().getAttribute('aria-expanded')).toBe('false');
    expect(screen.queryByRole('menu')).toBeNull();
    fireEvent.click(button());
    expect(button().getAttribute('aria-expanded')).toBe('true');
    expect(items()).toEqual(['Notification settings', 'Password', 'Sign out']);
    expect(screen.getByText('maya@example.com')).toBeTruthy();
    fireEvent.click(screen.getByRole('menuitem', { name: 'Sign out' }));
    expect(signOut).toHaveBeenCalledTimes(1);
  });

  for (const [area, name, address] of [
    [false, 'Password', '/app/account/password'], [true, 'Password', '/app/company/account/password'],
    [false, 'Notification settings', '/app/account/notifications'], [true, 'Notification settings', '/app/company/account/notifications'],   // 043 US1-AS9
  ] as const) {
    it(`opens ${name} at ${address}`, async () => {
      await setup(area);
      fireEvent.click(button());
      fireEvent.click(screen.getByRole('menuitem', { name }));
      await until(() => TestBed.inject(Router).url === address);
      expect(screen.queryByRole('menu')).toBeNull();
    });
  }

  it('works by keyboard', async () => {
    await setup();
    const key = (k: string) => fireEvent.keyDown(document.activeElement!, { key: k });
    button().focus();
    fireEvent.keyDown(button(), { key: 'ArrowDown' });
    const focused = (name: string) => until(() => document.activeElement?.textContent?.trim() === name);
    await focused('Notification settings');
    key('ArrowDown'); await focused('Password');
    key('End'); await focused('Sign out');
    key('ArrowDown'); await focused('Notification settings');
    key('ArrowUp'); await focused('Sign out');
    key('Home'); await focused('Notification settings');
    key('End'); await focused('Sign out');
    key('Escape');
    expect(screen.queryByRole('menu')).toBeNull();
    expect(document.activeElement).toBe(button());
  });

  it('closes on Tab, on its button and on a click elsewhere', async () => {
    const { fixture } = await setup();
    for (const close of [
      () => fireEvent.keyDown(screen.getByRole('menuitem', { name: 'Password' }), { key: 'Tab' }),
      () => fireEvent.click(button()),
      () => fireEvent.click(document.body),
    ]) {
      fireEvent.click(button());
      expect(screen.getByRole('menu')).toBeTruthy();
      close();
      fixture.detectChanges();
      expect(screen.queryByRole('menu')).toBeNull();
    }
  });
});
