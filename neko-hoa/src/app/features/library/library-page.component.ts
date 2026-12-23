import { Component, OnDestroy, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { DocumentHit, LibraryDocument, LibraryFilter, LibraryList, LibraryService } from '../../core/services/library.service';
import { CommunitySettingsService } from '../../core/services/community-settings.service';
import { ToastService } from '../../core/services/toast.service';
import { DocumentSearchComponent } from '../../shared/document-search.component';
import { PaginationComponent } from '../../shared/pagination.component';
import { AddDocumentDialogComponent } from './add-document-dialog.component';
import { WordGroupsComponent } from './word-groups.component';
import { runConversion, wait } from './conversion-runner';
import { libraryContext } from './library-context';
import { VISIBILITIES, errorMessage, inQueue, pagesLabel, statusLabel, statusTone } from './library-format';

const LIMIT = 25;

/**
 * 033 US2–US4: a community's documents. Board members and managers open it in board mode, Company
 * Administrators from the portfolio. While it's open it keeps the next waiting document converting.
 */
@Component({
  selector: 'app-library-page',
  standalone: true,
  imports: [RouterLink, DocumentSearchComponent, PaginationComponent, AddDocumentDialogComponent, WordGroupsComponent],
  template: `
    @if (ctx.inCompanyArea()) {
      <nav aria-label="Breadcrumb" class="lib__crumbs"><a class="link" routerLink="/app/company/portfolio">Portfolio</a> › {{ communityName() }}</nav>
    }
    <div class="page-header">
      <h1 class="page-title">Documents <span class="hand">library</span></h1>
      <div class="page-header__actions">
        <a class="btn" [routerLink]="ctx.link().concat('responsibilities')">Who's responsible</a>
        <a class="btn" [routerLink]="askLink()">Ask a question</a>
        <button type="button" class="btn btn--primary" [disabled]="!list()" (click)="adding.set(true)">Add a document</button>
      </div>
    </div>

    @if (!ctx.communityId()) {
      <div class="card"><p class="muted">No active community selected.</p></div>
    } @else {
      <app-document-search [community]="ctx.communityId()!" (open)="openHit($event)" (activeChange)="searching.set($event)" />

      @if (error()) {
        <div class="card" role="alert"><p>{{ error() }}</p><button type="button" class="btn lib__retry" (click)="load()">Try again</button></div>
      } @else if (!list()) {
        <p class="sr-only" role="status">Loading documents…</p>
        <div class="card" aria-hidden="true"><span class="skeleton skeleton--title"></span><span class="skeleton"></span><span class="skeleton skeleton--mid"></span></div>
      } @else if (!searching()) {
        <div class="tab-bar" role="group" aria-label="Filter documents">
          @for (f of filters(); track f.key) {
            <button type="button" class="tab" [class.tab--active]="filter() === f.key" [attr.aria-pressed]="filter() === f.key" (click)="setFilter(f.key)">{{ f.label }} · {{ f.count }}</button>
          }
        </div>
        <section class="card lib__card" aria-label="Documents">
          @if (list()!.items.length) {
            <div class="lib__scroll">
              <table class="data-table">
                <caption class="sr-only">Documents, with who can see them and their status</caption>
                <thead><tr><th scope="col">Document</th><th scope="col">Category</th><th scope="col">Who can see it</th><th scope="col">Status</th></tr></thead>
                <tbody>
                  @for (d of list()!.items; track d.id) {
                    <tr>
                      <td>
                        <a class="link lib__title" [routerLink]="ctx.link().concat(d.id)">{{ d.title }}</a>
                        <div class="muted"><span class="mono">D{{ d.number }}</span>@if (d.pageCount) { · {{ pages(d.pageCount) }} }</div>
                      </td>
                      <td>{{ d.category }}</td>
                      <td>{{ visibilities[d.visibility].label }}</td>
                      <td>
                        <span class="pill" [class]="tone(d)">{{ status(d) }}</span>
                        @if (d.conversionStatus === 'Converting' && d.pageCount) {
                          <progress class="lib__progress" [value]="d.pagesConverted" [max]="d.pageCount" [attr.aria-label]="'Converting ' + d.title"></progress>
                        }
                        @if (d.conversionStatus === 'Failed') { <div class="muted">{{ d.conversionError }}</div> }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
            <app-pagination [totalItems]="list()!.total" [limit]="limit" [offset]="offset()" noun="documents" (pageChange)="page($event)" />
          } @else {
            <div class="lib__empty">
              @if (filter() === 'all') {
                <p>Add your declaration, bylaws, rules or a contract, and people who may see it can search every page.</p>
                <button type="button" class="btn btn--primary" (click)="adding.set(true)">Add a document</button>
              } @else { <p class="muted">Nothing here.</p> }
            </div>
          }
        </section>
        <app-word-groups [communityId]="ctx.communityId()!" />
      }
    }

    @if (adding() && list(); as l) {
      <app-add-document-dialog [communityId]="ctx.communityId()!" [allowed]="l.allowedVisibilities" [maxFileBytes]="l.maxFileBytes"
                               [aiConversion]="l.aiConversion" (added)="onAdded($event)" (cancelled)="adding.set(false)" />
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .page-header__actions { flex-wrap: wrap; }
    a.btn { color: var(--ink); text-decoration: none; }
    .lib__crumbs { font-size: 12px; }
    .lib__card { padding: 0; overflow: hidden; }
    .lib__scroll { overflow-x: auto; }
    .lib__title { font-weight: 500; color: var(--ink); }
    .lib__progress { display: block; width: 140px; height: 8px; margin-top: 5px; accent-color: var(--violet); }
    .lib__empty { padding: 28px; text-align: center; }
    .lib__empty .btn, .lib__retry { margin-top: 12px; }
  `],
})
export class LibraryPageComponent implements OnDestroy {
  private library = inject(LibraryService);
  private settings = inject(CommunitySettingsService);
  private router = inject(Router);
  private toast = inject(ToastService);
  readonly ctx = libraryContext();
  /** 035 */
  readonly askLink = computed(() => this.ctx.inCompanyArea() ? ['/app/company/communities', this.ctx.communityId(), 'ask'] : ['/app/board/ask']);

