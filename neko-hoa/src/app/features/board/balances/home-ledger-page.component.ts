import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { BalancesService, HomeLedger, LedgerEntry } from '../../../core/services/balances.service';
import { formatPlainDate } from '../../../shared/date-format';
import { balanceInWords, money } from '../../../shared/money';
import { ListCellDirective, ListColumn, ListTableComponent } from '../../../shared/patterns/list-table.component';
import { refusalCodeOf } from '../../../shared/refusal-messages';
import { libraryContext } from '../../library/library-context';
import { EntryDialogComponent, EntryKind } from './entry-dialog.component';
import { UndoEntryDialogComponent } from './undo-entry-dialog.component';

/** 039 US3-AS4, US4: one home's ledger. Managers add entries and undo them; the others look. */
@Component({
  selector: 'app-home-ledger-page',
  standalone: true,
  imports: [RouterLink, ListTableComponent, ListCellDirective, EntryDialogComponent, UndoEntryDialogComponent],
  template: `
    <nav aria-label="Breadcrumb">
      <ol class="ledger__crumbs">
        <li><a class="link" routerLink="/app/board/balances">Balances</a></li>
        <li><span aria-hidden="true">› </span><span aria-current="page">{{ title() }}</span></li>
      </ol>
    </nav>
    <div class="page-header">
      <h1 class="page-title" tabindex="-1" #heading>{{ title() }}</h1>
      @if (home()?.canWrite) {
        <div class="page-header__actions">
          <button type="button" class="btn" (click)="adding.set('check')">Record a check</button>
          <button type="button" class="btn" (click)="adding.set('credit')">Add a credit</button>
          @if (!home()?.retired) { <button type="button" class="btn btn--primary" (click)="adding.set('charge')">Add a charge</button> }
        </div>
      }
    </div>
    @if (summary()) { <p class="muted">{{ summary() }}</p> }
    @if (home()?.retired) { <p><span class="pill">Retired</span> <span class="muted">It isn't charged any more. You can still {{ home()?.canWrite ? 'record' : 'see' }} what is paid.</span></p> }
    <div role="status">@if (done()) { <div class="alert alert--success"><span>{{ done() }}</span></div> }</div>
    <app-list-table heading="Ledger" noun="entries" [columns]="columns()" [rows]="home()?.items ?? []" [rowKey]="rowKey" [state]="state()"
                    [total]="home()?.total ?? 0" [offset]="offset()" emptyHeading="Nothing has been charged or paid yet." [emptyDetail]="firstDues()"
                    (pageChange)="goTo($event)" (retry)="load()">
      <ng-template appListCell="entry" let-row>
        <!-- One element: on a phone the cell lays its children side by side. -->
        <div>
          {{ row.description }}
          @if (row.undoneBy) { <span class="pill ledger__tag">Undone</span> }
          @if (row.reason) { <br /><span class="muted">Reason: {{ row.reason }}</span> }
        </div>
      </ng-template>
      <ng-template appListCell="date" let-row>{{ date(row.date) }}</ng-template>
      <ng-template appListCell="by" let-row>{{ enteredBy(row) }}</ng-template>
      <ng-template appListCell="amount" let-row>{{ money(row.charge - row.payment) }}</ng-template>
      <ng-template appListCell="balance" let-row>{{ money(row.balance) }}</ng-template>
      <ng-template appListCell="actions" let-row>
        @if (row.canUndo) { <button type="button" class="btn" [attr.aria-label]="'Undo ' + row.description + ', ' + date(row.date)" (click)="undoing.set(row)">Undo</button> }
      </ng-template>
    </app-list-table>
    @if (adding(); as kind) {
      <app-entry-dialog [communityId]="ctx.communityId()!" [home]="home()!" [kind]="kind" (added)="finish($event)" (dismissed)="close()" />
    }
    @if (undoing(); as entry) {
      <app-undo-entry-dialog [communityId]="ctx.communityId()!" [home]="home()!" [entry]="entry" (undone)="finish($event)" (dismissed)="close()" />
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .ledger__crumbs { list-style: none; display: flex; flex-wrap: wrap; gap: 6px; color: var(--ink-soft); }
    .ledger__tag { margin-left: 8px; }
  `],
})
export class HomeLedgerPageComponent {
  readonly ctx = libraryContext();
  private balances = inject(BalancesService);
  private router = inject(Router);
  private injector = inject(Injector);

