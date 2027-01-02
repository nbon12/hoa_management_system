import { provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { CommunitySettings, CommunitySetup, SetupStep } from '../../core/services/community-settings.service';
import { HomesService } from '../../core/services/homes.service';
import { HALF_SET_UP, MANAGER_CAN, NOT_SET_UP, settings } from '../../../storybook/company-fixtures';
import { until } from '../board/architectural/arc-testing';
import { CommunitySettingsContext, SettingsMode } from './community-settings-context';
import { SetupListComponent } from './setup-list.component';

// 030 FR-029a: the set-up list of a community that isn't live yet.
describe('SetupListComponent (030 FR-029a)', () => {
  let ctx: CommunitySettingsContext;
  let homes: jasmine.SpyObj<HomesService>;

  async function setup(over: Partial<CommunitySetup> | null, can: Partial<CommunitySettings['can']> = {}, mode: SettingsMode = 'company') {
    homes = jasmine.createSpyObj<HomesService>('HomesService', ['ownerInvitations', 'inviteOwners']);
    ctx = new CommunitySettingsContext();
    ctx.mode.set(mode);
    ctx.settings.set(settings({
      id: 'c-cp', communityName: 'Cedar Point', status: over ? 'Onboarding' : 'Active', setup: over ? { ...HALF_SET_UP, ...over } : null,
    }, { activate: { allowed: true, reasonCode: null }, ...can }));
    return render(SetupListComponent, {
      providers: [provideRouter([]), { provide: CommunitySettingsContext, useValue: ctx }, { provide: HomesService, useValue: homes }],
    });
  }

  const item = (step: SetupStep) => document.querySelector<HTMLElement>(`[data-step="${step}"]`)!;
  const states = () => Array.from(document.querySelectorAll('[data-step] .sl__name')).map(e => e.textContent!.replace(/\s+/g, ' ').trim());

  it('shows what is done, and that two owners can be invited next (US5-S10)', async () => {
    await setup({ homes: 3, ownersToInvite: 2, homesWithPeople: 1, homesCharged: 3, monthlyTotal: 555 });
    expect(screen.getByRole('heading', { name: 'Set up Cedar Point' })).toBeTruthy();
    expect(states()).toEqual(['Appoint a manager, Done', 'Add homes, Done', 'Invite residents, Next', 'Check dues and late fees, Done', 'Mark it Active, To do']);
    expect(item('invite-residents').textContent).toContain('2 owners have an email address and no invitation.');
    expect(within(item('invite-residents')).getByRole('button', { name: 'Invite owners' }).classList).toContain('btn--primary');
    expect(item('check-dues').textContent).toContain('3 homes are charged $555.00 a month in total');
  });

  it('starts with appointing a manager, and Mark Active is disabled with the reason (US5-S11)', async () => {
    await setup(NOT_SET_UP, { activate: { allowed: false, reasonCode: 'NO_ACTIVE_MANAGER' } });
    expect(states()[0]).toBe('Appoint a manager, Next');
    const appoint = within(item('appoint-manager')).getByRole('link', { name: 'Appoint a manager' });
    expect(appoint.getAttribute('href')).toBe('/app/company/communities/c-cp/settings/managers-and-memberships');
    expect(within(item('add-homes')).getByRole('link', { name: 'Add homes' }).getAttribute('href')).toBe('/app/company/communities/c-cp/settings/homes');
    const mark = screen.getByRole('button', { name: 'Mark Active' });
    expect(mark.getAttribute('aria-disabled')).toBe('true');
    expect(document.getElementById(mark.getAttribute('aria-describedby')!)!.textContent).toContain('It needs a Community Manager with no end date.');
    fireEvent.click(mark);
    expect(ctx.lifecycleRequest()).toBeNull();
  });

  it('a Company Administrator marks it Active when that is next', async () => {
    await setup({ next: 'mark-active', done: ['appoint-manager', 'add-homes', 'invite-residents', 'check-dues'], ownersToInvite: 0, homesWithPeople: 80 });
    expect(item('invite-residents').textContent).toContain('80 of 88 homes have a resident or an invitation.');
    const mark = screen.getByRole('button', { name: 'Mark Active' });
    expect(mark.classList).toContain('btn--primary');
    fireEvent.click(mark);
    expect(ctx.lifecycleRequest()?.action).toBe('activate');
  });

  it('tells a Community Manager that a Company Administrator marks it Active, with no button (US5-S12)', async () => {
    await setup({}, MANAGER_CAN, 'board');
    expect(screen.queryByRole('button', { name: 'Mark Active' })).toBeNull();
    expect(item('mark-active').textContent).toContain('A Company Administrator does this.');
    expect(within(item('check-dues')).getByRole('link', { name: 'Dues and late fees' }).getAttribute('href')).toBe('/app/board/settings/dues');
  });

  it('is gone once the community is live (US5-S13)', async () => {
    const r = await setup(null);
    expect(r.fixture.nativeElement.textContent.trim()).toBe('');
  });

  it('invites the owners after asking, and reads the list again', async () => {
    const r = await setup({});
    const reload = spyOn(ctx, 'reload').and.resolveTo();
    homes.ownerInvitations.and.resolveTo({ ready: 9, noEmail: 0, sendsNow: false });
    homes.inviteOwners.and.resolveTo({ invited: 9, leftOut: [], next: null });
    fireEvent.click(screen.getByRole('button', { name: 'Invite owners' }));
    await until(() => homes.ownerInvitations.calls.count() === 1);
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    const dialog = screen.getByRole('dialog', { name: 'Invite 9 owners?' });
    expect(dialog.textContent).toContain('They are emailed when Cedar Point is marked Active.');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Invite owners' }));
    await until(() => reload.calls.count() > 0);
    expect(homes.inviteOwners).toHaveBeenCalled();
  });

  it('points to the homes or the residents when no owner can be invited', async () => {
    await setup({ ownersToInvite: 0, homesWithPeople: 0 });
    expect(item('invite-residents').textContent).toContain('No owner has an email address.');
    expect(within(item('invite-residents')).getByRole('link', { name: 'Invite a resident' }).getAttribute('href')).toBe('/app/company/communities/c-cp/settings/residents');
  });
});
