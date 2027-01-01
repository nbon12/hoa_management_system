import { Router, provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { AuthService } from '../../../core/services/auth.service';
import { ViolationsPage, ViolationsService } from '../../../core/services/violations.service';
import { authServiceStub, refused } from '../../../../storybook/company-fixtures';
import { NO_VIOLATIONS, ROSA, VIOLATIONS, violationRoute, violationsPage } from '../../../../storybook/violations-fixtures';
import { SEARCH_PAUSE_MS } from '../../../shared/patterns/list-table.component';
import { ViolationsPageComponent } from './violations-page.component';

describe('ViolationsPageComponent (041 US1)', () => {
  let svc: jasmine.SpyObj<ViolationsService>;
  let navigate: jasmine.Spy;

  async function open(page: ViolationsPage | object = violationsPage(), user = ROSA) {
    svc = jasmine.createSpyObj<ViolationsService>('ViolationsService', ['list']);
    if ('items' in page) svc.list.and.resolveTo(page as ViolationsPage); else svc.list.and.rejectWith(page);
    const r = await render(ViolationsPageComponent, {
      providers: [provideRouter([]), violationRoute(), { provide: ViolationsService, useValue: svc }, { provide: AuthService, useValue: authServiceStub(user) }],
      configureTestBed: bed => { navigate = spyOn(bed.inject(Router), 'navigate').and.resolveTo(true); },
    });
    await settle(r);
    return r;
  }
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    await new Promise(done => setTimeout(done));
    r.fixture.detectChanges();
  }
  const cells = (title: string) => within(screen.getByRole('link', { name: title }).closest('tr')!).getAllByRole('cell')
    .map(c => c.textContent!.replace(c.querySelector('.list__cell-label')!.textContent!, '').replace(/\s+/g, ' ').trim());

  it('US1-AS6: says where each is, its signs, its date and the last thing that happened, in community time', async () => {
    await open();
    expect(cells('Trash bins left out')).toEqual(['14 Lantern WayMarisol Ortega', 'Open Overdue', 'Dec 20, 2026', 'Owner replied Dec 19, 2026']);
    expect(cells('Boat parked in driveway').slice(1)).toEqual(['Open Owner says fixed', 'Jan 8, 2027', 'Owner replied Dec 30, 2026']);
    expect(cells('Fence needs repair')[3]).toBe('Date changed Dec 19, 2026');
    expect(cells('Loud music after 10 PM')).toEqual(['9 Lantern Way', 'Open', '–', 'Recorded Nov 2, 2026']);
    expect(screen.getByRole('link', { name: 'Fence needs repair' }).getAttribute('href')).toBe('/app/board/violations/v-fence');
    expect(screen.getAllByRole('button', { name: /· \d/ }).map(b => b.textContent)).toEqual(['Open · 4', 'Overdue · 1', 'Owner says fixed · 1', 'Closed · 7', 'All · 11']);
    expect(screen.getByRole('button', { name: 'Open · 4' }).getAttribute('aria-pressed')).toBe('true');
  });

  it('US1-AS6: opens on the open ones, soonest first, and filters, sorts, pages and searches on the server', async () => {
    const r = await open(violationsPage(VIOLATIONS, { total: 60 }));
    expect(svc.list.calls.mostRecent().args).toEqual(['c-sh', { filter: 'open', search: '', sort: 'fixBy', dir: 'asc', offset: 0 }]);
    fireEvent.click(screen.getByRole('button', { name: /^Next/ }));
    expect(svc.list.calls.mostRecent().args[1]?.offset).toBe(25);
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Owner says fixed · 1' }));
    fireEvent.click(screen.getByRole('button', { name: 'Home' }));
    expect(svc.list.calls.mostRecent().args[1]).toEqual({ filter: 'saysFixed', search: '', sort: 'home', dir: 'asc', offset: 0 });
    fireEvent.input(screen.getByRole('searchbox', { name: 'Search violations' }), { target: { value: 'fence' } });
    await new Promise(done => setTimeout(done, SEARCH_PAUSE_MS + 50));
    expect(svc.list.calls.mostRecent().args[1]?.search).toBe('fence');
  });

  it('US1-AS6: sorts by title, and turns the date order around', async () => {
    const r = await open();
    fireEvent.click(screen.getByRole('button', { name: 'Fix by' }));
    expect(svc.list.calls.mostRecent().args[1]).toEqual({ filter: 'open', search: '', sort: 'fixBy', dir: 'desc', offset: 0 });
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Violation' }));
    expect(svc.list.calls.mostRecent().args[1]).toEqual({ filter: 'open', search: '', sort: 'title', dir: 'asc', offset: 0 });
  });

  it('US1-AS7: offers a manager to record one, and a board member nothing', async () => {
    await open();
    expect(screen.getByRole('link', { name: 'Record a violation' }).getAttribute('href')).toBe('/app/board/violations/new');
  });
  it('US1-AS7: a board member only looks', async () => {
    await open(violationsPage(VIOLATIONS, { canManage: false }));
    expect(screen.queryByRole('link', { name: 'Record a violation' })).toBeNull();
  });

  for (const [who, canManage, words] of [['a manager', true, 'Record one to tell the owner what to fix and by when.'], ['a board member', false, 'Your Community Manager records them here.']] as const) {
    it(`says what comes next to ${who} when nothing has been recorded`, async () => {
      await open({ ...NO_VIOLATIONS, canManage });
      expect(screen.getByText('No violations have been recorded.')).toBeTruthy();
      expect(screen.getByText(words)).toBeTruthy();
      expect(!!screen.queryByRole('link', { name: 'Record a violation' })).toBe(canManage);
    });
  }

  it('says that none are open when there are only closed ones', async () => {
    await open(violationsPage([], { counts: { open: 0, overdue: 0, saysFixed: 0, closed: 7, all: 7 } }));
    expect(screen.getByText('No violations are open.')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Closed · 7' })).toBeTruthy();
  });

  it('shows a failed load with a way to try again, and a refusal without one', async () => {
    const r = await open(new Error('offline'));
    svc.list.and.rejectWith(refused(403, 'FORBIDDEN'));
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await settle(r);
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });

  it('asks for a community first when there is none', async () => {
    await open(violationsPage(), { ...ROSA, memberships: [] });
    expect(navigate).toHaveBeenCalledWith(['/app/board/communities']);
    expect(svc.list).not.toHaveBeenCalled();
  });
});
