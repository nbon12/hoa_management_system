import { Router, provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { AuthService } from '../../../core/services/auth.service';
import { BalancesPage, BalancesService } from '../../../core/services/balances.service';
import { SEARCH_PAUSE_MS } from '../../../shared/patterns/list-table.component';
import { authServiceStub, refused } from '../../../../storybook/company-fixtures';
import { IN_CREDIT, NOBODY_OWES, NO_BALANCES, ROSA, balancesPage, balancesRoute } from '../../../../storybook/balances-fixtures';
import { MORGAN } from '../../../../storybook/posts-fixtures';
import { BalancesPageComponent } from './balances-page.component';

describe('BalancesPageComponent (039 US3)', () => {
  let svc: jasmine.SpyObj<BalancesService>;
  let navigate: jasmine.Spy;

  async function open(page: BalancesPage | object = balancesPage(), user = ROSA) {
    svc = jasmine.createSpyObj<BalancesService>('BalancesService', ['list']);
    if ('items' in page) svc.list.and.resolveTo(page as BalancesPage); else svc.list.and.rejectWith(page);
    const r = await render(BalancesPageComponent, {
      providers: [provideRouter([]), balancesRoute(), { provide: BalancesService, useValue: svc }, { provide: AuthService, useValue: authServiceStub(user) }],
      configureTestBed: bed => { navigate = spyOn(bed.inject(Router), 'navigate').and.resolveTo(true); },
    });
    await settle(r);
    return r;
  }
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
  }
  const cells = (address: string) => within(screen.getByRole('link', { name: address }).closest('tr')!).getAllByRole('cell')
    .map(c => c.textContent!.replace(c.querySelector('.list__cell-label')!.textContent!, '').trim());

  const COUNTS = ['Owes money · 3', 'Paid up · 135', 'In credit · 4', 'All · 142'];
  const counts = () => screen.getAllByRole('button', { name: /· \d/ }).map(b => b.textContent);

  it('US3-AS1, US3-AS3: shows who owes, how much and since when, and the total', async () => {
    await open();

    expect(svc.list).toHaveBeenCalledOnceWith('c-sh', { filter: 'owes', search: '', sort: 'balance', dir: 'desc', offset: 0 });
    expect(screen.getByText('3 homes owe $1,025.00 in total.')).toBeTruthy();
    expect(cells('3 Harbor Court, Unit B')).toEqual(['Juniper Holdings LLC', 'Sep 15, 2026', 'Oct 15, 2026', '$770.00']);
    expect(cells('20 Lantern Way')).toEqual(['Lee Novak', 'None', 'Dec 1, 2026', '$20.00']);
    expect(screen.getAllByText('Retired').length).toBe(1);
    expect(within(screen.getByRole('link', { name: '20 Lantern Way' }).closest('tr')!).getByText('Retired')).toBeTruthy();
    expect(screen.getByRole('link', { name: '14 Lantern Way' }).getAttribute('href')).toBe('/app/board/balances/h14');
    expect(counts()).toEqual(COUNTS);
  });

  it('US3-AS2: filtering, sorting, searching and paging ask the server, from the first page', async () => {
    const r = await open(balancesPage(undefined, { total: 60 }));
    const last = () => svc.list.calls.mostRecent().args[1];
    fireEvent.click(screen.getByRole('button', { name: /^Next/ }));
    expect(last()?.offset).toBe(25);
    await settle(r);
    svc.list.and.resolveTo(balancesPage(IN_CREDIT));
    fireEvent.click(screen.getByRole('button', { name: 'In credit · 4' }));
    expect(last()).toEqual({ filter: 'credit', search: '', sort: 'balance', dir: 'desc', offset: 0 });
    await settle(r);
    expect(cells('12 Lantern Way').slice(1)).toEqual(['Dec 28, 2026', '–', '−$185.00']);
    fireEvent.click(screen.getByRole('button', { name: 'Home' }));
    expect(last()).toEqual({ filter: 'credit', search: '', sort: 'home', dir: 'asc', offset: 0 });
    fireEvent.input(screen.getByRole('searchbox', { name: 'Search homes' }), { target: { value: 'maya' } });
    await new Promise(done => setTimeout(done, SEARCH_PAUSE_MS + 50));
    expect(last()).toEqual({ filter: 'credit', search: 'maya', sort: 'home', dir: 'asc', offset: 0 });
  });

  it('US3-AS2: the next page keeps the filter, search and order, and the counts never change', async () => {
    const r = await open();
    const last = () => svc.list.calls.mostRecent().args[1];
    svc.list.and.resolveTo(balancesPage(IN_CREDIT, { total: 60 }));
    fireEvent.click(screen.getByRole('button', { name: 'Paid up · 135' }));
    expect(last()?.filter).toBe('paid');
    await settle(r);
    expect(counts()).toEqual(COUNTS);
    fireEvent.input(screen.getByRole('searchbox', { name: 'Search homes' }), { target: { value: 'lantern' } });
    await new Promise(done => setTimeout(done, SEARCH_PAUSE_MS + 50));
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Balance' }));
    expect(last()).toEqual({ filter: 'paid', search: 'lantern', sort: 'balance', dir: 'asc', offset: 0 });
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: /^Next/ }));
    expect(last()).toEqual({ filter: 'paid', search: 'lantern', sort: 'balance', dir: 'asc', offset: 25 });
    await settle(r);
    expect(counts()).toEqual(COUNTS);
  });

  it('says so when nobody owes money, and when nothing matches', async () => {
    const r = await open(NOBODY_OWES);
    expect(screen.getAllByText('No home owes money.').length).toBe(2);
    expect(screen.queryByRole('button', { name: 'Clear search and filters' })).toBeNull();

    svc.list.and.resolveTo(balancesPage([]));
    r.fixture.componentInstance.ask({ search: 'Lantren' });
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Clear search and filters' }));
    expect(svc.list.calls.mostRecent().args[1]).toEqual({ filter: 'all', search: '', sort: 'balance', dir: 'desc', offset: 0 });
  });

  it('sends a manager to add homes when there are none, and only tells the others', async () => {
    await open(NO_BALANCES);
    expect(screen.getByText('There are no homes yet.')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Go to homes' }).getAttribute('href')).toBe('/app/board/settings/homes');
    expect(screen.queryByRole('searchbox')).toBeNull();
  });

  it('offers a board member no homes page', async () => {
    await open(NO_BALANCES, MORGAN);
    expect(screen.getByText('A Community Manager can add them.')).toBeTruthy();
    expect(screen.queryByRole('link', { name: 'Go to homes' })).toBeNull();
  });

  it('US3-AS5: says so when the server refuses', async () => {
    await open(refused(403, 'FORBIDDEN'));
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });

  it('offers to load again when it couldn\'t', async () => {
    const r = await open(new Error('offline'));
    svc.list.and.resolveTo(balancesPage());
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await settle(r);
    expect(cells('14 Lantern Way')[0]).toBe('Theo and Ana Lindqvist');
  });

  it('asks which community first when none is chosen', async () => {
    await open(balancesPage(), { ...ROSA, memberships: [] });
    expect(navigate).toHaveBeenCalledWith(['/app/board/communities']);
    expect(svc.list).not.toHaveBeenCalled();
  });
});
