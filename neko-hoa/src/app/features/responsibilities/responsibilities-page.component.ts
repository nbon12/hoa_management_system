import { Component, ElementRef, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { LibraryService } from '../../core/services/library.service';
import {
  DraftResult, Responsibility, ResponsibilityList, ResponsibilityService, ResponsibilitySource, ResponsibilityStatus,
} from '../../core/services/responsibility.service';
import { ToastService } from '../../core/services/toast.service';
import { openInTab } from '../../shared/open-in-tab';
import { PaginationComponent } from '../../shared/pagination.component';
import { libraryContext } from '../library/library-context';
import { VISIBILITIES, errorMessage } from '../library/library-format';
import { DraftRowsDialogComponent } from './draft-rows-dialog.component';
import { ResponsibilityDialogComponent } from './responsibility-dialog.component';
import { CONFIDENCES, sourceLabel } from './responsibility-format';

const LIMIT = 25;

/**
 * 036 US1: who maintains, pays for and insures what. The AI and managers propose rows; a board member
 * accepts or rejects each one. Accepted rows answer questions here and in connected AI assistants.
 */
@Component({
  selector: 'app-responsibilities-page',
  standalone: true,
  imports: [RouterLink, DatePipe, PaginationComponent, DraftRowsDialogComponent, ResponsibilityDialogComponent],
  template: `
    @if (ctx.communityId()) { <nav aria-label="Breadcrumb" class="rs__crumbs"><a class="link" [routerLink]="ctx.link()">Documents</a> › Who's responsible</nav> }
    <div class="page-header">
      <h1 class="page-title" #heading tabindex="-1">Who's <span class="hand">responsible</span></h1>
      <div class="page-header__actions">
        <button type="button" class="btn" [disabled]="!list()" (click)="editing.set('new')">Add a row</button>
        @if (list()?.draftingAvailable) { <button type="button" class="btn btn--primary" (click)="drafting.set(true)">Draft from a document</button> }
      </div>
    </div>

    @if (!ctx.communityId()) {
      <div class="card"><p class="muted">No active community selected.</p></div>
    } @else {
      <p class="muted">Questions like “who repairs the roof?” are answered from this list first. Only accepted rows count.</p>
      @if (error()) {
        <div class="card" role="alert"><p>{{ error() }}</p><button type="button" class="btn rs__gap" (click)="load()">Try again</button></div>
      } @else if (!list()) {
        <p class="sr-only" role="status">Loading the list…</p>
        <div class="card" aria-hidden="true"><span class="skeleton skeleton--title"></span><span class="skeleton"></span><span class="skeleton skeleton--mid"></span></div>
      } @else {
        <div class="tab-bar" role="group" aria-label="Filter rows">
          @for (t of tabs(); track t.key) {
            <button type="button" class="tab" [class.tab--active]="status() === t.key" [attr.aria-pressed]="status() === t.key" (click)="show(t.key)">{{ t.label }} · {{ t.count }}</button>
          }
        </div>
        @if (status() === 'Proposed' && !list()!.canDecide && list()!.items.length) { <p class="muted">You can prepare these rows. A board member accepts them.</p> }

        @if (differing().length) {
          <div class="card card--dashed" role="group" aria-labelledby="rs-differing">
            <h2 class="section-title" id="rs-differing">Look at these rows again</h2>
            <p>That document adds to or contradicts rows already on the list. They haven't been changed.</p>
            <ul class="rs__differing">@for (d of differing(); track d.item) { <li><strong>{{ d.item }}</strong>: {{ d.pages.length === 1 ? 'page' : 'pages' }} {{ d.pages.join(', ') }}</li> }</ul>
            <button type="button" class="btn" (click)="differing.set([])">Done</button>
          </div>
        }

        <ul class="rs__rows">
          @for (r of list()!.items; track r.id) {
            <li class="card">
              <article [attr.aria-labelledby]="'rs-' + r.id">
                <h2 class="section-title" [id]="'rs-' + r.id">{{ r.item }}</h2>
                @if (r.aliases.length) { <p class="muted">Also: {{ r.aliases.join(', ') }}</p> }
                <dl class="rs__parties">
                  <div><dt>Maintains</dt><dd>{{ r.maintains.label }}</dd></div>
                  <div><dt>Pays</dt><dd>{{ r.pays.label }}</dd></div>
                  <div><dt>Insures</dt><dd>{{ r.insures.label }}</dd></div>
                </dl>
                @if (r.notes) { <p class="rs__notes">{{ r.notes }}</p> }
                <ul class="rs__sources" aria-label="Pages that say so">
                  @for (s of r.sources; track $index) {
                    <li><button type="button" class="rs__source" [attr.aria-label]="'Open ' + s.title + ', page ' + s.pageNumber" (click)="open(s)">{{ label(s) }}</button>
                      @if (s.excerpt) { <q>{{ s.excerpt }}</q> } @else { <span class="muted">{{ s.title }}</span> }</li>
                  } @empty { <li class="muted">No page yet.</li> }
                </ul>
                <p class="rs__facts">
                  <span class="pill" [class.pill--ok]="r.confidence === 'Confirmed'" [class.pill--warn]="r.confidence === 'Conflict'">{{ confidences[r.confidence].label }}</span>
                  <span class="pill">Seen by: {{ visibilities[r.visibility].label }}</span>
                  @if (r.drafted && r.status === 'Proposed') { <span class="pill">Drafted by AI</span> }
                  @if (r.decidedAt) { <span class="muted">{{ r.status }}@if (r.decidedBy) { by {{ r.decidedBy }}}, {{ r.decidedAt | date:'MMM d, y' }}</span> }
                </p>
                <div class="rs__actions">
                  @if (list()!.canDecide) {
                    @if (r.status !== 'Accepted') { <button type="button" class="btn btn--primary" [disabled]="busy()" [attr.aria-label]="'Accept: ' + r.item" (click)="decide(r, true)">Accept</button> }
                    @if (r.status !== 'Rejected') { <button type="button" class="btn" [disabled]="busy()" [attr.aria-label]="(r.status === 'Accepted' ? 'Stop using: ' : 'Reject: ') + r.item" (click)="decide(r, false)">{{ r.status === 'Accepted' ? 'Stop using' : 'Reject' }}</button> }
                  }
                  @if (list()!.canDecide || r.status !== 'Accepted') { <button type="button" class="btn btn--ghost" [disabled]="busy()" [attr.aria-label]="'Edit: ' + r.item" (click)="editing.set(r)">Edit</button> }
                </div>
              </article>
            </li>
          } @empty {
            <li class="card card--dashed">
              @if (status() === 'Proposed') {
                <p>Nothing to check.@if (!list()!.counts.accepted) { {{ list()!.draftingAvailable ? 'Draft rows from your declaration to get started.' : 'Add a row for the things people ask about most.' }} }</p>
              } @else { <p class="muted">Nothing here.</p> }
            </li>
          }
        </ul>
        <app-pagination [totalItems]="list()!.total" [limit]="limit" [offset]="offset()" noun="rows" (pageChange)="page($event)" />
      }
    }

    @if (editing(); as e) {
      <app-responsibility-dialog [communityId]="ctx.communityId()!" [list]="list()!" [row]="e === 'new' ? null : e" (saved)="onSaved($event)" (cancelled)="editing.set(null); load()" />
    }
    @if (drafting()) { <app-draft-rows-dialog [communityId]="ctx.communityId()!" (drafted)="onDrafted($event)" (cancelled)="drafting.set(false)" /> }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .rs__crumbs { font-size: 12px; }
    .rs__gap { margin-top: 12px; }
    .rs__rows, .rs__sources { list-style: none; display: flex; flex-direction: column; }
    .rs__differing { margin: 8px 0 12px 18px; }
    .rs__rows { gap: 12px; }
    .rs__sources { gap: 6px; margin: 10px 0; font-size: 13px; }
    .rs__parties { display: grid; grid-template-columns: repeat(auto-fit, minmax(130px, 1fr)); gap: 8px 16px; margin: 10px 0; }
    dt { font-size: 11px; color: var(--ink-soft); }
    dd { font-weight: 500; overflow-wrap: anywhere; }
    .rs__notes { font-size: 13px; }
    .rs__source { margin-right: 6px; min-height: 28px; padding: 2px 10px; border: 1px solid var(--violet); border-radius: 999px; background: var(--lav); color: var(--ink); font: 500 12px "Geist Mono", ui-monospace, monospace; cursor: pointer; }
    .rs__facts, .rs__actions { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
    .rs__actions { margin-top: 12px; }
    .rs__actions .btn { min-height: 40px; }
  `],
})
export class ResponsibilitiesPageComponent {
  private service = inject(ResponsibilityService);
  private library = inject(LibraryService);
  private toast = inject(ToastService);
  readonly ctx = libraryContext();
  readonly limit = LIMIT;
  readonly label = sourceLabel;
  readonly confidences = CONFIDENCES;
  readonly visibilities = VISIBILITIES;

