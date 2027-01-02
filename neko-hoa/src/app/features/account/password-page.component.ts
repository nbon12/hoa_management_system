import { Component, ElementRef, Injector, ViewChild, afterNextRender, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { SessionRefreshService } from '../../core/services/session-refresh';
import { NewPassword, NewPasswordComponent, newPasswordErrors } from '../../shared/new-password.component';
import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf } from '../../shared/refusal-messages';
import { EditFormComponent, FieldControlDirective, FormError, FormFieldComponent } from '../../shared/patterns/form.component';

/** 042 US2: changes the password of the person who is signed in. This browser stays signed in. */
@Component({
  selector: 'app-password-page',
  standalone: true,
  imports: [FormsModule, RouterLink, EditFormComponent, FormFieldComponent, FieldControlDirective, NewPasswordComponent],
  template: `
    <div class="page-header"><h1 class="page-title">Password</h1></div>
    <p class="muted pw__who">You sign in as {{ email }}.</p>
    @if (saved()) {
      <div class="alert alert--success" role="status" tabindex="-1" #done>
        <span>Your password was changed. You were signed out on your other devices, and any AI app you connected was disconnected.</span>
      </div>
    }
    <section class="card" aria-labelledby="pw-title">
      <h2 class="section-title" id="pw-title">Change your password</h2>
      <app-edit-form submitLabel="Change password" [cancellable]="false" [errors]="errors()" [refusal]="refusal()"
                     [saving]="saving()" (submitted)="save()">
        <div class="edit-form__grid">
          <input class="sr-only" type="text" name="username" autocomplete="username" tabindex="-1" aria-hidden="true" readonly [value]="email" />
          <app-form-field name="currentPassword" label="Current password" [wide]="true">
            <input class="field" appFieldControl [type]="fresh.shown() ? 'text' : 'password'" name="currentPassword" autocomplete="current-password"
                   autocapitalize="none" spellcheck="false" [(ngModel)]="current" />
          </app-form-field>
          <p class="edit-form__wide">
            <a class="link" routerLink="/forgot-password" [queryParams]="{ from: origin }" [state]="{ email }">Forgot your current password?</a>
          </p>
          <app-new-password #fresh [value]="password" />
          <p class="edit-form__wide">You'll stay signed in here. You'll be signed out on your other devices, and any AI app you connected is disconnected.</p>
        </div>
      </app-edit-form>
    </section>
  `,
  styles: [`:host { display: flex; flex-direction: column; gap: 14px; } .card { padding: 16px; } .pw__who { overflow-wrap: anywhere; }`],
})
export class PasswordPageComponent {
  private readonly session = inject(SessionRefreshService);
  readonly email = inject(AuthService).user()?.email ?? '';
  readonly origin = inject(Router).url.startsWith('/app/company/') ? 'company-account' : 'account';
  private readonly injector = inject(Injector);
  @ViewChild('done') private done?: ElementRef<HTMLElement>;

  current = '';
  password: NewPassword = { first: '', second: '' };
  readonly errors = signal<FormError[]>([]);
  readonly refusal = signal('');
  readonly saving = signal(false);
  readonly saved = signal(false);

  async save(): Promise<void> {
    if (this.saving()) return;
    this.saved.set(false);
    this.refusal.set('');
    this.errors.set([
      ...(this.current ? [] : [{ field: 'currentPassword', message: 'Enter your current password.' }]),
      ...newPasswordErrors(this.password),
    ]);
    if (this.errors().length) return;
    this.saving.set(true);
    try {
      await this.session.changePassword(this.current, this.password.first);
      this.current = '';
      this.password = { first: '', second: '' };
      this.saved.set(true);
      afterNextRender(() => this.done?.nativeElement.focus(), { injector: this.injector });
    } catch (err) {
      this.refuse(err);
    } finally {
      this.saving.set(false);
    }
  }

  private refuse(err: unknown): void {
    const code = refusalCodeOf(err);
    if (code === 'VALIDATION_ERROR') {
      const problems = (err as { error?: { errors?: FormError[] } }).error?.errors ?? [];
      if (problems.some(p => p.field === 'currentPassword')) this.current = '';
      this.errors.set(problems);
    } else if (code === 'TOO_MANY_ATTEMPTS') {
      this.refusal.set('Too many wrong passwords. Wait 30 minutes, or choose “Forgot your current password?” to get a link by email.');
    } else {
      this.refusal.set(code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : SAVE_FAILED_MESSAGE);
    }
  }
}
