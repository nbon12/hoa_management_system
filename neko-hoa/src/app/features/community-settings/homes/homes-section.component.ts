import { CurrencyPipe } from '@angular/common';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ToastService } from '../../../core/services/toast.service';
import { Home, HomesPage, HomesService } from '../../../core/services/homes.service';
import { refusalCodeOf } from '../../../shared/refusal-messages';
import { ListCellDirective, ListColumn, ListFilter, ListSort, ListTableComponent } from '../../../shared/patterns/list-table.component';
import { CommunitySettingsContext } from '../community-settings-context';
import { HomeAccessPillComponent } from './home-access-pill.component';
import { HomeStatusDialogComponent } from './home-status-dialog.component';
import { InviteOwnerDialogComponent, canInviteOwner } from './invite-owner-dialog.component';
import { InviteOwnersComponent } from './invite-owners.component';

/** 038 US1: the Homes section of Community settings. The address opens the home's own page. */
@Component({
  selector: 'app-homes-section',
  standalone: true,
  imports: [CurrencyPipe, RouterLink, ListTableComponent, ListCellDirective, HomeAccessPillComponent, HomeStatusDialogComponent, InviteOwnerDialogComponent, InviteOwnersComponent],
  template: `
    <app-invite-owners [communityId]="communityId()" [communityName]="name()" (changed)="load()" #owners />
    <app-list-table heading="Homes" noun="homes" [columns]="columns()" [rows]="rows()" [rowKey]="rowKey" [state]="state()"
                    [total]="page()?.total ?? 0" [offset]="offset()" [sort]="sort()" [filters]="filters()" [filter]="filter()" allFilter="current"
                    [searchPlaceholder]="isEmpty() ? '' : 'Address, owner or email'" [search]="search()"
                    [emptyHeading]="name() + ' has no homes yet.'" [emptyDetail]="canWrite() ? 'Import them from a spreadsheet, or add them one at a time.' : ''"
                    (sortChange)="ask({ sort: $event })" (filterChange)="ask({ filter: $event })" (searchChange)="ask({ search: $event })"
                    (pageChange)="ask({ offset: $event })" (retry)="load()" (cleared)="ask({ filter: 'current', search: '' })">
      <!-- One element in each block: Angular projects a block only if it has a single root. -->
      @if (canWrite() && !isEmpty()) { <a list-actions class="btn" [routerLink]="to('import')">Import homes</a> }
      @if (canWrite() && (page()?.counts?.noResident ?? 0) > 0) { <button type="button" list-actions class="btn" (click)="owners.ask()">Invite owners</button> }
      @if (canWrite() && !isEmpty()) { <a list-actions class="btn btn--primary" [routerLink]="to('new')">Add a home</a> }
      <ng-template appListCell="address" let-row><a class="link" [routerLink]="to(row.homeId)">{{ row.address }}</a></ng-template>
      <ng-template appListCell="owner" let-row>{{ row.ownerName || 'No owner' }}<br /><span class="muted">{{ row.ownerEmail || 'No email' }}</span></ng-template>
      <ng-template appListCell="dues" let-row>{{ row.monthlyDues | currency }}</ng-template>
      <ng-template appListCell="dueDay" let-row>{{ row.dueDay }}</ng-template>
      <ng-template appListCell="access" let-row><app-home-access-pill [home]="row" /></ng-template>
      <ng-template appListCell="actions" let-row>
        @if (row.retired) {
          <button type="button" class="btn" [attr.aria-label]="'Bring back ' + row.address" (click)="bringingBack.set(row)">Bring back</button>
        }
        @if (canInvite(row)) {
          @if (row.ownerEmail) {
            <button type="button" class="btn" [attr.aria-label]="inviteLabel(row) + ', ' + row.address" (click)="inviting.set(row)">{{ inviteLabel(row) }}</button>
          } @else {
            <a class="link" [routerLink]="to(row.homeId)" [queryParams]="{ field: 'ownerEmail' }" [attr.aria-label]="'Add email, ' + row.address">Add email</a>
          }
        }
      </ng-template>
      @if (canWrite()) { <a list-empty class="btn btn--primary" [routerLink]="to('import')">Import homes</a> }
      @if (canWrite()) { <a list-empty class="btn" [routerLink]="to('new')">Add a home</a> }
    </app-list-table>
    @if (bringingBack(); as home) {
      <app-home-status-dialog [communityId]="communityId()" [home]="home" (done)="onDone($event)" (dismissed)="bringingBack.set(null)" />
    }
    @if (inviting(); as home) {
      <app-invite-owner-dialog [communityId]="communityId()" [communityName]="name()" [home]="home" [sendsNow]="sendsNow()"
                               (invited)="onDone($event)" (dismissed)="inviting.set(null)" />
    }
  `,
  styles: [`:host { display: flex; flex-direction: column; gap: 12px; }`],
})
export class HomesSectionComponent {
  private ctx = inject(CommunitySettingsContext);
  private homes = inject(HomesService);
  private toasts = inject(ToastService);