  readonly list = signal<ResponsibilityList | null>(null);
  readonly status = signal<ResponsibilityStatus>('Proposed');
  readonly offset = signal(0);
  readonly error = signal('');
  readonly busy = signal(false);
  readonly editing = signal<Responsibility | 'new' | null>(null);
  readonly drafting = signal(false);
  /** What the last drafting found that rows already on the list don't say. */
  readonly differing = signal<DraftResult['differing']>([]);
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');
  /** Only the newest request may fill the page. */
  private request = 0;

  readonly tabs = computed(() => {
    const c = this.list()?.counts;
    return [
      { key: 'Proposed' as const, label: 'To check', count: c?.proposed ?? 0 },
      { key: 'Accepted' as const, label: 'In use', count: c?.accepted ?? 0 },
      { key: 'Rejected' as const, label: 'Rejected', count: c?.rejected ?? 0 },
    ];
  });

  constructor() {
    effect(() => {
      const id = this.ctx.communityId();
      untracked(() => {
        this.list.set(null);
        this.editing.set(null);
        this.drafting.set(false);
        this.differing.set([]);
        this.status.set('Proposed');
        this.offset.set(0);
        if (id) void this.load();
      });
    });
  }

  async load(): Promise<void> {
    const mine = ++this.request;
    this.error.set('');
    try {
      const list = await this.service.list(this.ctx.communityId()!, { status: this.status(), limit: LIMIT, offset: this.offset() });
      if (mine !== this.request) return;
      // The last row of the last page was just decided.
      if (!list.items.length && this.offset() > 0) return this.page(Math.max(0, this.offset() - LIMIT));
      this.list.set(list);
    } catch (e) {
      if (mine === this.request) this.error.set(errorMessage(e, "Couldn't load the list."));
    }
  }

