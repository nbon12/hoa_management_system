import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ViolationEntryKind, ViolationRow, ViolationsPage, ViolationsService } from '../../../core/services/violations.service';
import { dayInZone, formatPlainDate } from '../../../shared/date-format';
import { ListCellDirective, ListColumn, ListFilter, ListSort, ListTableComponent } from '../../../shared/patterns/list-table.component';
import { refusalCodeOf } from '../../../shared/refusal-messages';
import { libraryContext } from '../../library/library-context';

const LAST: Record<ViolationEntryKind, string> = {
  recorded: 'Recorded', message: 'Message sent', fixByChanged: 'Date changed', closed: 'Closed', reopened: 'Reopened', replied: 'Owner replied',
};

/** 041 US1: every violation in the community. Community Managers record them, and Board Members look. */
@Component({
  selector: 'app-violations-page',
  standalone: true,
  imports: [RouterLink, ListTableComponent, ListCellDirective],
  template: `
    <div><h1 class="page-title">Violations</h1><p class="muted">Every violation recorded in this community.</p></div>
    <app-list-table heading="Violations" noun="violations" [columns]="columns" [rows]="rows()" [rowKey]="rowKey" [state]="state()"
                    [total]="page()?.total ?? 0" [offset]="offset()" [sort]="sort()" [filters]="filters()" [filter]="filter()" allFilter="open"
                    [searchPlaceholder]="isEmpty() ? '' : 'Title, rule, address or owner'" [search]="search()"
                    [emptyHeading]="isEmpty() ? 'No violations have been recorded.' : 'No violations are open.'" [emptyDetail]="emptyDetail()"
                    (sortChange)="ask({ sort: $event })" (filterChange)="ask({ filter: $event })" (searchChange)="ask({ search: $event })"
                    (pageChange)="ask({ offset: $event })" (retry)="load()" (cleared)="ask({ filter: 'open', search: '' })">
      @if (canManage() && !isEmpty()) { <a list-actions class="btn btn--primary" routerLink="/app/board/violations/new">Record a violation</a> }
      <ng-template appListCell="title" let-row><a class="link" [routerLink]="['/app/board/violations', row.id]">{{ row.title }}</a></ng-template>
      <ng-template appListCell="home" let-row>{{ row.address }}@if (row.ownerName) {<br /><span class="muted">{{ row.ownerName }}</span>}</ng-template>
      <ng-template appListCell="status" let-row>
        <span class="pill" [class.pill--ok]="row.status === 'closed'">{{ row.status === 'closed' ? 'Closed' : 'Open' }}</span>
        @if (row.overdue) {&ngsp;<span class="pill pill--warn">Overdue</span> }
        @if (row.ownerSaysFixed) {&ngsp;<span class="pill pill--ok">Owner says fixed</span> }
      </ng-template>
      <ng-template appListCell="fixBy" let-row>{{ row.fixBy ? day(row.fixBy) : '–' }}</ng-template>
      <ng-template appListCell="last" let-row>{{ last(row) }}</ng-template>
      @if (canManage() && isEmpty()) { <a list-empty class="btn btn--primary" routerLink="/app/board/violations/new">Record a violation</a> }
    </app-list-table>
  `,
  styles: [':host { display: flex; flex-direction: column; gap: 14px; }', 'a.btn { text-decoration: none; }'],
})
export class ViolationsPageComponent {
  readonly ctx = libraryContext();
  private violations = inject(ViolationsService);
  private router = inject(Router);

  readonly columns: ListColumn[] = [
    { key: 'title', label: 'Violation', sortable: true }, { key: 'home', label: 'Home', sortable: true }, { key: 'status', label: 'Status' },
    { key: 'fixBy', label: 'Fix by', sortable: true }, { key: 'last', label: 'Last update' },
  ];
  readonly rowKey = (row: ViolationRow) => row.id;
  readonly day = formatPlainDate;

  readonly page = signal<ViolationsPage | null>(null);
  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly rows = computed(() => this.page()?.items ?? []);
  readonly canManage = computed(() => this.page()?.canManage ?? false);
  readonly isEmpty = computed(() => this.page()?.counts.all === 0);
  readonly emptyDetail = computed(() => !this.isEmpty() ? 'Choose “Closed” or “All” to see earlier ones.'
    : this.canManage() ? 'Record one to tell the owner what to fix and by when.' : 'Your Community Manager records them here.');
  readonly filters = computed<ListFilter[]>(() => {
    const c = this.page()?.counts;
    if (!c || !c.all) return [];
    return [
      { key: 'open', label: 'Open', count: c.open }, { key: 'overdue', label: 'Overdue', count: c.overdue },
      { key: 'saysFixed', label: 'Owner says fixed', count: c.saysFixed }, { key: 'closed', label: 'Closed', count: c.closed }, { key: 'all', label: 'All', count: c.all },
    ];
  });

  readonly filter = signal('open');
  readonly search = signal('');
  readonly sort = signal<ListSort>({ key: 'fixBy', dir: 'asc' });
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

  last(row: ViolationRow): string {
    if (!row.lastEntry) return `Recorded ${formatPlainDate(row.recordedOn)}`;
    return `${LAST[row.lastEntry.kind]} ${formatPlainDate(dayInZone(row.lastEntry.at, this.page()!.timeZoneId))}`;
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
      const page = await this.violations.list(id, {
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
