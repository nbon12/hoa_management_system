import { Component, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import { DocumentHit, LibraryService } from '../core/services/library.service';
import { PaginationComponent } from './pagination.component';

/**
 * 033 US1: search inside the documents the signed-in person may read. The server decides which those
 * are; `community` only narrows them. Each result names its page and emits `open`.
 */
@Component({
  selector: 'app-document-search',
  standalone: true,
  imports: [PaginationComponent],
  template: `
    <form role="search" class="ds" (submit)="$event.preventDefault(); search(box.value)">
      <label class="sr-only" for="ds-q">Search inside documents</label>
      <input #box id="ds-q" class="field" type="search" maxlength="200" autocomplete="off"
             placeholder="Search inside documents: “fence height”, “pool guests”…" (search)="box.value || clear()">
      <button type="submit" class="btn btn--primary" [disabled]="busy()">{{ busy() ? 'Searching…' : 'Search' }}</button>
      @if (query()) { <button type="button" class="btn btn--ghost" (click)="clear()">Clear</button> }
    </form>
    @if (error()) { <p class="field-error" role="alert">{{ error() }}</p> }
    @if (query() && !error()) {
      <section class="card ds__results" aria-labelledby="ds-title">
        <h2 class="section-title" id="ds-title" tabindex="-1" #title>Pages matching “{{ query() }}”</h2>
        @if (hits().length) {
          <ol class="ds__list">
            @for (h of hits(); track h.documentId + ':' + h.pageNumber) {
              <li>
                <button type="button" class="ds__hit" (click)="open.emit(h)">
                  <span class="ds__head">
                    <span class="cite-chip">D{{ h.number }} p.{{ h.pageNumber }}</span>
                    <b>{{ h.title }}</b>
                    <span class="muted">{{ h.communityName }}</span>
                    @if (h.reviewStatus === 'Draft') { <span class="pill">Draft</span> }
                  </span>
                  <span class="ds__snippet">@for (s of h.snippet; track $index) {@if (s.match) {<mark>{{ s.text }}</mark>} @else {<span>{{ s.text }}</span>}}</span>
                </button>
              </li>
            }
          </ol>
          <app-pagination [totalItems]="total()" [limit]="limit" [offset]="offset()" noun="pages" (pageChange)="load(query(), $event)" />
        } @else {
          <p class="muted" role="status">No page matches. Try fewer or different words.</p>
        }
      </section>
    }
  `,
  styles: [`
    :host { display: block; }
    #ds-title:focus { outline: none; }
    .ds { display: flex; flex-wrap: wrap; gap: 8px; }
    .ds .field { flex: 1 1 240px; }
    .ds__results { margin-top: 12px; }
    .ds__list { list-style: none; }
    .ds__hit {
      display: block; width: 100%; text-align: left; font: inherit; color: inherit; cursor: pointer;
      background: none; border: none; border-top: 1px dashed var(--line); padding: 10px 6px;
    }
    .ds__hit:hover { background: var(--pink); }
    .ds__hit:focus-visible { outline: 2px solid var(--violet); outline-offset: -2px; }
    .ds__head { display: flex; flex-wrap: wrap; gap: 8px; align-items: baseline; }
    .ds__snippet { display: block; margin-top: 4px; color: var(--ink-soft); }
    mark { background: none; color: var(--ink); font-weight: 700; }
  `],
})
export class DocumentSearchComponent {
  private library = inject(LibraryService);
  readonly community = input<string | undefined>(undefined);
  readonly open = output<DocumentHit>();
  /** True while results are on screen, so a page can hide its table. */
  readonly activeChange = output<boolean>();

  readonly limit = 8;
  readonly query = signal('');
  readonly hits = signal<DocumentHit[]>([]);
  readonly total = signal(0);
  readonly offset = signal(0);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  private readonly box = viewChild.required<ElementRef<HTMLInputElement>>('box');
  private readonly title = viewChild<ElementRef<HTMLElement>>('title');
  private latest = 0;

  search(text: string): void {
    const q = text.trim();
    if (q) void this.load(q, 0);
    else this.clear();
  }

  async load(q: string, offset: number): Promise<void> {
    const request = ++this.latest;
    this.busy.set(true);
    this.error.set(null);
    try {
      const page = await this.library.search(q, { community: this.community(), limit: this.limit, offset });
      if (request !== this.latest) return;
      this.hits.set(page.items);
      this.total.set(page.total);
      this.offset.set(offset);
      this.query.set(q);
      this.activeChange.emit(true);
      setTimeout(() => this.title()?.nativeElement.focus());
    } catch (e: any) {
      if (request !== this.latest) return;
      this.error.set(e?.status === 429 ? 'Too many searches. Wait a minute, then try again.' : "Couldn't search. Try again.");
    } finally {
      if (request === this.latest) this.busy.set(false);
    }
  }

  clear(): void {
    this.latest++;
    this.busy.set(false);
    this.box().nativeElement.value = '';
    this.query.set('');
    this.hits.set([]);
    this.error.set(null);
    this.activeChange.emit(false);
  }
}