  show(status: ResponsibilityStatus): Promise<void> {
    this.status.set(status);
    return this.page(0);
  }

  page(offset: number): Promise<void> {
    this.offset.set(offset);
    return this.load();
  }

  async decide(row: Responsibility, accept: boolean): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await this.service.decide(this.ctx.communityId()!, row, accept);
      this.toast.show(accept ? `“${row.item}” is in use.` : row.status === 'Accepted' ? `“${row.item}” is no longer used.` : `“${row.item}” is rejected.`);
      await this.load();
      // The row has left this tab, and its button with it.
      this.heading().nativeElement.focus();
    } catch (e) {
      this.toast.show(errorMessage(e, "Couldn't save that. Try again."));
      await this.load();
    } finally {
      this.busy.set(false);
    }
  }

  onSaved(row: Responsibility): Promise<void> {
    const added = this.editing() === 'new';
    this.editing.set(null);
    this.toast.show(added ? `“${row.item}” is added. A board member accepts it under To check.` : 'Row saved.');
    return added ? this.show('Proposed') : this.load();
  }

  onDrafted(result: DraftResult): Promise<void> {
    this.drafting.set(false);
    this.differing.set(result.differing);
    const parts = [result.added === 0 ? 'No new rows found.' : result.added === 1 ? '1 row to check.' : `${result.added} rows to check.`];
    if (result.alreadyListed) parts.push(`${result.alreadyListed} already on the list.`);
    if (result.differing.length) parts.push(`${result.differing.length === 1 ? '1 of those needs' : `${result.differing.length} of those need`} another look.`);
    if (result.pagesLeft) parts.push(`${result.pagesLeft} of the document's pages weren't read.`);
    this.toast.show(parts.join(' '));
    return this.show('Proposed');
  }

  async open(source: ResponsibilitySource): Promise<void> {
    try {
      await openInTab(() => this.library.link(source.documentId, source.pageNumber));
    } catch {
      this.toast.show("Couldn't open that page. Try again.");
    }
  }
}
