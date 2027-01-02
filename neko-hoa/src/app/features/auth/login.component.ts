import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { RETURN_AFTER_SIGN_IN } from '../../core/guards/auth.guard';
import { AuthService } from '../../core/services/auth.service';
import { BoardNavigationService } from '../../core/services/board-navigation.service';
import { landingTargetFor } from '../../core/services/landing';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="auth-page" style="background:linear-gradient(135deg,var(--pink) 0%,var(--lav) 100%);min-height:100vh;display:flex;flex-direction:column;">
      <div class="login" style="flex:1;max-width:900px;width:100%;margin:auto;background:var(--paper);border-radius:20px;box-shadow:0 4px 32px rgba(58,47,63,.1);overflow:hidden;">

        <!-- Left panel -->
        <div class="login__welcome">
          <div style="display:flex;align-items:center;gap:8px;">
            <span class="logo-mark"></span>
            <span class="hand" style="font-size:24px;font-weight:700;">NekoHOA</span>
          </div>
          <div style="flex:1;display:flex;flex-direction:column;justify-content:center;max-width:320px;">
            <h1 style="font-size:36px;line-height:1.05;margin:8px 0 20px;letter-spacing:-.02em;font-weight:600;">
              Sign in to your <span class="hand" style="color:var(--violet);">community.</span>
            </h1>
            <p class="muted" style="font-size:13px;margin-bottom:24px;">
              The Sakura Heights resident portal — bills, violations, neighbors, all in one place.
            </p>
            <div class="ph" style="height:100px;max-width:280px;border-radius:12px;">
              🏘 neighborhood · sakura heights
            </div>
          </div>
          <div style="font-size:11px;color:var(--ink-mute);">powered by NekoHOA · v1.0</div>
        </div>

        <!-- Right panel -->
        <div class="login__form">
          <div class="field-label" style="font-size:13px;color:var(--ink-soft);text-transform:uppercase;letter-spacing:.1em;">Sign in</div>

          @if (returnUrl?.startsWith('/connect?')) { <p style="margin-top:10px;">Sign in to choose whether your AI app may read your documents.</p> }

          @if (error()) {
            <div class="alert alert--error" style="margin-top:14px;">
              <span>⚠</span> {{ error() }}
            </div>
          }

          <div style="display:flex;flex-direction:column;gap:14px;margin-top:14px;">
            <div style="display:flex;align-items:center;gap:8px;color:var(--ink-mute);font-size:11px;">
              <hr class="divider" style="flex:1;">
              <span>or with email</span>
              <hr class="divider" style="flex:1;">
            </div>

            <div>
              <div class="field-label">Email</div>
              <input class="field" type="email" placeholder="you@example.com"
                     [(ngModel)]="email" name="email" />
            </div>
            <div>
              <div class="field-label">Password</div>
              <input class="field" type="password" placeholder="••••••••"
                     [(ngModel)]="password" name="password"
                     (keydown.enter)="submit()" />
            </div>

            <button class="btn btn--primary btn--block" style="padding:10px 14px;"
                    (click)="submit()" [disabled]="loading()">
              @if (loading()) { <span class="spinner"></span> } @else { Sign in → }
            </button>

            <div style="display:flex;justify-content:space-between;font-size:12px;">
              <a class="link" routerLink="/forgot-password">Forgot password</a>
              <a class="link" routerLink="/login/quick-pay">Quick pay (no login)</a>
            </div>

            <div style="text-align:center;font-size:12px;">
              No account? <a class="link" routerLink="/register">Register</a>
            </div>
          </div>
        </div>
      </div>
    </div>
  `,
  styles: [`
    .login { display: grid; grid-template-columns: 1fr 1fr; }
    .login__welcome { background: var(--lav); padding: 48px 40px; display: flex; flex-direction: column; }
    .login__form { padding: 48px 40px; display: flex; flex-direction: column; justify-content: center; }
    /* On a phone the form needs the whole width. */
    @media (max-width: 640px) {
      .login { grid-template-columns: 1fr; }
      .login { grid-template-rows: auto 1fr; }
      .login__welcome { padding: 20px 24px; }
      .login__welcome > :not(:first-child) { display: none; }
      .login__form { padding: 32px 24px; justify-content: flex-start; }
    }
  `],
})
export class LoginComponent {
  private auth   = inject(AuthService);
  private nav    = inject(BoardNavigationService);
  private router = inject(Router);
  /** Only a known internal page, so a crafted link can't send people elsewhere after they sign in. */
  readonly returnUrl = [inject(ActivatedRoute).snapshot.queryParamMap.get('returnUrl') ?? ''].find(url => RETURN_AFTER_SIGN_IN.test(url));

  email    = '';
  password = '';
  loading  = signal(false);
  error    = signal('');

  async submit() {
    if (!this.email || !this.password) {
      this.error.set('Please enter your email and password.');
      return;
    }
    this.loading.set(true);
    this.error.set('');
    try {
      await this.auth.login(this.email, this.password);
      // 025 FR-026/FR-022: sign-in resumes the mode the user was last in — a board user
      // lands on their community's home (or the My Communities list), a resident on the
      // dashboard. Shared with the `/app` landing guard so the rule cannot drift.
      const target = landingTargetFor(this.auth.user());
      this.nav.setActiveCommunity(target.activeCommunityId);
      if (this.returnUrl) await this.router.navigateByUrl(this.returnUrl);
      else this.router.navigate(target.commands);
    } catch {
      this.error.set('Invalid email or password.');
    } finally {
      this.loading.set(false);
    }
  }
}
