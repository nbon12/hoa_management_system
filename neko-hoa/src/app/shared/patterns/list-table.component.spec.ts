import { fakeAsync, tick } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { ListCellDirective, ListColumn, ListTableComponent, SEARCH_PAUSE_MS } from './list-table.component';

interface Home { id: number; address: string; owner: string; dues: string }

const HOMES: Home[] = [
  { id: 1, address: '12 Lantern Way', owner: 'Maya Ortiz', dues: '$185.00' },
  { id: 2, address: '14 Lantern Way', owner: 'Theo Lindqvist', dues: '$185.00' },
];
const COLUMNS: ListColumn[] = [
  { key: 'address', label: 'Address', sortable: true }, { key: 'owner', label: 'Owner' }, { key: 'dues', label: 'Monthly dues', numeric: true },
];
const TEMPLATE = `
  <div [style.width]="width">
    <app-list-table heading="Homes" noun="homes" [columns]="columns" [rows]="rows" [rowKey]="key" [state]="state" [total]="total" [offset]="offset" [sort]="sort"
      [filters]="filters" [filter]="filter" searchPlaceholder="Address or owner" [search]="search" emptyHeading="Willow Bend has no homes yet."
      (sortChange)="on('sort', $event)" (filterChange)="on('filter', $event)" (searchChange)="on('search', $event)"
      (pageChange)="on('page', $event)" (retry)="on('retry')" (cleared)="on('cleared')">
      <button list-actions>Import homes</button>
      <button list-empty>Add a home</button>
      <ng-template appListCell="address" let-row><a href="#">{{ row.address }}</a></ng-template>
      <ng-template appListCell="owner" let-row>{{ row.owner }}</ng-template>
      <ng-template appListCell="dues" let-row>{{ row.dues }}</ng-template>
    </app-list-table>
  </div>`;

const NONE = [{ key: 'all', label: 'All', count: 0 }, { key: 'invited', label: 'Invited', count: 0 }];

async function setup(over: Record<string, unknown> = {}) {
  const on = jasmine.createSpy('on');
  const componentProperties = {
    width: '1000px', columns: COLUMNS, rows: HOMES, key: (h: Home) => h.id, state: 'ready', total: 120, offset: 0, sort: null, search: '', filter: 'all',
    filters: [{ key: 'all', label: 'All', count: 120 }, { key: 'invited', label: 'Invited', count: 21 }], on, ...over,
  };
  const view = await render(TEMPLATE, { imports: [ListTableComponent, ListCellDirective], providers: [provideRouter([])], componentProperties });
  return { on, view };
}

