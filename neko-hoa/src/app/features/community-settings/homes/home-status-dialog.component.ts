import { formatCurrency } from '@angular/common';
import { Component, EventEmitter, Input, Output, inject, signal } from '@angular/core';
import { Home, HomeDetail, HomesService } from '../../../core/services/homes.service';
import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';
import { ConfirmDialogComponent } from '../../../shared/patterns/confirm-dialog.component';

/**
 * 038 US4: confirms retiring a current home, or bringing a retired one back. It lists only the
 * effects that apply to this home, so nobody thinks that people are emailed when they aren't.
 */
@Component({
  selector: 'app-home-status-dialog',
  standalone: true,
  imports: [ConfirmDialogComponent],
  template: `
    <app-confirm-dialog [heading]="(home.retired ? 'Bring back ' : 'Retire ') + home.address + '?'" [confirmLabel]="home.retired ? 'Bring back' : 'Retire home'"
                        [danger]="!home.retired" [happens]="happens" [unchanged]="unchanged" [busy]="busy()" [refusal]="refusal()" [canRetry]="canRetry()"
                        (confirmed)="confirm()" (dismissed)="dismissed.emit()" />
  `,
})
export class HomeStatusDialogComponent {
  private homes = inject(HomesService);

  @Input({ required: true }) communityId = '';
  @Input({ required: true }) home!: Home;
  /** What the home has to lose. Only needed to retire it. */
  @Input() detail: HomeDetail | null = null;
  /** What to tell the person. */
  @Output() readonly done = new EventEmitter<string>();
  @Output() readonly dismissed = new EventEmitter<void>();

  readonly busy = signal(false);
  readonly refusal = signal('');
  readonly canRetry = signal(false);

  get happens(): string[] {
    if (this.home.retired) return ['Dues can be charged to it again.', 'Its owner can be invited.'];
    return [
      'No more dues are charged to it.',
      ...(this.detail?.autopay ? [this.hasResident ? 'Its autopay ends, and its residents are emailed about it.' : 'Its autopay ends.'] : []),
      ...(this.detail?.openInvitations ? [this.detail.openInvitations === 1 ? 'Its open invitation stops working.' : 'Its open invitations stop working.'] : []),
    ];
  }

  get unchanged(): string[] {
    if (this.home.retired) return ['Autopay stays off until a resident turns it on.', 'Its account number and history are the same.'];
    const balance = this.detail?.balance ?? null;
    return [
      balance === null ? 'Anything it owes stays.' : balance > 0 ? `It still owes ${formatCurrency(balance, 'en-US', '$')}.`
        : balance < 0 ? `It still has a credit of ${formatCurrency(-balance, 'en-US', '$')}.` : 'It owes nothing.',
      ...(this.hasResident ? ['Its residents can still see its history and pay what it owes.'] : []),
      'Its history stays, and you can bring it back later.',
    ];
  }

  async confirm(): Promise<void> {
    const { homeId, address, retired } = this.home;
    this.busy.set(true);
    this.refusal.set('');
    try {
      await (retired ? this.homes.bringBack(this.communityId, homeId) : this.homes.retire(this.communityId, homeId));
      this.done.emit(retired ? `${address} is a current home again.` : `${address} was retired.`);
    } catch (err) {
      const code = refusalCodeOf(err);
      this.canRetry.set(!code || code === 'RATE_LIMITED');
      this.refusal.set(code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : (code && serverMessageOf(err)) || SAVE_FAILED_MESSAGE);
    } finally {
      this.busy.set(false);
    }
  }

  private get hasResident(): boolean {
    return this.home.access === 'HasAccess';
  }
}
