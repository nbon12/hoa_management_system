import { Component, EventEmitter, Input, Output, computed, inject, signal } from '@angular/core';
import { HomesService, OwnerInvitationsPreview, OwnerLeftOut } from '../../../core/services/homes.service';
import { RATE_LIMITED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';
import { ConfirmDialogComponent } from '../../../shared/patterns/confirm-dialog.component';

/**
 * 038 US3: invites the owners of every home that needs it. Says first how many that is, then goes
 * through the homes in the server's batches, and reports who was left out. If it stops halfway, the
 * invitations already made stay, and asking again invites only the rest.
 */
@Component({
  selector: 'app-invite-owners',
  standalone: true,
  imports: [ConfirmDialogComponent],
  template: `
    @if (problem()) { <div class="alert alert--error" role="alert"><span>{{ problem() }}</span></div> }
    @if (running()) { <p role="status">Inviting owners… {{ done() }} of {{ preview()?.ready }} homes done.</p> }
    @if (finished()) {
      @if (invited()) { <div class="alert alert--success" role="status"><span>{{ summary() }}</span></div> }
      @if (leftOut().length) {
        <div class="alert alert--error" role="alert">
          <div>
            <p>{{ leftOut().length === 1 ? "1 owner wasn't invited." : leftOut().length + " owners weren't invited." }}</p>
            <ul class="io__list">@for (o of leftOut(); track o.homeId) { <li><b>{{ o.address }}</b>: {{ o.reason }}</li> }</ul>
          </div>
        </div>
      }
    }
    @if (asking() && preview(); as p) {
      <app-confirm-dialog [heading]="p.ready === 1 ? 'Invite 1 owner?' : 'Invite ' + p.ready + ' owners?'" confirmLabel="Invite owners" [happens]="happens()" [note]="note()"
                          (confirmed)="invite()" (dismissed)="asking.set(false)" />
    }
  `,
  styles: [`:host { display: contents; } .io__list { padding-left: 18px; margin-top: 6px; }`],
})
export class InviteOwnersComponent {
  private homes = inject(HomesService);

  @Input({ required: true }) communityId = '';
  @Input({ required: true }) communityName = '';
  /** Some owners were invited, so the list is out of date. */
  @Output() readonly changed = new EventEmitter<void>();

  readonly preview = signal<OwnerInvitationsPreview | null>(null);
  readonly asking = signal(false);
  readonly running = signal(false);
  readonly finished = signal(false);
  readonly invited = signal(0);
  readonly leftOut = signal<OwnerLeftOut[]>([]);
  readonly problem = signal('');
  readonly done = computed(() => this.invited() + this.leftOut().length);

  readonly happens = computed(() => {
    const p = this.preview()!;
    const owners = p.ready === 1 ? 'The owner of 1 home with no resident' : `The owners of ${p.ready} homes with no resident`;
    return p.sendsNow ? [`${owners} get${p.ready === 1 ? 's' : ''} an email now.`, 'The links in them work for 72 hours.']
      : [`${p.ready === 1 ? '1 invitation is' : `${p.ready} invitations are`} saved now.`, `They are emailed when ${this.communityName} is marked Active.`];
  });
  readonly note = computed(() => {
    const none = this.preview()!.noEmail;
    return [...(none ? [this.withoutEmail(none)] : []), 'Expired invitations are replaced with new ones.'];
  });
  readonly summary = computed(() => {
    const who = this.invited() === 1 ? '1 owner' : `${this.invited()} owners`;
    return this.preview()?.sendsNow ? `${who} ${this.invited() === 1 ? 'was' : 'were'} invited.` : `${who} will be invited when ${this.communityName} is marked Active.`;
  });

  async ask(): Promise<void> {
    if (this.running()) return;
    this.finished.set(false);
    this.problem.set('');
    try {
      const preview = await this.homes.ownerInvitations(this.communityId);
      this.preview.set(preview);
      if (preview.ready) this.asking.set(true);
      else this.problem.set(`There is nobody to invite yet. ${preview.noEmail ? this.withoutEmail(preview.noEmail) : ''}`.trim());
    } catch (err) {
      this.problem.set(this.explain(err, "Couldn't check who can be invited. Check your connection and try again."));
    }
  }

  async invite(): Promise<void> {
    this.asking.set(false);
    this.invited.set(0);
    this.leftOut.set([]);
    this.running.set(true);
    try {
      let after: string | null = null;
      do {
        const batch = await this.homes.inviteOwners(this.communityId, after);
        this.invited.update(n => n + batch.invited);
        this.leftOut.update(list => [...list, ...batch.leftOut]);
        after = batch.next;
      } while (after);
    } catch (err) {
      this.problem.set(`${this.explain(err, 'The connection was lost.')} Choose “Invite owners” again to invite the rest.`);
    } finally {
      this.running.set(false);
      this.finished.set(true);
      this.changed.emit();
    }
  }

  private withoutEmail(count: number): string {
    return count === 1 ? "1 home has no owner email, so its owner isn't invited. Add the email first, or invite them later."
      : `${count} homes have no owner email, so their owners aren't invited. Add the emails first, or invite them later.`;
  }

  private explain(err: unknown, otherwise: string): string {
    const code = refusalCodeOf(err);
    return code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : (code && serverMessageOf(err)) || otherwise;
  }
}
