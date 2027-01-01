import type { Meta, StoryObj } from '@storybook/angular';
import { applicationConfig, moduleMetadata } from '@storybook/angular';
import { provideRouter } from '@angular/router';
import { ListCellDirective, ListTableComponent } from './list-table.component';

// 037 US2: the list, in each of its states, with invented homes.
const HOMES = [
  { address: '12 Lantern Way', owner: 'Maya Ortiz', dues: '$185.00', access: 'Has access', kind: 'pill--ok' },
  { address: '14 Lantern Way', owner: 'Theo and Ana Lindqvist', dues: '$185.00', access: 'Invited', kind: '' },
  { address: '3 Harbor Court, Building C, Unit B', owner: 'Juniper Holdings of the Carolinas LLC', dues: '$1,240.00', access: 'No resident', kind: 'pill--warn' },
];

const meta: Meta = {
  title: 'Patterns/List table',
  decorators: [applicationConfig({ providers: [provideRouter([])] }), moduleMetadata({ imports: [ListTableComponent, ListCellDirective] })],
  args: { state: 'ready', rows: HOMES, total: 142, search: '', filter: 'all' },
  render: args => ({
    props: {
      ...args,
      columns: [{ key: 'address', label: 'Address', sortable: true }, { key: 'owner', label: 'Owner', sortable: true }, { key: 'dues', label: 'Monthly dues', numeric: true }, { key: 'access', label: 'Resident access' }],
      filters: [{ key: 'all', label: 'All', count: args['none'] ? 0 : 142 }, { key: 'none', label: 'No resident', count: args['none'] ? 0 : 9 }, { key: 'invited', label: 'Invited', count: args['none'] ? 0 : 21 }],
      sort: { key: 'address', dir: 'asc' },
      rowKey: (r: { address: string }) => r.address,
    },
    template: `
      <app-list-table heading="Homes" noun="homes" [columns]="columns" [rows]="rows" [rowKey]="rowKey" [state]="state" [total]="total" [sort]="sort"
        [filters]="filters" [filter]="filter" searchPlaceholder="Address, owner or email" [search]="search"
        emptyHeading="Willow Bend has no homes yet." emptyDetail="Import them from a spreadsheet, or add them one at a time.">
        <ng-container list-actions><button type="button" class="btn">Import homes</button><button type="button" class="btn btn--primary">Add a home</button></ng-container>
        <button list-empty type="button" class="btn btn--primary">Import homes</button>
        <ng-template appListCell="address" let-row><a class="link" href="#">{{ row.address }}</a></ng-template>
        <ng-template appListCell="owner" let-row>{{ row.owner }}</ng-template>
        <ng-template appListCell="dues" let-row>{{ row.dues }}</ng-template>
        <ng-template appListCell="access" let-row><span class="pill" [class]="row.kind">{{ row.access }}</span></ng-template>
      </app-list-table>`,
  }),
};
export default meta;
type Story = StoryObj;

export const Rows: Story = {};
export const LoadingFirst: Story = { args: { state: 'loading', rows: [] } };
export const LoadingAgain: Story = { args: { state: 'loading' } };
export const LoadError: Story = { args: { state: 'error', rows: [] } };
export const Empty: Story = { args: { rows: [], total: 0, none: true } };
export const NoMatch: Story = { args: { rows: [], total: 0, search: 'Lantren' } };
export const Denied: Story = { args: { state: 'denied', rows: [] } };