  readonly columns = computed<ListColumn[]>(() => [
    { key: 'address', label: 'Address', sortable: true }, { key: 'owner', label: 'Owner', sortable: true },
    { key: 'dues', label: 'Monthly dues', numeric: true }, { key: 'dueDay', label: 'Due day', numeric: true },
    { key: 'access', label: 'Resident access' }, ...(this.canWrite() ? [{ key: 'actions', label: 'Actions' }] : []),
  ]);
  readonly rowKey = (home: Home) => home.homeId;

  readonly communityId = computed(() => this.ctx.communityId() ?? '');
  readonly sendsNow = computed(() => this.ctx.settings()?.status === 'Active');
  readonly inviting = signal<Home | null>(null);
  readonly bringingBack = signal<Home | null>(null);
  readonly canInvite = canInviteOwner;
  readonly name = computed(() => this.ctx.settings()?.communityName ?? '');
  readonly page = signal<HomesPage | null>(null);
  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly rows = computed(() => this.page()?.items ?? []);
  readonly canWrite = computed(() => this.page()?.canWrite ?? false);
  /** No home at all, not even a retired one. */
  readonly isEmpty = computed(() => {
    const counts = this.page()?.counts;
    return !!counts && counts.current + counts.retired === 0;
  });
  readonly filters = computed<ListFilter[]>(() => {
    const c = this.page()?.counts;
    if (!c || this.isEmpty()) return [];
    return [
      { key: 'current', label: 'Current', count: c.current }, { key: 'noResident', label: 'No resident', count: c.noResident },
      { key: 'invited', label: 'Invited', count: c.invited }, { key: 'retired', label: 'Retired', count: c.retired },
    ];
  });

  readonly filter = signal('current');
  readonly search = signal('');
  readonly sort = signal<ListSort>({ key: 'address', dir: 'asc' });
  readonly offset = signal(0);
  private seq = 0;

  constructor() {
    effect(() => {
      if (this.ctx.communityId()) untracked(() => void this.load());
    });
  }

  /** Router commands for a page below this section. */
  to(path: string): string[] {
    const id = this.ctx.communityId() ?? '';
    return this.ctx.mode() === 'company' ? ['/app/company/communities', id, 'settings', 'homes', path] : ['/app/board/settings/homes', path];
  }

  inviteLabel(home: Home): string {
    return home.access === 'InvitationExpired' ? 'Invite again' : 'Invite owner';
  }

  onDone(message: string): void {
    this.inviting.set(null);
    this.bringingBack.set(null);
    this.toasts.show(message);
    void this.load();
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
      const page = await this.homes.list(id, {
        filter: this.filter(), search: this.search(), sort: this.sort().key, dir: this.sort().dir, offset: this.offset(),
      });
      if (seq !== this.seq) return;
      this.page.set(page);
      this.state.set('ready');
    } catch (err) {
      if (seq !== this.seq) return;
      this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }
}
