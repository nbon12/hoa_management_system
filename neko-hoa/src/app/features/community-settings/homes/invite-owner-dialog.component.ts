import { Component, EventEmitter, Input, Output, inject, signal } from '@angular/core';
import { CommunitySettingsService } from '../../../core/services/community-settings.service';
import { Home } from '../../../core/services/homes.service';
import { RATE_LIMITED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';
import { ConfirmDialogComponent } from '../../../shared/patterns/confirm-dialog.component';

/** Whether "Invite owner" belongs beside the home. Without an owner email, adding one comes first. */
export function canInviteOwner(home: Home): boolean {
  return !home.retired && (home.access === 'NoResident' || home.access === 'InvitationExpired');
}

/** 038 US3: confirms one invitation to a home's owner, and sends it with 030's resident invitation. */
@Component({
  selector: 'app-invite-owner-dialog',
  standalone: true,
  imports: [ConfirmDialogComponent],
  template: `
    <app-confirm-dialog [heading]="'Invite the owner of ' + home.address + '?'" confirmLabel="Invite owner" busyLabel="Inviting…"
                        [happens]="happens" [unchanged]="[&quot;They can't see the home until they accept.&quot;]"
                        [busy]="busy()" [refusal]="refusal()" [canRetry]="canRetry()" (confirmed)="invite()" (dismissed)="dismissed.emit()" />
  `,
})
export class InviteOwnerDialogComponent {
  private settings = inject(CommunitySettingsService);

  @Input({ required: true }) communityId = '';
  @Input({ required: true }) communityName = '';
  @Input({ required: true }) home!: Home;
  @Input({ required: true }) sendsNow = true;
  /** What to tell the person. */
  @Output() readonly invited = new EventEmitter<string>();
  @Output() readonly dismissed = new EventEmitter<void>();

  readonly busy = signal(false);
  readonly refusal = signal('');
  readonly canRetry = signal(false);

  get happens(): string[] {
    const to = `${this.home.ownerName} gets an email at ${this.home.ownerEmail}`;
    return this.sendsNow ? [`${to}.`, 'The link in it works for 72 hours.'] : [`${to} when ${this.communityName} is marked Active.`, 'The link in it works for 72 hours from then.'];
  }

  async invite(): Promise<void> {
    this.busy.set(true);
    this.refusal.set('');
    try {
      await this.settings.inviteResident(this.communityId, this.home.homeId, this.home.ownerEmail ?? '');
      this.invited.emit(this.sendsNow ? `${this.home.ownerName} was invited.` : `${this.home.ownerName} will be invited when ${this.communityName} is marked Active.`);
    } catch (err) {
      const code = refusalCodeOf(err);
      this.canRetry.set(!code || code === 'RATE_LIMITED');
      this.refusal.set(code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : (code && serverMessageOf(err)) || "Couldn't send the invitation. Check your connection and try again.");
    } finally {
      this.busy.set(false);
    }
  }
}
