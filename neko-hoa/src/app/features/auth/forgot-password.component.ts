import { Component, OnInit, ViewChild, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AccountRecoveryService } from '../../core/services/account-recovery.service';
import { RATE_LIMITED_MESSAGE, refusalCodeOf } from '../../shared/refusal-messages';
import { EditFormComponent, FieldControlDirective, FormError, FormFieldComponent } from '../../shared/patterns/form.component';
import { AuthCardComponent } from './auth-card.component';

/** Where the person came from (`?from=`), so that the way back leads there. */
const ORIGINS: Record<string, { route: string; label: string }> = {
  company: { route: '/company/sign-in', label: 'Back to sign in' },
  account: { route: '/app/account/password', label: 'Back to Password' },
  'company-account': { route: '/app/company/account/password', label: 'Back to Password' },
};
const SIGN_IN = { route: '/login', label: 'Back to sign in' };

/** 042 US1: asks for a link to choose a new password. What it says is the same for every address (FR-002). */
@Component({
  selector: 'app-forgot-password',
  standalone: true,
  imports: [FormsModule, RouterLink, AuthCardComponent, EditFormComponent, FormFieldComponent, FieldControlDirective],
  template: `
    <app-auth-card [heading]="sentTo() ? 'Check your email' : 'Forgot your password?'">
      @if (sentTo(); as address) {
        <div class="alert alert--success" role="status"><span>If {{ address }} has an account, a link is on its way. It works for 1 hour.</span></div>
        <p>No email after a few minutes? Check your spam folder, and that this is the email you sign in with. If you can't open that
          mailbox any more, ask the person who manages your community.</p>
        @if (refusal()) { <div class="alert alert--error" role="alert"><span>{{ refusal() }}</span></div> }
        <div class="edit-form__actions">
          <button type="button" class="btn fp__btn" [attr.aria-disabled]="sending() ? 'true' : null" (click)="send()">{{ sending() ? 'Sending…' : 'Send it again' }}</button>
          <button type="button" class="btn fp__btn" (click)="another()">Use a different email</button>
        </div>
      } @else {
        <p>Enter the email you sign in with. We'll send you a link to choose a new password.</p>
        <app-edit-form submitLabel="Send the link" savingLabel="Sending…" [cancellable]="false"
                       [errors]="errors()" [refusal]="refusal()" [saving]="sending()" (submitted)="send()">
          <div class="edit-form__grid">
            <app-form-field name="email" label="Email" [wide]="true">
              <input class="field" appFieldControl type="email" name="email" inputmode="email" autocomplete="username" maxlength="256" [(ngModel)]="email" />
            </app-form-field>
          </div>
        </app-edit-form>
      }
      <p><a class="link" [routerLink]="origin.route">{{ origin.label }}</a></p>
    </app-auth-card>
  `,
  styles: [`.fp__btn { min-height: 44px; } p { overflow-wrap: anywhere; }`],
})
export class ForgotPasswordComponent implements OnInit {
  private readonly recovery = inject(AccountRecoveryService);
  readonly origin = ORIGINS[inject(ActivatedRoute).snapshot.queryParamMap.get('from') ?? ''] ?? SIGN_IN;
  @ViewChild(AuthCardComponent) private card?: AuthCardComponent;

  email = '';
  readonly sentTo = signal('');
  readonly sending = signal(false);
  readonly errors = signal<FormError[]>([]);
  readonly refusal = signal('');

  ngOnInit(): void {
    // The Password page knows the address. It isn't in the address bar, where it would be logged.
    const known = (history.state as { email?: unknown } | null)?.email;
    if (typeof known === 'string') this.email = known;
  }

  async send(): Promise<void> {
    if (this.sending()) return;
    const email = this.email.trim();
    this.refusal.set('');
    this.errors.set(/^[^\s@]+@[^\s@]+$/.test(email) ? [] : [{ field: 'email', message: 'Enter a valid email address.' }]);
    if (this.errors().length) return;
    const first = !this.sentTo();
    this.sending.set(true);
    try {
      await this.recovery.requestLink(email);
      this.sentTo.set(email);
      if (first) this.card?.focusTitle();
    } catch (err) {
      const code = refusalCodeOf(err);
      if (code === 'VALIDATION_ERROR') this.errors.set([{ field: 'email', message: 'Enter a valid email address.' }]);
      else this.refusal.set(code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : "Couldn't send the request. Check your connection and try again.");
    } finally {
      this.sending.set(false);
    }
  }

  another(): void {
    this.sentTo.set('');
    this.refusal.set('');
    this.card?.focusTitle();
  }
}