  readonly money = money;
  readonly date = formatPlainDate;
  readonly rowKey = (row: LedgerEntry) => row.id;
  readonly columns = computed<ListColumn[]>(() => [
    { key: 'entry', label: 'Entry' }, { key: 'date', label: 'Date' }, { key: 'by', label: 'Entered by' },
    { key: 'amount', label: 'Amount', numeric: true }, { key: 'balance', label: 'Balance', numeric: true },
    ...(this.home()?.canWrite ? [{ key: 'actions', label: 'Actions' }] : []),
  ]);

  readonly homeId = computed(() => this.ctx.params().get('homeId'));
  readonly home = signal<HomeLedger | null>(null);
  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly offset = signal(0);
  readonly adding = signal<EntryKind | null>(null);
  readonly undoing = signal<LedgerEntry | null>(null);
  readonly done = signal('');

  readonly title = computed(() => this.home()?.address ?? 'Ledger');
  readonly summary = computed(() => {
    const h = this.home();
    if (!h) return '';
    return [h.ownerName || 'No owner', balanceInWords(h.balance), ...(h.nextDues ? [`next dues ${money(h.nextDues.amount)} on ${formatPlainDate(h.nextDues.date)}`] : [])].join(' · ');
  });
  readonly firstDues = computed(() => {
    const next = this.home()?.nextDues;
    return next ? `The first dues are ${money(next.amount)} on ${formatPlainDate(next.date)}.` : '';
  });
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');
  private seq = 0;

  constructor() {
    effect(() => {
      const community = this.ctx.communityId();
      this.homeId();
      untracked(() => {
        this.home.set(null);
        this.offset.set(0);
        this.done.set('');
        if (community) void this.load(); else void this.router.navigate(['/app/board/communities']);
      });
    });
  }

  enteredBy(entry: LedgerEntry): string {
    return entry.source === 'person' ? entry.enteredBy || 'Unknown' : entry.source === 'online' ? 'Online payment' : 'Automatic';
  }

  goTo(offset: number): void {
    this.offset.set(offset);
    void this.load();
  }

  /** An entry was added: it is the newest, so show the first page. */
  finish(message: string): void {
    this.adding.set(null);
    this.undoing.set(null);
    this.done.set(message);
    this.offset.set(0);
    void this.reload();
  }

  /** A refusal usually means the ledger is out of date, so show it as it is now. */
  close(): void {
    this.adding.set(null);
    this.undoing.set(null);
    void this.reload();
  }

  /** The button that opened the dialog can be gone now. Then the heading takes the focus, so that nobody starts again at the top of the page. */
  private async reload(): Promise<void> {
    await this.load();
    // After the new rows are shown, and after the closing dialog has given the focus back. Without scrolling: Safari
    // gives a clicked button no focus, so the page would jump there although the button is still in place.
    afterNextRender(() => setTimeout(() => {
      if (!document.activeElement || document.activeElement === document.body) this.heading().nativeElement.focus({ preventScroll: true });
    }), { injector: this.injector });
  }

  async load(): Promise<void> {
    const [communityId, homeId] = [this.ctx.communityId(), this.homeId()];
    if (!communityId || !homeId) return;
    const seq = ++this.seq;
    this.state.set('loading');
    try {
      const home = await this.balances.ledger(communityId, homeId, this.offset());
      if (seq !== this.seq) return;
      this.home.set(home);
      this.state.set('ready');
    } catch (err) {
      if (seq !== this.seq) return;
      const denied = refusalCodeOf(err) === 'FORBIDDEN';
      if (denied) this.home.set(null);
      this.state.set(denied ? 'denied' : 'error');
    }
  }
}
