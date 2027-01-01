import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { BalanceRow, BalancesPage, BalancesService } from '../../../core/services/balances.service';
import { formatPlainDate } from '../../../shared/date-format';
import { money } from '../../../shared/money';
import { ListCellDirective, ListColumn, ListFilter, ListSort, ListTableComponent } from '../../../shared/patterns/list-table.component';
import { refusalCodeOf } from '../../../shared/refusal-messages';
import { libraryContext } from '../../library/library-context';
import { arcContext } from '../architectural/arc-context';

/** 039 US3: what each home of the community owes, for its managers, board members and accountants. */
@Component({
  selector: 'app-balances-page',
  standalone: true,
  imports: [RouterLink, ListTableComponent, ListCellDirective],
  template: `
    <div><h1 class="page-title">Balances</h1>@if (summary()) { <p class="muted">{{ summary() }}</p> }</div>
    <app-list-table heading="Homes" noun="homes" [columns]="columns" [rows]="rows()" [rowKey]="rowKey" [state]="state()"
                    [total]="page()?.total ?? 0" [offset]="offset()" [sort]="sort()" [filters]="filters()" [filter]="filter()" [allFilter]="nobodyOwes() ? 'owes' : 'all'"
                    [searchPlaceholder]="noHomes() ? '' : 'Address or owner'" [search]="search()"
                    [emptyHeading]="noHomes() ? 'There are no homes yet.' : 'No home owes money.'" [emptyDetail]="noHomes() ? nextStep() : ''"
                    (sortChange)="ask({ sort: $event })" (filterChange)="ask({ filter: $event })" (searchChange)="ask({ search: $event })"
                    (pageChange)="ask({ offset: $event })" (retry)="load()" (cleared)="ask({ filter: 'all', search: '' })">
      <ng-template appListCell="home" let-row>
        <a class="link" [routerLink]="['/app/board/balances', row.homeId]">{{ row.address }}</a>
        @if (row.retired) { <span class="pill balances__tag">Retired</span> }
      </ng-template>
      <ng-template appListCell="owner" let-row>{{ row.ownerName || 'No owner' }}</ng-template>
      <ng-template appListCell="lastPayment" let-row>{{ row.lastPayment ? date(row.lastPayment) : 'None' }}</ng-template>
      <ng-template appListCell="oldestUnpaid" let-row>{{ row.oldestUnpaid ? date(row.oldestUnpaid) : '–' }}</ng-template>
      <ng-template appListCell="balance" let-row>{{ money(row.balance) }}</ng-template>
      @if (noHomes() && isManager()) { <a list-empty class="btn" routerLink="/app/board/settings/homes">Go to homes</a> }
    </app-list-table>
  `,
  styles: [':host { display: flex; flex-direction: column; gap: 14px; }', '.balances__tag { margin-left: 8px; }', 'a.btn { text-decoration: none; }'],
})
export class BalancesPageComponent {
  readonly ctx = libraryContext();
  readonly isManager = arcContext().isManager;
  private balances = inject(BalancesService);
  private router = inject(Router);

  readonly money = money;
  readonly date = formatPlainDate;
  readonly columns: ListColumn[] = [
    { key: 'home', label: 'Home', sortable: true }, { key: 'owner', label: 'Owner' }, { key: 'lastPayment', label: 'Last payment' },
    { key: 'oldestUnpaid', label: 'Oldest unpaid' }, { key: 'balance', label: 'Balance', numeric: true, sortable: true },
  ];
  readonly rowKey = (row: BalanceRow) => row.homeId;

  readonly page = signal<BalancesPage | null>(null);
  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly rows = computed(() => this.page()?.items ?? []);
  readonly noHomes = computed(() => this.page()?.counts.all === 0);
  /** Good news rather than a filter that matches nothing. */
  readonly nobodyOwes = computed(() => this.filter() === 'owes' && this.page()?.counts.owes === 0);
  readonly nextStep = computed(() => this.isManager() ? 'Add homes first. Each one starts at $0.00.' : 'A Community Manager can add them.');
  readonly summary = computed(() => {
    const page = this.page();
    if (!page || this.noHomes()) return '';
    const { owes } = page.counts;
    return owes ? `${owes === 1 ? '1 home owes' : `${owes} homes owe`} ${money(page.totalOwed)} in total.` : 'No home owes money.';
  });
  readonly filters = computed<ListFilter[]>(() => {
    const c = this.page()?.counts;
    return c?.all ? [
      { key: 'owes', label: 'Owes money', count: c.owes }, { key: 'paid', label: 'Paid up', count: c.paid },
      { key: 'credit', label: 'In credit', count: c.credit }, { key: 'all', label: 'All', count: c.all },
    ] : [];
  });

  readonly filter = signal('owes');
  readonly search = signal('');
  readonly sort = signal<ListSort>({ key: 'balance', dir: 'desc' });
  readonly offset = signal(0);
  private seq = 0;

  constructor() {
    effect(() => {
      const community = this.ctx.communityId();
      untracked(() => {
        // Several communities and none chosen: choose one first.
        if (community) void this.load(); else void this.router.navigate(['/app/board/communities']);
      });
    });
  }

  /** What the list asked for. Anything but a new page starts again at the first one. */
  ask(change: { filter?: string; search?: string; sort?: ListSort; offset?: number }): void {
    if (change.filter !== undefined) this.filter.set(change.filter);
    if (change.search !== undefined) this.search.set(change.search);
    if (change.sort) this.sort.set(change.sort);
    this.offset.set(change.offset ?? 0);
    void this.load();
  }

  async load(): Promise<void> {
    const id = this.ctx.communityId();
    if (!id) return;
    const seq = ++this.seq;
    this.state.set('loading');
    try {
      const page = await this.balances.list(id, {
        filter: this.filter(), search: this.search(), sort: this.sort().key, dir: this.sort().dir, offset: this.offset(),
      });
      if (seq !== this.seq) return;
      this.page.set(page);
      this.state.set('ready');
    } catch (err) {
      if (seq === this.seq) this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }
}
