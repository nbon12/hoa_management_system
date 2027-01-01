import { Component, Input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { FieldControlDirective, FormError, FormFieldComponent } from './patterns/form.component';

const RULES: readonly [RegExp, string][] = [
  [/^.{8,}$/s, 'at least 8 characters'],
  [/[A-Z]/, 'an uppercase letter'],
  [/[a-z]/, 'a lowercase letter'],
  [/[0-9]/, 'a number'],
  [/[^A-Za-z0-9]/, 'a symbol'],
];

/** What a page with `app-new-password` holds for it. */
export interface NewPassword { first: string; second: string }

/** The problems with a new password, in the words of the page. The server checks the same rules. */
export function newPasswordErrors({ first, second }: NewPassword): FormError[] {
  const missing = RULES.filter(([rule]) => !rule.test(first)).map(([, name]) => name);
  const errors: FormError[] = [];
  if (!first) errors.push({ field: 'newPassword', message: 'Enter a new password.' });
  else if (missing.length) errors.push({ field: 'newPassword', message: `The new password still needs ${new Intl.ListFormat('en').format(missing)}.` });
  if (first && first !== second) errors.push({ field: 'again', message: "The passwords don't match." });
  return errors;
}

/**
 * 042: a new password, typed twice, with a way to see it. Goes inside `app-edit-form`. Other password
 * fields of the same form can follow `shown()`.
 */
@Component({
  selector: 'app-new-password',
  standalone: true,
  imports: [FormsModule, FormFieldComponent, FieldControlDirective],
  template: `
    <app-form-field name="newPassword" label="New password" [wide]="true"
                    help="At least 8 characters, with an uppercase letter, a lowercase letter, a number and a symbol.">
      <input class="field" appFieldControl [type]="shown() ? 'text' : 'password'" name="newPassword" autocomplete="new-password"
             autocapitalize="none" spellcheck="false" maxlength="200" [(ngModel)]="value.first" />
    </app-form-field>
    <app-form-field name="again" label="New password again" [wide]="true">
      <input class="field" appFieldControl [type]="shown() ? 'text' : 'password'" name="again" autocomplete="new-password"
             autocapitalize="none" spellcheck="false" maxlength="200" [(ngModel)]="value.second" />
    </app-form-field>
    <label class="dlg-radio edit-form__wide np__show">
      <input type="checkbox" name="show" [checked]="shown()" (change)="shown.set(!shown())" /><span>Show passwords</span>
    </label>
  `,
  styles: [`
    :host { display: contents; }
    .np__show { align-items: center; min-height: 32px; cursor: pointer; }
    .np__show input { margin-top: 0; }
  `],
})
export class NewPasswordComponent {
  /** Changed in place as the person types. */
  @Input({ required: true }) value!: NewPassword;
  readonly shown = signal(false);
}
