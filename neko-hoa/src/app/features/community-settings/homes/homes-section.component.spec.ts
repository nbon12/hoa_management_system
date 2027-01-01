import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { CommunitySettingsService } from '../../../core/services/community-settings.service';
import { ToastService } from '../../../core/services/toast.service';
import { HomesPage, HomesService } from '../../../core/services/homes.service';
import { SEARCH_PAUSE_MS } from '../../../shared/patterns/list-table.component';
import { SAKURA, contextFor, refused } from '../../../../storybook/company-fixtures';
import { HOMES, NO_HOMES, RETIRED, homesPage } from '../../../../storybook/homes-fixtures';
import { CommunitySettingsContext, SettingsMode } from '../community-settings-context';
import { HomesSectionComponent } from './homes-section.component';

describe('HomesSectionComponent (038 US1)', () => {
  let svc: jasmine.SpyObj<HomesService>;
  let settings: jasmine.SpyObj<CommunitySettingsService>;
  afterEach(() => TestBed.inject(ToastService).clear());

  async function open(result: HomesPage | Error | object, mode: SettingsMode = 'company') {
    svc = jasmine.createSpyObj<HomesService>('HomesService', ['list', 'ownerInvitations', 'bringBack']);
    settings = jasmine.createSpyObj<CommunitySettingsService>('CommunitySettingsService', ['inviteResident']);
    if ('items' in result) svc.list.and.resolveTo(result as HomesPage);
    else svc.list.and.rejectWith(result);
    const r = await render(HomesSectionComponent, {
      providers: [provideRouter([]), { provide: HomesService, useValue: svc }, { provide: CommunitySettingsService, useValue: settings }, { provide: CommunitySettingsContext, useValue: contextFor(SAKURA, mode) }],
    });
    await settle(r);
    return r;
  }
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
  }
  const rowOf = (address: string) => screen.getByRole('link', { name: address }).closest('tr')!;

  it('US1-AS1: says the community has no homes, and offers to import or add them', async () => {
    const { container } = await open(NO_HOMES);

    expect(screen.getByText('Sakura Heights has no homes yet.')).toBeTruthy();
    expect(within(container as HTMLElement).getAllByRole('link').map(a => [a.textContent, a.getAttribute('href')])).toEqual([
      ['Import homes', '/app/company/communities/c-sh/settings/homes/import'], ['Add a home', '/app/company/communities/c-sh/settings/homes/new'],
    ]);
    expect(screen.queryByRole('searchbox')).toBeNull();
  });

  it('US1-AS3: shows each home with its owner, dues, due day and access, and the counts', async () => {
    await open(homesPage());

    expect(svc.list).toHaveBeenCalledOnceWith('c-sh', { filter: 'current', search: '', sort: 'address', dir: 'asc', offset: 0 });
    expect(screen.getByText('Showing 1–25 of 142')).toBeTruthy();
    for (const label of ['Current · 142', 'No resident · 9', 'Invited · 21', 'Retired · 3']) expect(screen.getByRole('button', { name: label })).toBeTruthy();
    const harbor = rowOf('3 Harbor Court, Unit B');
    for (const text of ['office@juniper.example.com', '$1,240.00', '15', 'Has access']) expect(within(harbor).getByText(text)).toBeTruthy();
    expect(harbor.textContent).toContain('Juniper Holdings LLC');
    expect(within(rowOf('14 Lantern Way')).getByText('Invited')).toBeTruthy();
    expect(within(rowOf('16 Lantern Way')).getByText('No resident')).toBeTruthy();
    expect(within(rowOf('18 Lantern Way')).getByText('No email')).toBeTruthy();
    expect(within(rowOf('22 Lantern Way')).getByText('Invitation expired')).toBeTruthy();
  });

  it('US1-AS4: searches, filters, sorts and pages on the server, starting again at the first page', async () => {
    const r = await open(homesPage());
    const last = () => svc.list.calls.mostRecent().args[1];

    fireEvent.click(screen.getByRole('button', { name: 'Page 2' }));
    expect(last()?.offset).toBe(25);
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Invited · 21' }));
    expect(last()).toEqual({ filter: 'invited', search: '', sort: 'address', dir: 'asc', offset: 0 });
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Owner' }));
    expect(last()).toEqual({ filter: 'invited', search: '', sort: 'owner', dir: 'asc', offset: 0 });

    fireEvent.input(screen.getByRole('searchbox', { name: 'Search homes' }), { target: { value: 'maya' } });
    await new Promise(done => setTimeout(done, SEARCH_PAUSE_MS + 50));
    expect(last()?.search).toBe('maya');

    svc.list.and.resolveTo(homesPage([], { total: 0 }));
    void r.fixture.componentInstance.load();
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Clear search and filters' }));
    expect(last()).toEqual({ filter: 'current', search: '', sort: 'owner', dir: 'asc', offset: 0 });
  });

  it('opens a home, and the new home form, at board mode\'s addresses', async () => {
    await open(homesPage(), 'board');

    expect(screen.getByRole('link', { name: '12 Lantern Way' }).getAttribute('href')).toBe('/app/board/settings/homes/h12');
    expect(screen.getByRole('link', { name: 'Add a home' }).getAttribute('href')).toBe('/app/board/settings/homes/new');
  });

  it('US1-AS10: an archived community\'s homes are listed with nothing to change', async () => {
    await open(homesPage(HOMES.slice(0, 2), { canWrite: false }));

    expect(screen.getByRole('link', { name: '12 Lantern Way' })).toBeTruthy();
    expect(screen.queryByRole('link', { name: 'Add a home' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Import homes' })).toBeNull();
    expect(screen.queryByRole('button', { name: /^Invite (owner|again)/ })).toBeNull();
    expect(screen.queryByRole('columnheader', { name: 'Actions' })).toBeNull();
  });

  it('US3-AS5, US3-AS6: offers each home its next step, and refreshes once its owner is invited', async () => {
    const r = await open(homesPage());
    const step = (address: string) => within(rowOf(address)).getAllByRole('cell').at(-1)!.textContent!.replace('Actions', '').trim();
    expect(['12 Lantern Way', '14 Lantern Way', '16 Lantern Way', '18 Lantern Way', '22 Lantern Way'].map(step)).toEqual(['', '', 'Invite owner', 'Add email', 'Invite again']);
    expect(screen.getByRole('link', { name: 'Add email, 18 Lantern Way' }).getAttribute('href')).toBe('/app/company/communities/c-sh/settings/homes/h18?field=ownerEmail');

    fireEvent.click(screen.getByRole('button', { name: 'Invite again, 22 Lantern Way' }));
    r.fixture.detectChanges();
    settings.inviteResident.and.resolveTo({ invitationId: 'i', state: 'Pending', expiresAt: null });
    fireEvent.click(within(screen.getByRole('dialog', { name: 'Invite the owner of 22 Lantern Way?' })).getByRole('button', { name: 'Invite owner' }));
    await settle(r);

    expect(settings.inviteResident).toHaveBeenCalledOnceWith('c-sh', 'h22', 'grace@example.com');
    expect(TestBed.inject(ToastService).toasts().map(t => t.message)).toEqual(['Grace Adeyemi was invited.']);
    expect(svc.list).toHaveBeenCalledTimes(2);
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('US3-AS2: "Invite owners" asks who would be invited', async () => {
    const r = await open(homesPage());
    svc.ownerInvitations.and.resolveTo({ ready: 7, noEmail: 2, sendsNow: true });
    fireEvent.click(screen.getByRole('button', { name: 'Invite owners' }));
    await settle(r);
    expect(svc.ownerInvitations).toHaveBeenCalledOnceWith('c-sh');
    expect(screen.getByRole('dialog', { name: 'Invite 7 owners?' })).toBeTruthy();
  });

  it('offers no invitations when every home has a resident', async () => {
    await open(homesPage(HOMES.slice(0, 1), { counts: { current: 1, noResident: 0, invited: 0, retired: 0 } }));
    expect(screen.queryByRole('button', { name: 'Invite owners' })).toBeNull();
  });

  it('marks a retired home, whatever its access', async () => {
    await open(homesPage([RETIRED]));
    expect(within(rowOf('20 Lantern Way')).getByText('Retired')).toBeTruthy();
  });

  it('US4-AS5: brings a retired home back once confirmed, and refreshes', async () => {
    const r = await open(homesPage([RETIRED]));
    svc.bringBack.and.resolveTo(HOMES[2]);
    fireEvent.click(screen.getByRole('button', { name: 'Bring back 20 Lantern Way' }));
    r.fixture.detectChanges();
    expect(svc.bringBack).not.toHaveBeenCalled();
    fireEvent.click(within(screen.getByRole('dialog', { name: 'Bring back 20 Lantern Way?' })).getByRole('button', { name: 'Bring back' }));
    await settle(r);
    expect(svc.bringBack).toHaveBeenCalledOnceWith('c-sh', 'h20');
    expect(TestBed.inject(ToastService).toasts().map(t => t.message)).toEqual(['20 Lantern Way is a current home again.']);
    expect(svc.list).toHaveBeenCalledTimes(2);
  });

  it('US1-AS9: says plainly that the list isn\'t theirs to see', async () => {
    await open(refused(403, 'FORBIDDEN'));
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });

  it('offers to try again when the list couldn\'t load', async () => {
    const r = await open(new Error('offline'));
    svc.list.and.resolveTo(homesPage());

    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await settle(r);

    expect(screen.getByRole('link', { name: '12 Lantern Way' })).toBeTruthy();
  });

  it('shows the answer to the last question only', async () => {
    const r = await open(homesPage());
    let answerFirst!: (p: HomesPage) => void;
    svc.list.and.returnValues(new Promise(done => { answerFirst = done; }), Promise.resolve(homesPage([HOMES[1]])));

    void r.fixture.componentInstance.load();
    void r.fixture.componentInstance.load();
    await settle(r);
    answerFirst(homesPage([HOMES[0]]));
    await settle(r);

    expect(r.fixture.componentInstance.rows()).toEqual([HOMES[1]]);
  });
});
