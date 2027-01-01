import { Router, provideRouter } from '@angular/router';
import { RenderResult, fireEvent, render, screen, within } from '@testing-library/angular';
import { AuthService } from '../../../core/services/auth.service';
import { ArchitecturalService } from '../../../core/services/architectural.service';
import { BoardService, CommunityOverview, MetricDescriptor, MetricSurface } from '../../../core/services/board.service';
import { authServiceStub, refused } from '../../../../storybook/company-fixtures';
import { ROSA, balancesRoute } from '../../../../storybook/balances-fixtures';
import { ACCOUNTANT, FOR_ACCOUNTANTS, INCOMPLETE, NO_HOMES, NUMBERS, PARTIAL, QUIET, overview, pageOf } from '../../../../storybook/board-home-fixtures';
import { MORGAN } from '../../../../storybook/posts-fixtures';
import { CommunityHomeComponent } from './community-home.component';

describe('CommunityHomeComponent (044)', () => {
  let board: jasmine.SpyObj<BoardService>;
  let navigate: jasmine.Spy;

  interface Setup { numbers?: Record<MetricSurface, MetricDescriptor[]>; about?: CommunityOverview | object; user?: typeof ROSA; fails?: MetricSurface }
  async function open({ numbers = NUMBERS, about = overview(), user = ROSA, fails }: Setup = {}) {
    board = jasmine.createSpyObj<BoardService>('BoardService', ['getOverview', 'getMetrics']);
    if ('communityName' in about) board.getOverview.and.resolveTo(about as CommunityOverview); else board.getOverview.and.rejectWith(about);
    board.getMetrics.and.callFake(async (_, surface) => {
      if (surface === fails) throw new Error('offline');
      return pageOf(numbers[surface]);
    });
    const r = await render(CommunityHomeComponent, {
      providers: [
        provideRouter([]), balancesRoute(), { provide: BoardService, useValue: board }, { provide: AuthService, useValue: authServiceStub(user) },
        { provide: ArchitecturalService, useValue: { list: () => Promise.resolve({ items: [], total: 0, limit: 25, offset: 0, counts: { open: 0, closed: 0, awaitingMyVote: 0 } }) } },
      ],
      configureTestBed: bed => { navigate = spyOn(bed.inject(Router), 'navigate').and.resolveTo(true); },
    });
    await settle(r);
    return r;
  }
  async function settle(r: RenderResult<unknown>) {
    // The details come first, then the sections they make room for.
    for (let i = 0; i < 2; i++) { await r.fixture.whenStable(); r.fixture.detectChanges(); }
  }
  const section = (name: string) => screen.getByRole('region', { name });
  const headings = () => screen.getAllByRole('heading').map(h => h.textContent!.trim());
  /** Label, detail and value, as one line each. */
  const row = (name: string) => within(section(name)).getAllByRole('row').slice(1).map(r => {
    const head = within(r).getByRole('rowheader');
    const detail = head.querySelector('p')?.textContent ?? '';
    return [[head.textContent!.replace(detail, '').trim(), detail].filter(Boolean).join(' '), within(r).getAllByRole('cell')[0].textContent!.trim()];
  });

  it('US1-AS1, FR-001: shows what is waiting first, and each number leads to its page', async () => {
    await open({ user: MORGAN });

    expect(headings()).toEqual(['Sakura Heights', 'Needs your vote', 'Needs attention', 'Community numbers', 'Done in the last 30 days', 'About this community']);
    const tiles = within(section('Needs attention')).getAllByRole('listitem').map(t => [
      t.querySelector('.metric-head span')!.textContent, t.querySelector('b')!.textContent, t.querySelector('p')?.textContent, within(t).getByRole('link').textContent,
      within(t).getByRole('link').getAttribute('href')]);
    expect(tiles).toEqual([
      ['Overdue violations', '1', undefined, 'See violations', '/app/board/violations'],
      ['Reported fixed by the owner', '2', undefined, 'See violations', '/app/board/violations'],
      ['Open applications', '2', 'The earliest is due Jan 5, 2027', 'See applications', '/app/board/architectural'],
      ['Homes that owe money', '3', '$1,025.00 in total', 'See balances', '/app/board/balances'],
    ]);
    expect(board.getMetrics.calls.allArgs()).toEqual([['c-sh', 'CommunityHomeHero'], ['c-sh', 'CommunityMetrics'], ['c-sh', 'WorkProcessed']]);
    expect(screen.queryByText('Nothing is waiting.')).toBeNull();
  });

  it('US1-AS2, US2-AS10: an Accountant sees only what the API sends, and nothing to vote on', async () => {
    await open({ user: ACCOUNTANT, numbers: FOR_ACCOUNTANTS });
    expect(screen.queryByText('Needs your vote')).toBeNull();
    expect(screen.queryByText(/violations|applications/i)).toBeNull();
    expect(within(section('Needs attention')).getAllByRole('listitem').length).toBe(1);
    const [tile] = within(section('Needs attention')).getAllByRole('listitem');
    expect([tile.querySelector('.metric-head span')!.textContent, tile.querySelector('b')!.textContent, tile.querySelector('p')?.textContent])
      .toEqual(['Homes that owe money', '3', '$1,025.00 in total']);
    expect(row('Community numbers')).toEqual([
      ['Dues collected this month January: $25,040.00 of $26,085.00', '96%'], ['Dues collected last month December: $25,900.00 of $26,085.00', '99%'],
      ['Homes more than 30 days late 2 of 141 homes · $1,005.00', '1%'], ['Homes more than 60 days late 1 of 141 homes · $370.00', 'Under 1%'],
      ['Homes on autopay 86 of 141 homes', '61%'], ['Homes with a resident account 112 of 141 homes', '79%']]);
    expect(row('Done in the last 30 days')).toEqual([['Payments received', '128'], ['Late fees charged', '3'], ['Announcements published', '2']]);
  });

  it('US1-AS3: says that nothing is waiting, with the zeros', async () => {
    await open({ numbers: QUIET });
    expect(screen.getByText('Nothing is waiting.')).toBeTruthy();
    expect(within(section('Needs attention')).getAllByText('0').length).toBe(4);
  });

  it("US1-AS3: doesn't say so while one of them isn't known", async () => {
    const [first, ...others] = QUIET.CommunityHomeHero;
    await open({ numbers: { ...QUIET, CommunityHomeHero: [{ ...first, value: 'Not available', status: 'Unavailable', detail: 'Something went wrong. Try again later.' }, ...others] } });
    expect(screen.queryByText('Nothing is waiting.')).toBeNull();
    expect(within(section('Needs attention')).getByText('Not available')).toBeTruthy();
  });

  it('US1-AS5: opens the community named in the address, not the first one I serve in', async () => {
    const first = { ...ROSA.memberships![0], communityId: 'c-kr', communityName: 'Keystone Ridge' };
    await open({ user: { ...ROSA, memberships: [first, ...ROSA.memberships!] } });
    expect(board.getOverview).toHaveBeenCalledOnceWith('c-sh');
    expect(board.getMetrics.calls.allArgs().map(([community]) => community)).toEqual(['c-sh', 'c-sh', 'c-sh']);
  });

  it('US1-AS5: asks for a community when none is chosen', async () => {
    const r = await open({ user: { ...ROSA, memberships: [] } });
    expect(navigate).toHaveBeenCalledWith(['/app/board/communities']);
    expect(board.getOverview).not.toHaveBeenCalled();
    r.fixture.destroy();
  });

  it('US2-AS1 to US2-AS4: shows each number with its detail', async () => {
    await open();
    expect(row('Community numbers')).toEqual([
      ['Dues collected this month January: $25,040.00 of $26,085.00', '96%'], ['Dues collected last month December: $25,900.00 of $26,085.00', '99%'],
      ['Homes more than 30 days late 2 of 141 homes · $1,005.00', '1%'], ['Homes more than 60 days late 1 of 141 homes · $370.00', 'Under 1%'],
      ['Homes on autopay 86 of 141 homes', '61%'], ['Homes with a resident account 112 of 141 homes', '79%'], ['Open violations', '4']]);
    expect(row('Done in the last 30 days')).toEqual([['Payments received', '128'], ['Late fees charged', '3'], ['Violations recorded', '2'],
      ['Violations closed', '4'], ['Applications decided', '1'], ['Announcements published', '2']]);
    expect(screen.getByRole('link', { name: 'Homes more than 30 days late' }).getAttribute('href')).toBe('/app/board/balances');
  });

  it("US2-AS5, US2-AS6: a number that isn't available says why, and the others still show", async () => {
    await open({ numbers: PARTIAL });
    const rows = row('Community numbers');
    expect(rows[0]).toEqual(['Dues collected this month No dues were charged for January.', 'Not available']);
    expect(rows[4]).toEqual(['Homes on autopay Something went wrong. Try again later.', 'Not available']);
    expect(rows.filter(([, value]) => value !== 'Not available').length).toBe(5);
  });

  it('US2-AS7: a section that fails can be tried again, and the rest still works', async () => {
    const r = await open({ fails: 'CommunityMetrics' });
    const numbers = section('Community numbers');
    expect(within(numbers).getByRole('alert').textContent).toContain("Couldn't load community numbers.");
    expect(within(numbers).queryByText(/no community numbers/i)).toBeNull();
    expect(row('Done in the last 30 days').length).toBe(6);
    expect(within(section('Needs attention')).getAllByRole('listitem').length).toBe(4);

    board.getMetrics.and.resolveTo(pageOf(NUMBERS.CommunityMetrics));
    fireEvent.click(within(numbers).getByRole('button', { name: 'Try again' }));
    await settle(r);
    expect(row('Community numbers').length).toBe(7);
  });

  it('US2-AS8: a question opens the definitions at that number, and closing them goes back to the button', async () => {
    const r = await open();
    const ask = screen.getByRole('button', { name: 'What does Homes more than 60 days late mean?' });
    ask.focus();
    fireEvent.click(ask);
    r.fixture.detectChanges();

    const panel = screen.getByRole('dialog', { name: 'What the numbers mean' });
    expect(document.activeElement?.textContent).toContain('Homes with a charge that is more than 60 days old');
    expect(within(panel).getAllByRole('term').map(t => t.textContent)).toEqual(NUMBERS.CommunityMetrics.map(m => m.label));

    fireEvent.keyDown(panel, { key: 'Escape' });
    r.fixture.detectChanges();
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(ask);
  });

  it('US3-AS1: shows what the community is, to a Board Member who cannot edit it', async () => {
    await open({ user: MORGAN });
    expect(screen.getByText('141 homes')).toBeTruthy();
    const about = section('About this community');
    expect(within(about).getByText(/^Single-family homes around Willow Pond/)).toBeTruthy();
    expect(Array.from(about.querySelectorAll('dl > div')).map(d => Array.from(d.children).map(c => c.textContent))).toEqual([
      ['Legal name', 'Sakura Heights Homeowners Association, Inc.'], ['County', 'Wake'], ['Formed', 'Jun 3, 2004'], ['Managed since', 'Mar 1, 2021'],
      ['Community ID', '8f3c1e7a-42d9-4b60-9a15-c7e0b2d84f31']]);
    expect(within(about).queryByRole('link')).toBeNull();
    expect(screen.queryByText('Onboarding')).toBeNull();
  });

  it('US3-AS2: says what is missing, and a Community Manager can add it', async () => {
    await open({ about: INCOMPLETE });
    const about = section('About this community');
    expect(within(about).getAllByText('Not added yet').length).toBe(2);
    expect(about.querySelector('.home__description')).toBeNull();
    expect(within(about).getByRole('link', { name: 'Edit the profile' }).getAttribute('href')).toBe('/app/board/settings/profile');
  });

  it('US3-AS3, US3-AS4: without homes it says so instead of showing numbers', async () => {
    await open({ about: NO_HOMES });
    expect(screen.getByText('There are no homes yet.')).toBeTruthy();
    expect(screen.getByText('Onboarding')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Go to homes' }).getAttribute('href')).toBe('/app/board/settings/homes');
    expect(board.getMetrics).not.toHaveBeenCalled();
  });

  it('US3-AS3: a Board Member is told who can add homes', async () => {
    await open({ about: NO_HOMES, user: MORGAN });
    expect(screen.queryByRole('link', { name: 'Go to homes' })).toBeNull();
    expect(screen.getByText(/A Community Manager can add them\.$/)).toBeTruthy();
  });

  it('keeps the numbers of a community whose homes are all retired', async () => {
    await open({ about: overview({ homes: 0, retiredHomes: 2 }) });
    expect(section('Needs attention')).toBeTruthy();
    expect(screen.queryByText('There are no homes yet.')).toBeNull();
  });

  it("the details fail alone: the numbers stay, also while they're tried again", async () => {
    const r = await open({ about: new Error('offline') });
    expect(screen.getByRole('heading', { level: 1, name: 'Sakura Heights' })).toBeTruthy();
    expect(within(section('About this community')).getByRole('alert')).toBeTruthy();
    expect(row('Community numbers').length).toBe(7);

    board.getOverview.and.resolveTo(overview());
    fireEvent.click(within(section('About this community')).getByRole('button', { name: 'Try again' }));
    r.fixture.detectChanges();
    expect(row('Community numbers').length).toBe(7);
    await settle(r);
    expect(within(section('About this community')).getByText('Wake')).toBeTruthy();
    expect(board.getMetrics).toHaveBeenCalledTimes(3);
  });

  it('a role that ended: says that there is no access, and shows nothing', async () => {
    await open({ about: refused(403, 'FORBIDDEN') });
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
    expect(screen.queryByRole('region')).toBeNull();
    expect(board.getMetrics).not.toHaveBeenCalled();
  });
});
