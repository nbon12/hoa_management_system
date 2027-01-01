import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { PostMailService } from '../../../core/services/post-mail.service';
import { PostRow, PostsPage, PostsService } from '../../../core/services/posts.service';
import { formatDateTimeInZone } from '../../../shared/date-format';
import { ListCellDirective, ListColumn, ListFilter, ListSort, ListTableComponent } from '../../../shared/patterns/list-table.component';
import { refusalCodeOf } from '../../../shared/refusal-messages';
import { libraryContext } from '../../library/library-context';
import { RemovePostDialogComponent } from './remove-post-dialog.component';

/** 040 US1, US2: the community's announcements and events, for Community Managers and Board Members. */
@Component({
  selector: 'app-posts-page',
  standalone: true,
  imports: [RouterLink, ListTableComponent, ListCellDirective, RemovePostDialogComponent],
  template: `
    <div><h1 class="page-title">Announcements and events</h1><p class="muted">What residents see under Announcements and Calendar.</p></div>
    <div role="status">
      @if (mail.state(); as m) {
        <div class="alert alert--success"><span>“{{ m.title }}” is published.
          @switch (m.phase) {
            @case ('sending') { Emailing residents: {{ m.sent }} of {{ m.total }} sent. You can keep working. }
            @case ('waiting') { {{ m.sent }} of {{ m.total }} emails were sent. The rest go out within half an hour. }
            @default {
              @if (m.failed) { {{ m.sent }} of {{ m.total }} emails were sent, and {{ m.failed }} couldn't be delivered. }
              @else { {{ m.total === 1 ? '1 resident was' : m.total + ' residents were' }} emailed. }
            }
          }
        </span></div>
      }
    </div>
    <app-list-table heading="Posts" noun="posts" [columns]="columns" [rows]="rows()" [rowKey]="rowKey" [state]="state()"
                    [total]="page()?.total ?? 0" [offset]="offset()" [sort]="sort()" [filters]="filters()" [filter]="filter()"
                    [searchPlaceholder]="isEmpty() ? '' : 'Title'" [search]="search()"
                    emptyHeading="Nothing has been posted yet." emptyDetail="Residents see announcements in their feed and events on their calendar."
                    (sortChange)="ask({ sort: $event })" (filterChange)="ask({ filter: $event })" (searchChange)="ask({ search: $event })"
                    (pageChange)="ask({ offset: $event })" (retry)="load()" (cleared)="ask({ filter: 'all', search: '' })">
      <!-- One element in each @if: Angular projects a block into a slot only when it has a single root. -->
      @if (!isEmpty()) { <a list-actions class="btn" routerLink="/app/board/posts/events/new">Add an event</a> }
      @if (!isEmpty()) { <a list-actions class="btn btn--primary" routerLink="/app/board/posts/announcements/new">Write an announcement</a> }
      <ng-template appListCell="title" let-row>
        <a class="link" [routerLink]="['/app/board/posts', row.kind + 's', row.id]">{{ row.title }}</a>
        @if (row.pinned) { <span class="pill pill--rose posts__pin">Pinned</span> }
      </ng-template>
      <ng-template appListCell="kind" let-row>{{ row.kind === 'event' ? 'Event' : 'Announcement' }}</ng-template>
      <ng-template appListCell="status" let-row>
        @switch (row.status) {
          @case ('published') { <span class="pill pill--ok">Published</span> }
          @case ('draft') { <span class="pill pill--warn">Draft</span> }
          @default { <span class="pill">Scheduled</span><br /><span class="muted">Residents see it {{ time(row.publishAt) }}</span> }
        }
      </ng-template>
      <ng-template appListCell="date" let-row>{{ date(row) }}</ng-template>
      <ng-template appListCell="going" let-row>{{ row.going ?? '–' }}</ng-template>
      <ng-template appListCell="actions" let-row>
        <button type="button" class="btn" [attr.aria-label]="'Remove ' + row.title" (click)="removing.set(row)">Remove</button>
      </ng-template>
      <a list-empty class="btn btn--primary" routerLink="/app/board/posts/announcements/new">Write an announcement</a>
      <a list-empty class="btn" routerLink="/app/board/posts/events/new">Add an event</a>
    </app-list-table>
    @if (removing(); as row) {
      <app-remove-post-dialog [communityId]="ctx.communityId()!" [post]="{ id: row.id, kind: row.kind, title: row.title, status: row.status, going: row.going, startsAt: row.kind === 'event' ? row.date : null }" (removed)="removed()" (dismissed)="dismissed()" />
    }
  `,
  styles: [':host { display: flex; flex-direction: column; gap: 14px; }', '.posts__pin { margin-left: 8px; }', 'a.btn { text-decoration: none; }'],
})
export class PostsPageComponent {
  readonly ctx = libraryContext();
  readonly mail = inject(PostMailService);
  private posts = inject(PostsService);
  private router = inject(Router);

  readonly columns: ListColumn[] = [
    { key: 'title', label: 'Title', sortable: true }, { key: 'kind', label: 'Type' }, { key: 'status', label: 'Status' },
    { key: 'date', label: 'Date', sortable: true }, { key: 'going', label: 'Going', numeric: true }, { key: 'actions', label: 'Actions' },
  ];
  readonly rowKey = (row: PostRow) => row.id;

  readonly page = signal<PostsPage | null>(null);
  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly rows = computed(() => this.page()?.items ?? []);
  readonly isEmpty = computed(() => this.page()?.counts.all === 0);
  readonly filters = computed<ListFilter[]>(() => {
    const c = this.page()?.counts;
    if (!c || !c.all) return [];
    return [
      { key: 'all', label: 'All', count: c.all }, { key: 'published', label: 'Published', count: c.published },
      { key: 'scheduled', label: 'Scheduled', count: c.scheduled }, { key: 'draft', label: 'Drafts', count: c.draft },
    ];
  });

  readonly filter = signal('all');
  readonly search = signal('');
  readonly sort = signal<ListSort>({ key: 'date', dir: 'desc' });
  readonly offset = signal(0);
  readonly removing = signal<PostRow | null>(null);
  private seq = 0;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.mail.seen());
    effect(() => {
      const community = this.ctx.communityId();
      untracked(() => {
        // Several communities and none chosen: choose one first.
        if (community) void this.load(); else void this.router.navigate(['/app/board/communities']);
      });
    });
  }

  time(at: string | null): string {
    return at ? formatDateTimeInZone(at, this.page()?.timeZoneId) : '';
  }

  date(row: PostRow): string {
    if (row.kind === 'event') return `Starts ${this.time(row.date)}`;
    if (row.status === 'scheduled') return '–';
    return `${row.status === 'draft' ? 'Edited' : 'Published'} ${this.time(row.date)}`;
  }

  /** What the list asked for. Anything but a new page starts again at the first one. */
  ask(change: { filter?: string; search?: string; sort?: ListSort; offset?: number }): void {
    if (change.filter !== undefined) this.filter.set(change.filter);
    if (change.search !== undefined) this.search.set(change.search);
    if (change.sort) this.sort.set(change.sort);
    this.offset.set(change.offset ?? 0);
    void this.load();
  }

  removed(): void {
    this.removing.set(null);
    void this.load();
  }

  /** A refusal usually means the list is out of date, so show it as it is now. */
  dismissed(): void {
    this.removing.set(null);
    void this.load();
  }

  async load(): Promise<void> {
    const id = this.ctx.communityId();
    if (!id) return;
    const seq = ++this.seq;
    this.state.set('loading');
    try {
      const page = await this.posts.list(id, {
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
