import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BoardService, MyCommunity } from '../../../core/services/board.service';
import { ListCellDirective, ListColumn, ListTableComponent } from '../../../shared/patterns/list-table.component';
import { refusalCodeOf, roleLabel } from '../../../shared/refusal-messages';

/** 025 FR-025, 044 US4: the communities a person serves in. Choosing one opens its Community Home. */
@Component({
  selector: 'app-board-communities',
  standalone: true,
  imports: [RouterLink, ListTableComponent, ListCellDirective],
  template: `
    <div><h1 class="page-title">My communities</h1><p class="muted">Choose the one you want to work in.</p></div>
    <app-list-table heading="Communities" noun="communities" [columns]="columns" [rows]="rows()" [rowKey]="rowKey" [state]="state()" [total]="total()" [offset]="offset()"
                    emptyHeading="You don't serve in any community." emptyDetail="If you think you should, ask the person who manages your community."
                    (pageChange)="load($event)" (retry)="load(offset())">
      <!-- Community Home makes the community in the address the active one. -->
      <ng-template appListCell="community" let-row><a class="link" routerLink="/app/board/home" [queryParams]="{ community: row.id }">{{ row.communityName }}</a></ng-template>
      <ng-template appListCell="role" let-row>{{ roles(row) }}</ng-template>
      <ng-template appListCell="status" let-row><span class="pill" [class.pill--ok]="row.status === 'Active'">{{ row.status }}</span></ng-template>
    </app-list-table>
  `,
  styles: [':host { display: flex; flex-direction: column; gap: 14px; }'],
})
export class CommunitiesComponent implements OnInit {
  private board = inject(BoardService);

  readonly columns: ListColumn[] = [{ key: 'community', label: 'Community' }, { key: 'role', label: 'Your role' }, { key: 'status', label: 'Status' }];
  readonly rowKey = (row: MyCommunity) => row.id;
  readonly rows = signal<MyCommunity[]>([]);
  readonly total = signal(0);
  readonly offset = signal(0);
  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  private seq = 0;

  ngOnInit(): void {
    void this.load(0);
  }

  async load(offset: number): Promise<void> {
    const seq = ++this.seq;
    this.offset.set(offset);
    this.state.set('loading');
    try {
      const page = await this.board.getMyCommunities(25, offset);
      if (seq !== this.seq) return;
      this.rows.set(page.items);
      this.total.set(page.total);
      this.state.set('ready');
    } catch (err) {
      if (seq === this.seq) this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }

  /** The API joins the roles of one community with a slash. */
  roles(row: MyCommunity): string {
    return row.role.split('/').map(roleLabel).join(', ');
  }
}
