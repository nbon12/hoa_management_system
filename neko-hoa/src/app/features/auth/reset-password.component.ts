import { Component, HostListener, OnDestroy, OnInit, ViewChild, inject, signal } from '@angular/core';
import { Meta } from '@angular/platform-browser';
import { RouterLink } from '@angular/router';
import { AccountRecoveryService, BrokenLink, brokenLinkOf } from '../../core/services/account-recovery.service';
import { AuthService } from '../../core/services/auth.service';
import { NewPassword, NewPasswordComponent, newPasswordErrors } from '../../shared/new-password.component';
import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../shared/refusal-messages';
import { EditFormComponent, FormError } from '../../shared/patterns/form.component';
import { AuthCardComponent } from './auth-card.component';

type View = 'checking' | 'unchecked' | 'form' | 'saved' | BrokenLink;

/**
 * 042 US1: chooses a new password with an emailed link (`/reset-password#t=…`). Browsers don't send
 * what follows the `#`. The page reads it once, removes it from the address bar and sends it only in
 * request bodies (FR-004).
 */
@Component({
  selector: 'app-reset-password',
  standalone: true,
  imports: [RouterLink, AuthCardComponent, EditFormComponent, NewPasswordComponent],
  template: `
    <app-auth-card [heading]="heading">
      @switch (view()) {
        @case ('checking') { <p role="status">Checking your link…</p> }
        @case ('unchecked') {
          <div class="alert alert--error" role="alert"><span>{{ refusal() }}</span></div>
          <p><button type="button" class="btn rp__btn" (click)="check()">Try again</button></p>
        }
        @case ('form') {
          <p class="rp__who">For <b>{{ email() }}</b></p>
          <app-edit-form submitLabel="Save new password" [cancellable]="false" [errors]="errors()" [refusal]="refusal()"
                         [saving]="saving()" (submitted)="save()">
            <div class="edit-form__grid">
              <!-- Tells a password manager which account the new password is for. -->
              <input class="sr-only" type="text" name="username" autocomplete="username" tabindex="-1" aria-hidden="true" readonly [value]="email()" />
              <app-new-password [value]="password" />
              <p class="edit-form__wide">Saving signs you out on all your devices, and disconnects any AI app you connected.</p>
            </div>
          </app-edit-form>
        }
        @case ('saved') {
          <div class="alert alert--success" role="status"><span>Your password was changed. You were signed out on all your devices.</span></div>
          <p>Sign in with your new password.</p>
          <p><a class="btn btn--primary rp__btn" routerLink="/login">Sign in</a></p>
        }
        @default {
          <div>
            <p>{{ why }}</p>
            @if (failedSaving()) { <p>Your password was not changed.</p> }
          </div>
          @if (view() === 'used') { <p>If you already chose a new password, sign in with it.</p> }
          <p><a class="btn btn--primary rp__btn" routerLink="/forgot-password">Send me a new link</a></p>
        }
      }
      @if (view() !== 'saved' && view() !== 'checking') { <p><a class="link" routerLink="/login">Back to sign in</a></p> }
    </app-auth-card>
  `,
  styles: [`.rp__btn { min-height: 44px; } .rp__who { overflow-wrap: anywhere; }`],
})
export class ResetPasswordComponent implements OnInit, OnDestroy {
  private readonly recovery = inject(AccountRecoveryService);
  private readonly auth = inject(AuthService);
  private readonly meta = inject(Meta);
  @ViewChild(AuthCardComponent) private card?: AuthCardComponent;

  private token = '';
  readonly view = signal<View>('checking');
  readonly email = signal('');
  readonly password: NewPassword = { first: '', second: '' };
  readonly errors = signal<FormError[]>([]);
  readonly refusal = signal('');
  readonly saving = signal(false);
  /** The link stopped working between opening the page and saving. */
  readonly failedSaving = signal(false);

  constructor() {
    this.meta.updateTag({ name: 'referrer', content: 'no-referrer' });
  }

  get heading(): string {
    switch (this.view()) {
      case 'used':
      case 'expired': return "This link doesn't work any more";
      case 'unknown': return "This link doesn't work";
      default: return 'Choose a new password';
    }
  }

  get why(): string {
    switch (this.view()) {
      case 'used': return 'It was already used, or your password was changed after we sent it.';
      case 'expired': return 'It is more than 1 hour old.';
      default: return 'Open the link from your email again, or ask for a new one.';
    }
  }

  ngOnInit(): void {
    this.takeLink();
  }

  /** Another link opened in the same tab only changes the fragment, which loads no new page. */
  @HostListener('window:hashchange')
  onHashChange(): void {
    if (window.location.hash) this.takeLink();
  }

  ngOnDestroy(): void {
    this.meta.removeTag("name='referrer'");
  }

  private takeLink(): void {
    const hash = window.location.hash.slice(1);
    this.token = new URLSearchParams(hash).get('t')?.trim() ?? '';
    if (hash) history.replaceState(history.state, '', window.location.pathname + window.location.search);
    this.failedSaving.set(false);
    void this.check();
  }

  async check(): Promise<void> {
    if (!this.token) return this.show('unknown');
    this.view.set('checking');
    this.refusal.set('');
    const token = this.token;
    try {
      const email = await this.recovery.checkLink(token);
      if (token !== this.token) return;
      this.email.set(email);
      this.show('form');
    } catch (err) {
      if (token !== this.token) return;
      const broken = brokenLinkOf(err);
      if (!broken) {
        this.refusal.set(refusalCodeOf(err) === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : "Couldn't check your link. Check your connection and try again.");
      }
      this.show(broken ?? 'unchecked');
    }
  }

  async save(): Promise<void> {
    if (this.saving()) return;
    this.refusal.set('');
    this.errors.set(newPasswordErrors(this.password));
    if (this.errors().length) return;
    this.saving.set(true);
    try {
      await this.recovery.reset(this.token, this.password.first);
      this.token = '';
      // Whoever was signed in here is signed out on the server too, if it was the same account.
      this.auth.endLocalSession();
      this.show('saved');
    } catch (err) {
      const broken = brokenLinkOf(err);
      const code = refusalCodeOf(err);
      if (broken) {
        this.failedSaving.set(true);
        this.show(broken);
      } else if (code === 'VALIDATION_ERROR') {
        this.errors.set([{ field: 'newPassword', message: serverMessageOf(err) ?? 'Choose another password.' }]);
      } else {
        this.refusal.set(code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : SAVE_FAILED_MESSAGE);
      }
    } finally {
      this.saving.set(false);
    }
  }

  private show(view: View): void {
    this.view.set(view);
    this.card?.focusTitle();
  }
}
