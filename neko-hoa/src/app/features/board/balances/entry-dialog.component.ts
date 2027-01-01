import { Component, ElementRef, computed, inject, input, output, signal } from '@angular/core';
import { BalancesService, NewEntry } from '../../../core/services/balances.service';
import { parseAmount } from '../../../shared/amount';
import { balanceInWords, money } from '../../../shared/money';
import { ConfirmDialogComponent } from '../../../shared/patterns/confirm-dialog.component';
import { FieldControlDirective, FormError, FormFieldComponent } from '../../../shared/patterns/form.component';
import { refusalCodeOf } from '../../../shared/refusal-messages';
import { entryRefusal } from './entry-refusal';

export type EntryKind = NewEntry['kind'];

const WORDS: Record<EntryKind, { heading: string; confirm: string; happens: string[] }> = {
  charge: { heading: 'Add a charge to', confirm: 'Add charge', happens: ['The home owes more by the amount you enter.'] },
  credit: { heading: 'Add a credit to', confirm: 'Add credit', happens: ['The home owes less by the amount you enter.'] },
  check: { heading: 'Record a check for', confirm: 'Record check', happens: ['The home owes less by the amount of the check.', 'The owner sees the check number and the date you received it.'] },
};

/** 039 US4: adds a charge, a credit or a check to a home's ledger. The server checks the fields. */
@Component({
  selector: 'app-entry-dialog',
  standalone: true,
  imports: [ConfirmDialogComponent, FormFieldComponent, FieldControlDirective],
  template: `
    <app-confirm-dialog [heading]="words().heading + ' ' + home().address + '?'" [confirmLabel]="words().confirm" [happens]="words().happens" [note]="note"
                        [busy]="busy()" [refusal]="refusal()" [canRetry]="canRetry()" (confirmed)="save()" (dismissed)="dismissed.emit()">
      @if (errors().length) {
        <div class="error-summary" role="alert" tabindex="-1">
          <p><b>{{ errors().length === 1 ? 'Fix 1 problem' : 'Fix ' + errors().length + ' problems' }} to continue</b></p>
          <ul>@for (e of errors(); track e.field) { <li><a href="#" (click)="focus($event, e.field)">{{ e.message }}</a></li> }</ul>
        </div>
      }
      <app-form-field name="amount" label="Amount" help="In dollars." [error]="error('amount')">
        <input class="field" appFieldControl data-field="amount" inputmode="decimal" maxlength="15" autocomplete="off" [value]="draft().amount" (input)="set('amount', $event)" />
      </app-form-field>
      @if (kind() === 'check') {
        <app-form-field name="checkNumber" label="Check number" [error]="error('checkNumber')">
          <input class="field" appFieldControl data-field="checkNumber" maxlength="20" autocomplete="off" [value]="draft().checkNumber" (input)="set('checkNumber', $event)" />
        </app-form-field>
        <app-form-field name="receivedOn" label="Date received" [error]="error('receivedOn')">
          <input class="field" type="date" appFieldControl data-field="receivedOn" [value]="draft().receivedOn" (input)="set('receivedOn', $event)" />
        </app-form-field>
      } @else {
        <app-form-field name="description" label="Description" help="The owner sees this on their statement." [error]="error('description')">
          <input class="field" appFieldControl data-field="description" maxlength="200" autocomplete="off" [value]="draft().description" (input)="set('description', $event)" />
        </app-form-field>
        <app-form-field name="reason" label="Reason" help="For the record. The owner doesn't see it." [error]="error('reason')">
          <textarea class="field" appFieldControl data-field="reason" rows="3" maxlength="500" [value]="draft().reason" (input)="set('reason', $event)"></textarea>
        </app-form-field>
      }
    </app-confirm-dialog>
  `,
})
export class EntryDialogComponent {
  private balances = inject(BalancesService);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly communityId = input.required<string>();
  readonly home = input.required<{ homeId: string; address: string }>();
  readonly kind = input.required<EntryKind>();
  /** What was added and what the home owes now, in words. */
  readonly added = output<string>();
  readonly dismissed = output<void>();

  readonly note = ["Entries can't be edited or deleted. To correct one, undo it."];
  readonly words = computed(() => WORDS[this.kind()]);
  readonly draft = signal({ amount: '', description: '', reason: '', checkNumber: '', receivedOn: '' });
  readonly busy = signal(false);
  readonly errors = signal<FormError[]>([]);
  readonly refusal = signal('');
  readonly canRetry = signal(false);
  /** One for as long as the dialog is open, so that trying again can't add the entry twice. */
  private readonly id = crypto.randomUUID();

  error(field: string): string {
    return this.errors().find(e => e.field === field)?.message ?? '';
  }

  set(field: keyof ReturnType<typeof this.draft>, event: Event): void {
    const { value } = event.target as HTMLInputElement;
    this.draft.update(d => ({ ...d, [field]: value }));
  }

  focus(event: Event, field: string): void {
    event.preventDefault();
    this.host.nativeElement.querySelector<HTMLElement>(`[data-field="${field}"]`)?.focus();
  }

  async save(): Promise<void> {
    const { amount: typed, description, reason, checkNumber, receivedOn } = this.draft();
    const amount = parseAmount(typed);
    const kind = this.kind();
    const { homeId, address } = this.home();
    this.busy.set(true);
    this.errors.set([]);
    this.refusal.set('');
    try {
      const { balance } = await this.balances.add(this.communityId(), homeId, kind === 'check'
        ? { kind, id: this.id, amount, checkNumber, receivedOn } : { kind, id: this.id, amount, description, reason });
      const now = `It now ${balanceInWords(balance)}.`;
      this.added.emit(kind === 'check' ? `Check ${checkNumber.trim()} for ${money(amount)} was recorded for ${address}. ${now}`
        : `A ${money(amount)} ${kind} was added to ${address}. ${now}`);
    } catch (err) {
      const errors = (err as { error?: { errors?: FormError[] } })?.error?.errors;
      if (refusalCodeOf(err) === 'VALIDATION_ERROR' && errors?.length) {
        this.errors.set(errors);
        setTimeout(() => this.host.nativeElement.querySelector<HTMLElement>('.error-summary')?.focus());
      } else {
        const { message, canRetry } = entryRefusal(err);
        this.canRetry.set(canRetry);
        this.refusal.set(message);
      }
    } finally {
      this.busy.set(false);
    }
  }
}
