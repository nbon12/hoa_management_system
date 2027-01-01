import { NgTemplateOutlet } from '@angular/common';
import {
  Component, ContentChildren, Directive, ElementRef, EventEmitter, Input, OnChanges, OnDestroy, Output, QueryList, SimpleChanges, TemplateRef, ViewChild, inject,
} from '@angular/core';
import { PaginationComponent } from '../pagination.component';
import { StateKind, StatePanelComponent } from './state-panel.component';

export interface ListColumn {
  key: string;
  label: string;
  sortable?: boolean;
  /** Right-aligned: money and counts. */
  numeric?: boolean;
}

export interface ListFilter {
  key: string;
  label: string;
  count: number;
}

export interface ListSort {
  key: string;
  dir: 'asc' | 'desc';
}

/** How long a pause in typing is, before the search runs. */
export const SEARCH_PAUSE_MS = 300;

let nextId = 1;

/** One column's cells: `<ng-template appListCell="owner" let-row>{{ row.owner }}</ng-template>`. */
@Directive({ selector: 'ng-template[appListCell]', standalone: true })
export class ListCellDirective {
  @Input({ required: true, alias: 'appListCell' }) key = '';
  readonly template = inject<TemplateRef<{ $implicit: unknown }>>(TemplateRef);
}

/**
 * 037 FR-005: a list in a card, with a heading, filters with counts, search, sortable columns, paging
 * and the five states. It holds no data and calls no server: the page loads what the outputs ask for
 * and passes the result back. The first column names the row.
 *
 * Project a `list-actions` element for the heading's buttons, and `list-empty` for the empty state's.
 * When the list is narrow, each row becomes a block (styles/_patterns.scss). The table roles are
 * written out because browsers drop them when `display` changes.
 */