  readonly limit = LIMIT;
  readonly visibilities = VISIBILITIES;
  readonly status = statusLabel;
  readonly tone = statusTone;
  readonly pages = pagesLabel;
  readonly list = signal<LibraryList | null>(null);
  readonly error = signal<string | null>(null);
  readonly filter = signal<LibraryFilter>('all');
  readonly offset = signal(0);
  readonly adding = signal(false);
  readonly searching = signal(false);
  readonly communityName = signal('Documents');
  readonly filters = computed<{ key: LibraryFilter; label: string; count: number }[]>(() => {
    const c = this.list()?.counts ?? { all: 0, needsReview: 0, failed: 0 };
    return [
      { key: 'all', label: 'All', count: c.all },
      { key: 'needsReview', label: 'Needs review', count: c.needsReview },
      { key: 'failed', label: 'Failed', count: c.failed },
    ];
  });
  private destroyed = false;
  private latest = 0;
  private converting = false;

  constructor() {
    effect(() => {
      const id = this.ctx.communityId();
      untracked(() => {
        this.list.set(null);
        this.offset.set(0);
        this.filter.set('all');
        this.searching.set(false);
        if (!id) return;
        void this.load();
        if (this.ctx.inCompanyArea())
          this.settings.getSettings(id).then(s => this.communityName.set(s.communityName), () => undefined);
      });
    });
  }

  ngOnDestroy(): void {
    this.destroyed = true;
  }

  async load(): Promise<void> {
    const id = this.ctx.communityId();
    if (!id) return;
    const request = ++this.latest;
    this.error.set(null);
    try {
      const list = await this.library.list(id, { filter: this.filter(), limit: LIMIT, offset: this.offset() });
      if (request !== this.latest || this.destroyed) return;
      this.list.set(list);
      void this.convertWaiting(id);
    } catch (e) {
      if (request === this.latest) this.error.set(errorMessage(e, "Couldn't load the documents."));
    }
  }

  setFilter(filter: LibraryFilter): void {
    this.filter.set(filter);
    this.offset.set(0);
    void this.load();
  }

  page(offset: number): void {
    this.offset.set(offset);
    void this.load();
  }

  onAdded(document: LibraryDocument): void {
    this.adding.set(false);
    this.toast.show(`Added ${document.title} as D${document.number}.`);
    this.filter.set('all');
    this.offset.set(0);
    void this.load();
  }

  openHit(hit: DocumentHit): void {
    void this.router.navigate(this.ctx.link().concat(hit.documentId), { queryParams: { page: hit.pageNumber } });
  }

  /** One document at a time, until none on this page is waiting. One that has to wait doesn't hold up the others. */
  private async convertWaiting(communityId: string): Promise<void> {
    if (this.converting) return;
    this.converting = true;
    const finished = new Set<string>();
    const notBefore = new Map<string, number>();
    const due = (d: LibraryDocument) => notBefore.get(d.id) ?? 0;
    let resumeAt = 0;
    const alive = () => !this.destroyed && this.ctx.communityId() === communityId;
    try {
      for (;;) {
        const waiting = this.list()?.items.filter(d => inQueue(d) && !finished.has(d.id)) ?? [];
        if (!waiting.length || !alive()) break;
        // The one that has waited longest, so a document held elsewhere doesn't keep the rest waiting.
        const next = waiting.reduce((a, b) => (due(b) < due(a) ? b : a));
        if (Math.max(due(next), resumeAt) > Date.now()) {
          // Short naps, so a document added meanwhile starts soon.
          await wait(1000);
          continue;
        }
        const ms = await runConversion({
          step: () => this.library.step(communityId, next.id), alive, onUpdate: d => this.replace(d), leaveWhenBusy: true,
        });
        if (!ms) {
          finished.add(next.id);
          continue;
        }
        notBefore.set(next.id, Date.now() + ms);
        // Without a time for its next try, the server itself may be at its limit: the others would hear the same.
        if (!this.list()?.items.find(d => d.id === next.id)?.conversionRetryAt) resumeAt = Date.now() + ms;
      }
    } finally {
      this.converting = false;
    }
    if (this.destroyed) return;
    const current = this.ctx.communityId();
    // The community changed meanwhile, and its own documents were waiting for this loop to end.
    if (current && current !== communityId) void this.convertWaiting(current);
    else if (finished.size) void this.load();
  }

  private replace(document: LibraryDocument): void {
    this.list.update(l => l && { ...l, items: l.items.map(d => (d.id === document.id ? document : d)) });
  }
}
