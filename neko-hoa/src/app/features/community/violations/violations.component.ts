import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MyViolation, MyViolationsPage, ViolationsService } from '../../../core/services/violations.service';
import { formatPlainDate } from '../../../shared/date-format';
import { ListCellDirective, ListColumn, ListFilter, ListTableComponent } from '../../../shared/patterns/list-table.component';
import { refusalCodeOf } from '../../../shared/refusal-messages';

type Filter = 'open' | 'closed' | 'all';

/** 041 US2: the violations at the selected home. */
@Component({
  selector: 'app-violations',
  standalone: true,
  imports: [RouterLink, ListTableComponent, ListCellDirective],
  template: `
    <div><h1 class="page-title">Violations</h1><p class="muted">Open one to see what to fix, or to answer your Community Manager.</p></div>
    <app-list-table heading="At your home" noun="violations" [columns]="columns" [rows]="page()?.items ?? []" [rowKey]="rowKey" [state]="state()"
                    [total]="page()?.totalCount ?? 0" [offset]="offset()" [filters]="filters()" [filter]="filter()" allFilter="open"
                    [emptyHeading]="none() ? 'Your home has no violations.' : 'Your home has no open violations.'"
                    [emptyDetail]="none() ? 'If one is ever recorded, you see it here.' : 'Choose “Closed” or “All” to see earlier ones.'"
                    (filterChange)="show($event)" (pageChange)="load($event)" (retry)="load(offset())" (cleared)="show('open')">
      <ng-template appListCell="title" let-row><a class="link" [routerLink]="['/app/community/violations', row.id]">{{ row.title }}</a></ng-template>
      <ng-template appListCell="category" let-row>{{ row.category }}</ng-template>
      <ng-template appListCell="status" let-row>
        <span class="pill" [class.pill--ok]="row.status === 'Closed'">{{ row.status }}</span>
        @if (row.overdue) {&ngsp;<span class="pill pill--warn">Overdue</span> }
      </ng-template>
      <ng-template appListCell="fixBy" let-row>{{ row.dueDate ? day(row.dueDate) : '–' }}</ng-template>
    </app-list-table>
  `,
  styles: [':host { display: flex; flex-direction: column; gap: 14px; }'],
})
export class ViolationsComponent {
  private violations = inject(ViolationsService);

  readonly columns: ListColumn[] = [
    { key: 'title', label: 'Violation' }, { key: 'category', label: 'Category' }, { key: 'status', label: 'Status' }, { key: 'fixBy', label: 'Fix by' },
  ];
  readonly rowKey = (row: MyViolation) => row.id;
  readonly day = formatPlainDate;

  readonly page = signal<MyViolationsPage | null>(null);
  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly filter = signal<Filter>('open');
  readonly offset = signal(0);
  readonly none = computed(() => { const p = this.page(); return !!p && p.openCount + p.closedCount === 0; });
  readonly filters = computed<ListFilter[]>(() => {
    const p = this.page();
    if (!p || this.none()) return [];
    return [
      { key: 'open', label: 'Open', count: p.openCount }, { key: 'closed', label: 'Closed', count: p.closedCount }, { key: 'all', label: 'All', count: p.openCount + p.closedCount },
    ];
  });
  private seq = 0;

  constructor() {
    void this.load();
  }

  show(filter: string): void {
    this.filter.set(filter as Filter);
    void this.load();
  }

  async load(offset = 0): Promise<void> {
    const seq = ++this.seq;
    this.offset.set(offset);
    this.state.set('loading');
    try {
      const page = await this.violations.mine(this.filter(), offset);
      if (seq !== this.seq) return;
      this.page.set(page);
      this.state.set('ready');
    } catch (err) {
      if (seq === this.seq) this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }
}
