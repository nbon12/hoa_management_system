import { Component, ElementRef, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { ToastService } from '../../../core/services/toast.service';
import { ViolationAction, ViolationDetail, ViolationsService } from '../../../core/services/violations.service';
import { formatPlainDate } from '../../../shared/date-format';
import { ConfirmDialogComponent } from '../../../shared/patterns/confirm-dialog.component';
import { FieldControlDirective, FormError, FormFieldComponent } from '../../../shared/patterns/form.component';
import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';
import { emailOutcome } from './email-outcome';

interface Words {
  heading: (title: string) => string;
  confirm: string;
  busy: string;
  happens: string[];
  unchanged: string[];
  /** The text's name in the request, its label, and whether it may be empty. */
  text: { field: 'message' | 'note' | 'reason'; label: string; help: string; optional: boolean };
  date: boolean;
  done: (v: ViolationDetail) => string;
}

const WORDS: Record<ViolationAction, Words> = {
  messages: {
    heading: t => `Send a message about “${t}”?`, confirm: 'Send message', busy: 'Sending…',
    happens: ['The owner gets it by email and can reply here.'], unchanged: ['The violation stays open, with the same date.'],
    text: { field: 'message', label: 'Message', help: '', optional: false }, date: false, done: () => 'Your message is saved.',
  },
  'fix-by': {
    heading: t => `Change the fix-by date for “${t}”?`, confirm: 'Change date', busy: 'Changing…',
    happens: ['The owner gets an email with the old and the new date.'], unchanged: ['The violation stays open.'],
    text: { field: 'note', label: 'Note to the owner', help: '', optional: true }, date: true, done: v => `The fix-by date is now ${formatPlainDate(v.fixBy!)}.`,
  },
  close: {
    heading: t => `Close “${t}”?`, confirm: 'Close violation', busy: 'Closing…',
    happens: ['The owner gets an email that it is closed.', "The owner can't reply to it any more."], unchanged: ['The history and photos stay.'],
    text: { field: 'note', label: 'Note to the owner', help: '', optional: true }, date: false, done: v => `“${v.title}” is closed.`,
  },
  reopen: {
    heading: t => `Reopen “${t}”?`, confirm: 'Reopen violation', busy: 'Reopening…',
    happens: ['The owner gets an email with your reason and the new date.', 'The owner can reply again.'], unchanged: ['The history and photos stay.'],
    text: { field: 'reason', label: 'Reason', help: 'The owner sees this.', optional: false }, date: true, done: v => `“${v.title}” is open again.`,
  },
};

/** 041 US3: the four things a manager can do to a violation, each asked and explained first. */
@Component({
  selector: 'app-violation-action-dialog',
  standalone: true,
  imports: [ConfirmDialogComponent, FormFieldComponent, FieldControlDirective],
  template: `
    <app-confirm-dialog [heading]="words().heading(violation().title)" [confirmLabel]="changed() ? 'Show what is new' : words().confirm" [busyLabel]="words().busy"
                        [happens]="changed() ? [] : words().happens" [unchanged]="changed() ? [] : words().unchanged" [busy]="busy()"
                        [refusal]="refusal()" [canRetry]="canRetry()" [fallbackFocus]="fallbackFocus()"
                        (confirmed)="changed() ? reload.emit(typed()) : send()" (dismissed)="dismissed.emit(typed())">
      @if (words().date && !changed()) {
        <app-form-field name="fixBy" label="New fix-by date" [help]="violation().fixBy ? 'The date is now ' + plain(violation().fixBy!) + '.' : ''" [error]="errorFor('fixBy')">
          <input class="field" type="date" appFieldControl #date [value]="''" />
        </app-form-field>
      }
      <app-form-field [name]="words().text.field" [label]="words().text.label" [help]="words().text.help" [optional]="words().text.optional" [error]="errorFor(words().text.field)">
        <textarea class="field" rows="4" maxlength="2000" appFieldControl #text [value]="draft()"></textarea>
      </app-form-field>
    </app-confirm-dialog>
  `,
})
export class ViolationActionDialogComponent {
  private violations = inject(ViolationsService);
  private toasts = inject(ToastService);

  readonly communityId = input.required<string>();
  readonly violation = input.required<ViolationDetail>();
  readonly action = input.required<ViolationAction>();
  /** What was typed the last time this was open. */
  readonly draft = input('');
  readonly fallbackFocus = input<HTMLElement | null>(null);
  readonly done = output<ViolationDetail>();
  /** Somebody changed the violation meanwhile. Carries what was typed, so that it isn't lost. */
  readonly reload = output<string>();
  readonly dismissed = output<string>();

  readonly words = computed(() => WORDS[this.action()]);
  readonly plain = formatPlainDate;
  readonly busy = signal(false);
  readonly refusal = signal('');
  readonly canRetry = signal(true);
  readonly changed = signal(false);
  private readonly errors = signal<FormError[]>([]);
  private readonly text = viewChild.required<ElementRef<HTMLTextAreaElement>>('text');
  private readonly date = viewChild<ElementRef<HTMLInputElement>>('date');
  /** Sending the same message again after a lost answer must not add it twice. */
  private readonly id = crypto.randomUUID();

  typed(): string {
    return this.text().nativeElement.value;
  }

  errorFor(field: string): string {
    return this.errors().find(e => e.field === field)?.message ?? '';
  }

  async send(): Promise<void> {
    const v = this.violation();
    const body = {
      ...(this.action() === 'messages' ? { id: this.id } : { version: v.version }),
      ...(this.words().date ? { fixBy: this.date()!.nativeElement.value } : {}), [this.words().text.field]: this.typed(),
    };
    this.busy.set(true);
    this.refusal.set('');
    this.errors.set([]);
    try {
      const after = await this.violations.act(this.communityId(), v.id, this.action(), body);
      this.toasts.show(`${this.words().done(after)} ${emailOutcome(after)}`);
      this.done.emit(after);
    } catch (err) {
      this.refuse(err);
    } finally {
      this.busy.set(false);
    }
  }

  private refuse(err: unknown): void {
    const code = refusalCodeOf(err);
    const errors = (err as { error?: { errors?: FormError[] } | null } | null)?.error?.errors ?? [];
    if (code === 'VALIDATION_ERROR' && errors.length) {
      this.errors.set(errors);
      const first = errors[0].field === 'fixBy' ? this.date() : this.text();
      setTimeout(() => first?.nativeElement.focus());
    } else if (code === 'VIOLATION_CHANGED' || code === 'VIOLATION_CLOSED') {
      this.changed.set(true);
      this.refusal.set("This wasn't saved: the owner replied, or someone changed the violation, after you opened it. What you typed stays here.");
    } else {
      this.canRetry.set(code !== 'FORBIDDEN' && code !== 'COMMUNITY_ARCHIVED');
      this.refusal.set(code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : (code && serverMessageOf(err)) || SAVE_FAILED_MESSAGE);
    }
  }
}
