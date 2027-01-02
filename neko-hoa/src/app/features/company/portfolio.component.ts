import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { CompanyService, PortfolioItem, PortfolioPage, PortfolioSort, PortfolioStatusFilter } from '../../core/services/company.service';
import { AuthService } from '../../core/services/auth.service';
import { BoardNavigationService } from '../../core/services/board-navigation.service';
import { ToastService } from '../../core/services/toast.service';
import { landingTargetFor } from '../../core/services/landing';
import { refusalCodeOf, refusalMessage } from '../../shared/refusal-messages';
import { ListCellDirective, ListColumn, ListFilter, ListSort, ListTableComponent } from '../../shared/patterns/list-table.component';
import { SETUP_STEPS } from '../community-settings/setup-steps';

const COLUMNS: ListColumn[] = [
  { key: 'name', label: 'Community', sortable: true }, { key: 'status', label: 'Status', sortable: true },
  { key: 'parent', label: 'Parent', sortable: true }, { key: 'managers', label: 'Managers' }, { key: 'homes', label: 'Homes', numeric: true },
  { key: 'rules', label: 'Architectural review' }, { key: 'next', label: 'Next step' },
];

/**
 * 030 US1, US6 / FR-034, FR-035: every community of the company, archived ones included, with what
 * each needs next. The name opens its Community settings, and the next step the page where it is done.
 * "No manager" means no open-ended Community Manager, so a pending invitation doesn't count.
 */
@Component({
  selector: 'app-portfolio',
  standalone: true,
  imports: [RouterLink, ListTableComponent, ListCellDirective],
  template: `
    <div class="page-header"><h1 class="page-title">Portfolio</h1></div>
    <p class="muted">Every community your company manages, including archived ones.</p>
    <app-list-table heading="Communities" noun="communities" [columns]="columns" [rows]="page()?.items ?? []" [rowKey]="rowKey" [state]="state()"
                    [total]="page()?.total ?? 0" [offset]="offset()" [sort]="sort()" [filters]="filters()" [filter]="filter()"
                    [searchPlaceholder]="isEmpty() ? '' : 'Community or legal name'" [search]="search()"
                    emptyHeading="Your company has no communities yet." emptyDetail="Add the first one to start setting it up."
                    (sortChange)="ask({ sort: $event })" (filterChange)="ask({ filter: $event })" (searchChange)="ask({ search: $event })"
                    (pageChange)="ask({ offset: $event })" (retry)="load()" (cleared)="ask({ filter: 'all', search: '' })">
      @if (!isEmpty()) { <a list-actions class="btn btn--primary" routerLink="/app/company/communities/new">Add community</a> }
      <ng-template appListCell="name" let-row>
        <div><a class="link" [routerLink]="to(row, 'profile')">{{ row.communityName }}</a><br /><span class="muted pf__legal">{{ row.legalName || 'No legal name' }}</span></div>
      </ng-template>
      <ng-template appListCell="status" let-row><span class="pill" [class.pill--ok]="row.status === 'Active'">{{ row.status }}</span></ng-template>
      <ng-template appListCell="parent" let-row>{{ row.parent?.communityName ?? 'None' }}</ng-template>
      <ng-template appListCell="managers" let-row>
        @if (row.noManager) { <span class="pill pill--warn">No manager</span> }
        {{ managers(row) }}
        @for (i of row.pendingManagerInvitations; track i.email) { <span class="muted pf__line">{{ i.email }}, invitation pending</span> }
      </ng-template>
      <ng-template appListCell="homes" let-row>{{ row.homes }}</ng-template>
      <ng-template appListCell="rules" let-row>
        @if (row.differsFromDefaults) { <span class="pill">Differs from defaults</span> } @else { Company defaults }
      </ng-template>
      <ng-template appListCell="next" let-row>
        @if (nextStep(row); as step) { <a class="link" [routerLink]="to(row, step.section)" [attr.aria-label]="step.label + ', ' + row.communityName">{{ step.label }}</a> }
        @else { None }
      </ng-template>
      <a list-empty class="btn btn--primary" routerLink="/app/company/communities/new">Add community</a>
    </app-list-table>
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 12px; }
    .pf__legal { font-weight: 400; }
    .pf__line { display: block; }
  `],
})
export class PortfolioComponent implements OnInit {
  private company = inject(CompanyService);
  private auth = inject(AuthService);
  private nav = inject(BoardNavigationService);
  private router = inject(Router);
  private toasts = inject(ToastService);

  readonly columns = COLUMNS;
  readonly rowKey = (c: PortfolioItem) => c.id;
  readonly state = signal<'loading' | 'ready' | 'error'>('loading');
  readonly page = signal<PortfolioPage | null>(null);
  readonly filter = signal('all');
  readonly search = signal('');
  readonly sort = signal<ListSort>({ key: 'name', dir: 'asc' });
  readonly offset = signal(0);

  readonly isEmpty = computed(() => this.page()?.counts.all === 0);
  readonly filters = computed<ListFilter[]>(() => {
    const c = this.page()?.counts;
    if (!c || this.isEmpty()) return [];
    return [
      { key: 'all', label: 'All', count: c.all }, { key: 'onboarding', label: 'Onboarding', count: c.onboarding }, { key: 'active', label: 'Active', count: c.active },
      { key: 'archived', label: 'Archived', count: c.archived }, { key: 'noManager', label: 'No manager', count: c.noManager },
    ];
  });

  private seq = 0;

  ngOnInit(): void {
    void this.load();
  }

  to(c: PortfolioItem, section: string): string[] {
    return ['/app/company/communities', c.id, 'settings', section];
  }

  managers(c: PortfolioItem): string {
    return c.managers.map(m => m.name).join(', ');
  }

  nextStep(c: PortfolioItem) {
    return SETUP_STEPS.find(s => s.id === c.nextStep) ?? null;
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
    const seq = ++this.seq;
    const filter = this.filter();
    this.state.set('loading');
    try {
      const page = await this.company.getCommunities({
        status: filter === 'all' || filter === 'noManager' ? undefined : filter as PortfolioStatusFilter,
        noManager: filter === 'noManager' || undefined, search: this.search().trim() || undefined,
        sort: this.sort().key as PortfolioSort, dir: this.sort().dir, limit: 25, offset: this.offset(),
      });
      if (seq !== this.seq) return;
      this.page.set(page);
      this.state.set('ready');
    } catch (err) {
      if (seq !== this.seq) return;
      if (refusalCodeOf(err) === 'FORBIDDEN') {
        // FR-035: never shown to anyone but a Company Administrator; the server refused.
        this.toasts.show(refusalMessage('FORBIDDEN', { surface: 'page' }));
        const target = landingTargetFor(this.auth.user());
        this.nav.setActiveCommunity(target.activeCommunityId);
        await this.router.navigate(target.commands);
        return;
      }
      this.state.set('error');
    }
  }
}
