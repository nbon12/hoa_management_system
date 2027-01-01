import { Component, computed, inject, input, output, signal } from '@angular/core';
import { BalancesService, LedgerEntry } from '../../../core/services/balances.service';
import { balanceInWords, money } from '../../../shared/money';
import { ConfirmDialogComponent } from '../../../shared/patterns/confirm-dialog.component';
import { entryRefusal } from './entry-refusal';

/** 039 US4-AS8: undoes an entry by adding its opposite. It asks for a reason first. */
@Component({
  selector: 'app-undo-entry-dialog',
  standalone: true,
  imports: [ConfirmDialogComponent],
  template: `
    <app-confirm-dialog [heading]="'Undo “' + entry().description + '”?'" confirmLabel="Undo entry" [danger]="true" [happens]="happens()" [unchanged]="unchanged()" [note]="note"
                        reasonLabel="Reason" reasonHelp="For the record. The owner doesn't see it." [busy]="busy()" [refusal]="refusal()" [canRetry]="canRetry()"
                        (confirmed)="undo($event)" (dismissed)="dismissed.emit()" />
  `,
})
export class UndoEntryDialogComponent {
  private balances = inject(BalancesService);

  readonly communityId = input.required<string>();
  readonly home = input.required<{ homeId: string; address: string; balance: number }>();
  readonly entry = input.required<LedgerEntry>();
  readonly undone = output<string>();
  readonly dismissed = output<void>();

  readonly note = ["An undo can't be undone. Add the entry again if you need it."];
  readonly happens = computed(() => {
    const { charge, payment, type } = this.entry();
    const change = payment - charge;
    return [
      `A new entry of ${money(change)} is added, so the home ${balanceInWords(this.home().balance + change)}.`,
      'The owner sees both entries on their statement.',
      ...(payment > 0 ? [`Dues this ${type === 'Payment' ? 'check' : 'credit'} paid count as unpaid again, and can get a late fee.`] : []),
    ];
  });
  readonly unchanged = computed(() => [
    'The first entry stays on the ledger, marked “Undone”.',
    ...(this.entry().type === 'RegularAssessment' ? ['A late fee for this month stays. Undo it too if it was wrong.', "The month isn't charged again."] : []),
  ]);
  readonly busy = signal(false);
  readonly refusal = signal('');
  readonly canRetry = signal(false);
  private readonly id = crypto.randomUUID();

  async undo(reason: string): Promise<void> {
    const { homeId, address } = this.home();
    this.busy.set(true);
    this.refusal.set('');
    try {
      const { balance } = await this.balances.undo(this.communityId(), homeId, this.entry().id, { id: this.id, reason });
      this.undone.emit(`“${this.entry().description}” was undone. ${address} now ${balanceInWords(balance)}.`);
    } catch (err) {
      const { message, canRetry } = entryRefusal(err);
      this.canRetry.set(canRetry);
      this.refusal.set(message);
    } finally {
      this.busy.set(false);
    }
  }
}
