import { provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { MetricDescriptor } from '../../../core/services/board.service';
import { metric } from '../../../../storybook/board-home-fixtures';
import { MetricTableComponent } from './metric-table.component';
import { MetricTilesComponent } from './metric-tiles.component';

const ROWS: MetricDescriptor[] = [
  metric('late-30', 'Homes more than 30 days late', '1%', '2 of 141 homes', { link: { label: 'See balances', path: '/app/board/balances' } }),
  metric('autopay', 'Homes on autopay', '61%'),
];
const BROKEN = metric('autopay', 'Homes on autopay', 'Not available', 'Something went wrong. Try again later.', { status: 'Unavailable' });

describe('MetricTableComponent (025 US4)', () => {
  const open = (rows: MetricDescriptor[], help = jasmine.createSpy('help')) =>
    render(MetricTableComponent, { inputs: { rows }, on: { help }, providers: [provideRouter([])] });
  const labels = () => screen.getAllByRole('rowheader').map(h => h.textContent!.replace(h.querySelector('p')?.textContent ?? '', '').trim());

  it('US4-S1, FR-032: the help button is in the right-most column of every row', async () => {
    await open(ROWS);
    for (const row of screen.getAllByRole('row').slice(1)) {
      const cells = within(row).getAllByRole('cell');
      expect(within(cells[cells.length - 1]).getByRole('button', { name: /^What does .* mean\?$/ })).toBeTruthy();
    }
  });

  it('FR-033: says which number was asked about', async () => {
    const help = jasmine.createSpy('help');
    await open(ROWS, help);
    fireEvent.click(screen.getByRole('button', { name: 'What does Homes on autopay mean?' }));
    expect(help).toHaveBeenCalledOnceWith('autopay');
  });

  it('US4-S3, US4-S4, FR-031: a number that is added or removed only changes the data', async () => {
    const r = await open(ROWS);
    expect(labels()).toEqual(['Homes more than 30 days late', 'Homes on autopay']);
    await r.rerender({ inputs: { rows: [...ROWS, metric('new', 'New number', '7')] } });
    expect(labels()).toEqual(['Homes more than 30 days late', 'Homes on autopay', 'New number']);
    await r.rerender({ inputs: { rows: [ROWS[1]] } });
    expect(labels()).toEqual(['Homes on autopay']);
  });

  it("FR-036: a number that isn't available says why, next to one that is", async () => {
    await open([ROWS[0], BROKEN]);
    expect(screen.getByRole('row', { name: /Homes on autopay/ }).textContent).toContain('Something went wrong. Try again later.');
    expect(within(screen.getByRole('row', { name: /Homes on autopay/ })).getByRole('cell', { name: 'Not available' })).toBeTruthy();
    expect(within(screen.getByRole('row', { name: /30 days late/ })).getByRole('cell', { name: '1%' })).toBeTruthy();
  });
});

describe('MetricTilesComponent (044 US1)', () => {
  it('draws one tile per number, from the same data, with its help and its link', async () => {
    const help = jasmine.createSpy('help');
    const r = await render(MetricTilesComponent, { inputs: { rows: ROWS }, on: { help }, providers: [provideRouter([])] });
    expect(within(r.fixture.nativeElement).getAllByRole('listitem').length).toBe(2);
    expect(screen.getByRole('link', { name: 'See balances' }).getAttribute('href')).toBe('/app/board/balances');
    fireEvent.click(screen.getByRole('button', { name: 'What does Homes more than 30 days late mean?' }));
    expect(help).toHaveBeenCalledOnceWith('late-30');
    await r.rerender({ inputs: { rows: [BROKEN] } });
    expect(within(r.fixture.nativeElement).getAllByRole('listitem').length).toBe(1);
    expect(screen.getByText('Not available')).toBeTruthy();
  });
});