@Component({
  selector: 'app-list-table',
  standalone: true,
  imports: [NgTemplateOutlet, PaginationComponent, StatePanelComponent],
  template: `
    <section class="card list" [attr.aria-labelledby]="id">
      <div class="list__head">
        <h2 class="section-title" #title [id]="id" tabindex="-1">{{ heading }}</h2>
        @if (state !== 'denied') { <div class="list__actions"><ng-content select="[list-actions]" /></div> }
      </div>
      @if (state !== 'denied' && (filters.length || searchPlaceholder || sortOptions.length)) {
        <div class="list__tools">
          @if (filters.length) {
            <div class="list__filters" role="group" [attr.aria-label]="'Filter ' + noun">
              @for (f of filters; track f.key) {
                <button type="button" class="btn list__filter" [attr.aria-pressed]="f.key === filter" (click)="pickFilter(f.key)">{{ f.label }} · {{ f.count }}</button>
              }
            </div>
          }
          @if (searchPlaceholder) {
            <div class="list__search">
              <label class="form-field__label" [attr.for]="id + '-search'">Search {{ noun }}</label>
              <input class="field" type="search" maxlength="100" #box [id]="id + '-search'" [placeholder]="searchPlaceholder" [value]="text" (input)="typed(box.value)" />
            </div>
          }
          @if (showsRows && sortOptions.length) {
            <div class="list__sort-by">
              <label class="form-field__label" [attr.for]="id + '-sort'">Sort by</label>
              <select class="field" #order [id]="id + '-sort'" (change)="sortFrom(order.value)">
                @if (!sort) { <option value="" selected>Choose…</option> }
                @for (o of sortOptions; track o.value) { <option [value]="o.value" [selected]="o.value === sortValue">{{ o.label }}</option> }
              </select>
            </div>
          }
        </div>
      }
      @if (showsRows) {
        @if (state === 'loading') { <p class="sr-only" role="status">Loading {{ noun }}…</p> }
        <div class="list__rows" [attr.aria-busy]="state === 'loading' ? 'true' : null">
          <table class="data-table list__table" role="table" [attr.aria-labelledby]="id">
            <thead role="rowgroup">
              <tr role="row">
                @for (c of columns; track c.key) {
                  <th scope="col" role="columnheader" [class.num]="c.numeric" [attr.aria-sort]="ariaSort(c)">
                    @if (c.sortable) {
                      <button type="button" class="list__sort" (click)="sortBy(c.key)">{{ c.label }}</button><span class="list__sort-label">{{ c.label }}</span>
                      @if (sort?.key === c.key) { <span aria-hidden="true"> {{ sort?.dir === 'asc' ? '↑' : '↓' }}</span> }
                    } @else { {{ c.label }} }
                  </th>
                }
              </tr>
            </thead>
            <tbody role="rowgroup">
              @for (row of rows; track rowKey(row)) {
                <tr role="row">
                  @for (c of columns; track c.key; let first = $first) {
                    @if (first) {
                      <th scope="row" role="rowheader"><ng-container [ngTemplateOutlet]="cell(c.key)" [ngTemplateOutletContext]="{ $implicit: row }" /></th>
                    } @else {
                      <td role="cell" [class.num]="c.numeric">
                        <span class="list__cell-label" aria-hidden="true">{{ c.label }}</span>
                        <span><ng-container [ngTemplateOutlet]="cell(c.key)" [ngTemplateOutletContext]="{ $implicit: row }" /></span>
                      </td>
                    }
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-pagination [totalItems]="total ?? rows.length" [limit]="total === null ? rows.length : limit" [offset]="total === null ? 0 : offset" [noun]="noun" (pageChange)="goTo($event)" />
      } @else {
        <app-state-panel [kind]="panel" [noun]="noun" [heading]="panel === 'empty' ? emptyHeading : ''" [detail]="panel === 'empty' ? emptyDetail : ''"
                         (retry)="tryAgain()" (clear)="clearAll()"><ng-content select="[list-empty]" /></app-state-panel>
      }
    </section>
  `,
})
export class ListTableComponent<T> implements OnChanges, OnDestroy {
  @Input({ required: true }) heading = '';
  /** What is listed, in the plural: "homes". */
  @Input({ required: true }) noun = '';
  @Input({ required: true }) columns: ListColumn[] = [];
  @Input({ required: true }) rows: T[] = [];
  @Input({ required: true }) rowKey!: (row: T) => unknown;
  @Input({ required: true }) state: 'loading' | 'ready' | 'error' | 'denied' = 'loading';

  /** Every matching row, not only the ones on this page. Without it, `rows` is taken to be all of them. */
  @Input() total: number | null = null;
  @Input() limit = 25;
  @Input() offset = 0;
  @Input() sort: ListSort | null = null;
  @Input() filters: ListFilter[] = [];
  @Input() filter = '';
  /**
   * The key of the filter that hides nothing, which may not be the one the page opens on. Its count
   * tells "there is nothing yet" from "nothing matches".
   */
  @Input() allFilter = 'all';
  /** What search looks at: "Address, owner or email". No text, no search box. */
  @Input() searchPlaceholder = '';
  @Input() search = '';
  @Input() emptyHeading = '';
  @Input() emptyDetail = '';

  @Output() readonly sortChange = new EventEmitter<ListSort>();
  @Output() readonly filterChange = new EventEmitter<string>();
  @Output() readonly searchChange = new EventEmitter<string>();
  /** The new offset. Also sent when the page shown turns out to be past the end, after a removal. */
  @Output() readonly pageChange = new EventEmitter<number>();
  @Output() readonly retry = new EventEmitter<void>();
  /** "Clear search and filters": the page resets both and loads once. */
  @Output() readonly cleared = new EventEmitter<void>();

  @ContentChildren(ListCellDirective) private cells!: QueryList<ListCellDirective>;
  @ViewChild('title', { static: true }) private title!: ElementRef<HTMLElement>;
  @ViewChild('box') private box?: ElementRef<HTMLInputElement>;

