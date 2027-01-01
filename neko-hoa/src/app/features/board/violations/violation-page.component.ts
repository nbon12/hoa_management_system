import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ViolationAction, ViolationDetail, ViolationsService } from '../../../core/services/violations.service';
import { dayInZone, formatPlainDate } from '../../../shared/date-format';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { refusalCodeOf } from '../../../shared/refusal-messages';
import { ViolationPhotosComponent } from '../../../shared/violations/violation-photos.component';
import { ViolationDetailsComponent, ViolationHistoryComponent } from '../../../shared/violations/violation-record.component';
import { libraryContext } from '../../library/library-context';
import { ViolationActionDialogComponent } from './violation-action-dialog.component';

/** 041 US1, US3: one violation, for the people who run the community. Only a Community Manager can change it. */
@Component({
  selector: 'app-violation-page',
  standalone: true,
  imports: [RouterLink, StatePanelComponent, ViolationDetailsComponent, ViolationHistoryComponent, ViolationPhotosComponent, ViolationActionDialogComponent],
  template: `
    <nav aria-label="Breadcrumb"><ol class="vpg__crumbs">
      <li><a class="link" routerLink="/app/board/violations">Violations</a></li><li><span aria-hidden="true">› </span><span aria-current="page">{{ violation()?.title ?? 'Violation' }}</span></li>
    </ol></nav>
    <div class="page-header">
      <h1 class="page-title" #heading tabindex="-1">{{ violation()?.title ?? 'Violation' }}</h1>
      @if (violation(); as v) { @if (v.canManage) {
        <div class="page-header__actions">
          @if (v.status === 'open') {
            <button type="button" class="btn" (click)="open.set('messages')">Send a message</button>
            <button type="button" class="btn" (click)="open.set('fix-by')">Change the date</button>
            <button type="button" class="btn btn--primary" (click)="open.set('close')">Close violation</button>
          } @else { <button type="button" class="btn" (click)="open.set('reopen')">Reopen</button> }
        </div>
      } }
    </div>
    @if (violation(); as v) {
      <p class="muted">{{ v.address }}@if (v.ownerName) { · {{ v.ownerName }} }</p>
      @if (!v.canManage) { <p class="muted">Only a Community Manager can change this.</p> }
      @if (emailProblem(); as problem) {
        <div class="alert alert--error" role="status"><span>{{ problem.text }} @if (v.canManage) { <a class="link" routerLink="/app/board/settings/homes">{{ problem.link }}</a> }</span></div>
      }
      @if (saidFixedOn(); as when) {
        <div class="alert alert--success" role="status"><span>The owner says this is fixed ({{ when }}).@if (v.canManage) { Check it, then close it, or send a message if it isn't fixed. }</span></div>
      }
      <app-violation-details [v]="v" />
      <div class="vpg__cols">
        <app-violation-history [v]="v" />
        <app-violation-photos [photos]="v.photos" [timeZoneId]="v.timeZoneId" [load]="photo" />
      </div>
      @if (open(); as action) {
        <app-violation-action-dialog [communityId]="ctx.communityId()!" [violation]="v" [action]="action" [draft]="drafts()[action] ?? ''" [fallbackFocus]="heading"
                                     (done)="finished($event, action)" (dismissed)="leave(action, $event)" (reload)="leave(action, $event); load()" />
      }
    } @else {
      <app-state-panel [kind]="state() === 'denied' ? 'denied' : state() === 'error' ? 'error' : 'loading'" noun="this violation" (retry)="load()" />
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .vpg__crumbs { list-style: none; display: flex; flex-wrap: wrap; gap: 6px; color: var(--ink-soft); }
    .vpg__cols { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(280px, 100%), 1fr)); gap: 14px; align-items: start; }
  `],
})
export class ViolationPageComponent {
  readonly ctx = libraryContext();
  private router = inject(Router);
  private violations = inject(ViolationsService);

  readonly id = computed(() => this.ctx.params().get('violationId')!);
  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly violation = signal<ViolationDetail | null>(null);
  readonly open = signal<ViolationAction | null>(null);
  /** What was typed in a dialog that was left without sending. */
  readonly drafts = signal<Partial<Record<ViolationAction, string>>>({});
  readonly photo = (photoId: string) => this.violations.photo(this.ctx.communityId()!, this.id(), photoId);
  private seq = 0;

  /** Only the last email counts: once one gets through, the earlier problem is solved. */
  readonly emailProblem = computed(() => {
    switch (this.violation()?.entries.find(e => e.email)?.email) {
      case 'failed': return { text: "The owner didn't get your last email.", link: 'Check the owner email under Homes' };
      case 'noAddress': return { text: "The owner wasn't emailed, because this home has no owner email.", link: 'Add one under Homes' };
      default: return null;
    }
  });
  readonly saidFixedOn = computed(() => {
    const v = this.violation();
    const reply = v?.ownerSaysFixed ? v.entries.find(e => e.kind === 'replied') : undefined;
    return reply ? formatPlainDate(dayInZone(reply.at, v!.timeZoneId)) : '';
  });

  constructor() {
    effect(() => {
      const community = this.ctx.communityId();
      this.id();
      untracked(() => {
        if (!community) { void this.router.navigate(['/app/board/communities']); return; }
        this.violation.set(null);
        this.drafts.set({});
        this.open.set(null);
        void this.load();
      });
    });
  }

  async load(): Promise<void> {
    const seq = ++this.seq;
    this.state.set('loading');
    try {
      const v = await this.violations.get(this.ctx.communityId()!, this.id());
      if (seq !== this.seq) return;
      this.violation.set(v);
      this.state.set('ready');
    } catch (err) {
      if (seq !== this.seq) return;
      this.violation.set(null);
      this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }

  finished(after: ViolationDetail, action: ViolationAction): void {
    this.violation.set(after);
    this.leave(action, '');
  }

  leave(action: ViolationAction, typed: string): void {
    this.drafts.update(d => ({ ...d, [action]: typed }));
    this.open.set(null);
  }
}