describe('ListTableComponent (037 US2)', () => {
  it('AS1: is a table named by its heading, with header cells and "Showing 1–25 of 120"', async () => {
    await setup();
    const table = screen.getByRole('table', { name: 'Homes' });
    expect(within(table).getAllByRole('columnheader').length).toBe(3);
    for (const name of ['Address', 'Owner', 'Monthly dues']) expect(within(table).getByRole('columnheader', { name })).toBeTruthy();
    expect(within(table).getAllByRole('rowheader').map(h => h.textContent!.trim())).toEqual(['12 Lantern Way', '14 Lantern Way']);
    expect(screen.getByRole('status').textContent!.replace(/\s+/g, ' ')).toContain('Showing 1–25 of 120');
    expect(screen.getByRole('button', { name: 'Import homes' })).toBeTruthy();
  });

  it('AS1: asks for the next page and moves the focus to the heading', async () => {
    const { on } = await setup();
    fireEvent.click(screen.getByRole('button', { name: 'Next page' }));
    expect(on.calls.allArgs()).toEqual([['page', 25]]);
    expect(document.activeElement).toBe(screen.getByRole('heading', { name: 'Homes' }));
  });

  it('AS2: marks the chosen filter and asks for another one once', async () => {
    const { on } = await setup();
    const all = screen.getByRole('button', { name: 'All · 120' });
    const invited = screen.getByRole('button', { name: 'Invited · 21' });
    expect([all, invited].map(b => b.getAttribute('aria-pressed'))).toEqual(['true', 'false']);
    fireEvent.click(all);
    fireEvent.click(invited);
    expect(on.calls.allArgs()).toEqual([['filter', 'invited']]);
  });

  it('AS2: shows the new filter as pressed, and only that one', async () => {
    await setup({ filter: 'invited' });
    expect(screen.getAllByRole('button', { pressed: true }).map(b => b.textContent)).toEqual(['Invited · 21']);
  });

  it('AS3: asks for ascending, then descending, and says which is in use', async () => {
    const { on, view } = await setup();
    const header = () => screen.getByRole('columnheader', { name: /Address/ });
    expect(header().getAttribute('aria-sort')).toBe('none');
    fireEvent.click(within(header()).getByRole('button'));
    await view.rerender({ componentProperties: { sort: { key: 'address', dir: 'asc' } }, partialUpdate: true } as never);
    expect(header().getAttribute('aria-sort')).toBe('ascending');
    fireEvent.click(within(header()).getByRole('button'));
    expect(on.calls.allArgs()).toEqual([['sort', { key: 'address', dir: 'asc' }], ['sort', { key: 'address', dir: 'desc' }]]);
    await view.rerender({ componentProperties: { sort: { key: 'address', dir: 'desc' } }, partialUpdate: true } as never);
    expect(header().getAttribute('aria-sort')).toBe('descending');
    expect(screen.getByRole('columnheader', { name: 'Owner' }).hasAttribute('aria-sort')).toBeFalse();
  });

  it('AS4: searches once, after a pause in typing', fakeAsync(() => {
    let on!: jasmine.Spy;
    void setup().then(r => (on = r.on));
    tick();
    const box = screen.getByRole('searchbox', { name: 'Search homes' });
    for (const text of ['l', 'la', 'lantern']) {
      fireEvent.input(box, { target: { value: text } });
      tick(SEARCH_PAUSE_MS - 1);
    }
    expect(on).not.toHaveBeenCalled();
    tick(1);
    expect(on.calls.allArgs()).toEqual([['search', 'lantern']]);
  }));

  it('AS5: loading for the first time says so', async () => {
    await setup({ rows: [], state: 'loading' });
    expect(screen.getByText('Loading homes…')).toBeTruthy();
    expect(screen.queryByRole('table')).toBeNull();
  });

  it('AS5: loading again keeps the rows and says it is busy', async () => {
    const { view } = await setup({ state: 'loading' });
    expect(screen.getByRole('table')).toBeTruthy();
    expect(view.container.querySelector('[aria-busy="true"]')).not.toBeNull();
    expect(screen.getByText('Loading homes…')).toBeTruthy();
  });

  it('AS5: a failure replaces the rows and tries again', async () => {
    const { on } = await setup({ state: 'error' });
    expect(screen.queryByRole('table')).toBeNull();
    expect(screen.getByRole('alert').textContent).toContain("Couldn't load homes.");
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    expect(on.calls.allArgs()).toEqual([['retry']]);
    expect(document.activeElement).toBe(screen.getByRole('heading', { name: 'Homes' }));
  });

  it('AS5: nothing yet offers the first step', async () => {
    await setup({ rows: [], total: 0, filters: NONE });
    expect(screen.getByText('Willow Bend has no homes yet.')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Add a home' })).toBeTruthy();
  });

  for (const [why, over] of [['a search', { search: 'zzz' }], ['a filter', { filter: 'invited' }]] as const) {
    it(`AS5: nothing matches ${why}: keeps the tools, and clears both`, async () => {
      const { on } = await setup({ rows: [], total: 0, ...over });
      expect(screen.getByText('No homes match your search and filters.')).toBeTruthy();
      expect(screen.getByRole('button', { name: 'Invited · 21' })).toBeTruthy();
      fireEvent.click(screen.getByRole('button', { name: 'Clear search and filters' }));
      expect(on.calls.allArgs()).toEqual([['cleared']]);
      const box = screen.getByRole('searchbox') as HTMLInputElement;
      expect(box.value).toBe('');
      expect(document.activeElement).toBe(box);
    });
  }

  it('AS5: not allowed hides the rows, search and filters', async () => {
    await setup({ state: 'denied' });
    expect(screen.getByRole('alert').textContent).toContain("You don't have access to this.");
    expect(screen.queryByRole('table')).toBeNull();
    expect(screen.queryByRole('searchbox')).toBeNull();
    expect(screen.queryByRole('group')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Import homes' })).toBeNull();
  });

  it('AS5: a list that opens on a filter says "nothing yet" only when there is nothing at all', async () => {
    const { view } = await setup({ rows: [], total: 0, filter: 'invited', filters: NONE });
    expect(screen.getByText('Willow Bend has no homes yet.')).toBeTruthy();
    await view.rerender({ componentProperties: { filters: [{ ...NONE[0], count: 7 }, NONE[1]] }, partialUpdate: true } as never);
    expect(screen.getByText('No homes match your search and filters.')).toBeTruthy();
  });

  it('AS5: a failed sort moves the focus from the header button that goes away to the heading', async () => {
    const { view } = await setup();
    within(screen.getByRole('columnheader', { name: /Address/ })).getByRole('button').focus();
    await view.rerender({ componentProperties: { state: 'error' }, partialUpdate: true } as never);
    expect(document.activeElement).toBe(screen.getByRole('heading', { name: 'Homes' }));
  });

  it('goes to the last page when removing a row leaves the person past the end', async () => {
    const { on } = await setup({ rows: [], total: 25, offset: 25 });
    await Promise.resolve();
    expect(on.calls.allArgs()).toEqual([['page', 0]]);
    expect(screen.getByText('Loading homes…')).toBeTruthy();
    expect(screen.queryByText('Willow Bend has no homes yet.')).toBeNull();
  });

  it('shows all the rows on one page when the page gives no total', async () => {
    await setup({ total: null, rows: Array.from({ length: 40 }, (_, i) => ({ ...HOMES[0], id: i })) });
    expect(screen.getAllByRole('status').pop()!.textContent!.replace(/\s+/g, ' ')).toContain('Showing 1–40 of 40');
    expect(screen.queryByRole('button', { name: 'Next page' })).toBeNull();
  });

  it("doesn't overwrite what is being typed with what the page sends back", async () => {
    const { view } = await setup();
    const box = screen.getByRole('searchbox') as HTMLInputElement;
    box.focus();
    fireEvent.input(box, { target: { value: '12 ' } });
    await view.rerender({ componentProperties: { search: '12' }, partialUpdate: true } as never);
    expect(box.value).toBe('12 ');
    box.blur();
    await view.rerender({ componentProperties: { search: '14' }, partialUpdate: true } as never);
    expect(box.value).toBe('14');
  });

  it('AS6: in a narrow space each row is a block with column names, still a table, and nothing scrolls sideways', async () => {
    const { view } = await setup({ width: '340px' });
    const cell = screen.getAllByRole('cell')[1];
    expect(getComputedStyle(screen.getAllByRole('row')[1]).display).toBe('block');
    expect(getComputedStyle(cell.querySelector('.list__cell-label')!).display).not.toBe('none');
    expect(cell.querySelector('.list__cell-label')!.textContent).toBe('Monthly dues');
    expect(screen.getAllByRole('columnheader').length).toBe(3);
    const table = view.container.querySelector('table')!;
    expect(table.getAttribute('role')).toBe('table');
    const groups = Array.from(table.querySelectorAll('thead, tbody'));
    expect(groups.length).toBe(2);
    for (const g of groups) expect(g.getAttribute('role')).toBe('rowgroup');
    const rows = Array.from(table.querySelectorAll('tr'));
    expect(rows.length).toBeGreaterThan(1);
    for (const r of rows) expect(r.getAttribute('role')).toBe('row');
    const headers = Array.from(table.querySelectorAll('thead th'));
    expect(headers.length).toBe(3);
    for (const h of headers) expect(h.getAttribute('role')).toBe('columnheader');
    const bodyRows = Array.from(table.querySelectorAll('tbody tr'));
    for (const r of bodyRows) {
      expect(r.querySelector('th')!.getAttribute('role')).toBe('rowheader');
      const tds = Array.from(r.querySelectorAll('td'));
      expect(tds.length).toBe(2);
      for (const td of tds) expect(td.getAttribute('role')).toBe('cell');
    }
    const list = view.container.querySelector('.list')!;
    expect(list.scrollWidth).toBeLessThanOrEqual(list.clientWidth);
  });

  it('AS3 and AS6: in a narrow space a "Sort by" menu replaces the header buttons, which leave the tab order', async () => {
    const { on } = await setup({ width: '340px', sort: { key: 'address', dir: 'asc' } });
    const menu = screen.getByRole('combobox', { name: 'Sort by' }) as HTMLSelectElement;
    expect(menu.selectedOptions[0].textContent).toBe('Address, ascending');
    expect(screen.queryByRole('button', { name: 'Address' })).toBeNull();
    fireEvent.change(menu, { target: { value: 'address:desc' } });
    expect(on.calls.allArgs()).toEqual([['sort', { key: 'address', dir: 'desc' }]]);
  });

  it('shows no "Sort by" menu where the header buttons are visible', async () => {
    await setup();
    expect(screen.queryByRole('combobox', { name: 'Sort by' })).toBeNull();
  });

  it("doesn't cut off a row's open menu, and keeps amounts on one line", async () => {
    const { view } = await setup();
    for (const box of ['.list', '.list__rows']) expect(getComputedStyle(view.container.querySelector(box)!).overflow).toBe('visible');
    expect(getComputedStyle(screen.getAllByRole('cell')[1]).whiteSpace).toBe('nowrap');
  });
});