  readonly id = `list-${nextId++}`;
  /** What is in the search box. While the person types, it isn't overwritten by what the page sends back. */
  text = '';
  private asked = '';
  private pause: ReturnType<typeof setTimeout> | null = null;
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  /** A reload keeps the rows on the page, so that it doesn't jump. */
  get showsRows(): boolean {
    return this.rows.length > 0 && (this.state === 'ready' || this.state === 'loading');
  }

  get panel(): StateKind {
    if (this.state !== 'ready') return this.state;
    if ((this.total ?? 0) > 0) return this.lastOffset === this.offset ? 'error' : 'loading'; // past the end: see ngOnChanges
    if (this.asked.trim()) return 'no-match';
    const all = this.filters.find(f => f.key === this.allFilter);
    if (all) return all.count > 0 ? 'no-match' : 'empty';
    return this.filter && this.filter !== this.allFilter ? 'no-match' : 'empty';
  }

  private get lastOffset(): number {
    return Math.max(0, Math.ceil((this.total ?? 0) / this.limit) - 1) * this.limit;
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['search']) {
      this.asked = this.search;
      if (!this.box || document.activeElement !== this.box.nativeElement) this.text = this.search;
    }
    // Removing the last row of the last page leaves the person past the end: go to the page that is now last.
    if (this.state === 'ready' && !this.rows.length && (this.total ?? 0) > 0 && this.offset !== this.lastOffset) {
      const offset = this.lastOffset;
      queueMicrotask(() => this.pageChange.emit(offset));
    }
    // The rows are about to go, and a focused header button or link with them.
    if (!this.showsRows && this.host.nativeElement.querySelector('.list__rows')?.contains(document.activeElement)) this.title.nativeElement.focus();
  }

  /** For the "Sort by" menu, which stands in for the header buttons when the rows are blocks. */
  get sortOptions(): { value: string; label: string }[] {
    return this.columns.filter(c => c.sortable).flatMap(c => [
      { value: `${c.key}:asc`, label: `${c.label}, ascending` }, { value: `${c.key}:desc`, label: `${c.label}, descending` },
    ]);
  }

  get sortValue(): string {
    return this.sort ? `${this.sort.key}:${this.sort.dir}` : '';
  }

  ngOnDestroy(): void {
    this.stopWaiting();
  }

  cell(key: string): TemplateRef<{ $implicit: unknown }> | null {
    return this.cells?.find(c => c.key === key)?.template ?? null;
  }

  ariaSort(column: ListColumn): 'ascending' | 'descending' | 'none' | null {
    if (!column.sortable) return null;
    if (this.sort?.key !== column.key) return 'none';
    return this.sort.dir === 'asc' ? 'ascending' : 'descending';
  }

  sortBy(key: string): void {
    this.sortChange.emit({ key, dir: this.sort?.key === key && this.sort.dir === 'asc' ? 'desc' : 'asc' });
  }

  sortFrom(value: string): void {
    const at = value.lastIndexOf(':');
    if (at > 0) this.sortChange.emit({ key: value.slice(0, at), dir: value.slice(at + 1) === 'desc' ? 'desc' : 'asc' });
  }

  pickFilter(key: string): void {
    if (key !== this.filter) this.filterChange.emit(key);
  }

  typed(value: string): void {
    this.stopWaiting();
    this.text = value;
    this.pause = setTimeout(() => {
      this.pause = null;
      this.asked = value;
      this.searchChange.emit(value);
    }, SEARCH_PAUSE_MS);
  }

  clearAll(): void {
    this.stopWaiting();
    this.text = this.asked = '';
    if (this.box) {
      this.box.nativeElement.value = '';
      this.box.nativeElement.focus();
    } else {
      this.title.nativeElement.focus();
    }
    this.cleared.emit();
  }

  tryAgain(): void {
    this.title.nativeElement.focus();
    this.retry.emit();
  }

  goTo(offset: number): void {
    this.pageChange.emit(offset);
    this.title.nativeElement.focus();
  }

  private stopWaiting(): void {
    if (this.pause) clearTimeout(this.pause);
    this.pause = null;
  }
}
