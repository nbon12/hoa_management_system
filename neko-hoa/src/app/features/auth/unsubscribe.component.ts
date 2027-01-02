import { Component, HostListener, OnDestroy, OnInit, ViewChild, inject, signal } from '@angular/core';
import { Meta } from '@angular/platform-browser';
import { RouterLink } from '@angular/router';
import { NotificationSettingsService, Unsubscribe } from '../../core/services/notification-settings.service';
import { RATE_LIMITED_MESSAGE, refusalCodeOf } from '../../shared/refusal-messages';
import { AuthCardComponent } from './auth-card.component';

type View = 'checking' | 'ask' | 'off' | 'already' | 'unknown' | 'unchecked';

const HEADINGS: Record<View, string> = {
  checking: 'Checking your link', ask: 'Turn off these emails?', off: 'These emails are off', already: 'These emails are already off',
  unknown: "This link doesn't work", unchecked: "Couldn't check your link",
};

/**
 * 043 US4: turns one kind of email off with the link in it (`/unsubscribe#t=…`), without signing in. Opening the
 * page changes nothing, because mail scanners open links too. As on the reset page, the link leaves the address bar.
 */
@Component({
  selector: 'app-unsubscribe',
  standalone: true,
  imports: [RouterLink, AuthCardComponent],
  template: `
    <app-auth-card [heading]="headings[view()]">
      @switch (view()) {
        @case ('checking') { <p role="status">One moment…</p> }
        @case ('ask') {
          @if (problem()) { <div class="alert alert--error" role="alert"><span>{{ problem() }}</span></div> }
          <p class="un__names">You won't get emails about <b>{{ about()!.label }}</b> from <b>{{ about()!.place }}</b> any more. Your other emails don't change.</p>
          <p><button type="button" class="btn btn--primary un__btn" [attr.aria-disabled]="saving()" (click)="turnOff()">{{ saving() ? 'Turning off…' : 'Turn off these emails' }}</button></p>
        }
        @case ('off') {
          <p role="status" class="un__names">You won't get emails about <b>{{ about()!.label }}</b> from <b>{{ about()!.place }}</b> any more. You can turn them on again in your settings.</p>
        }
        @case ('already') {
          <p class="un__names">You don't get emails about <b>{{ about()!.label }}</b> from <b>{{ about()!.place }}</b>. You can turn them on again in your settings.</p>
        }
        @case ('unknown') { <p>Open the link from your email again, or turn the emails off in your settings.</p> }
        @case ('unchecked') {
          <p role="alert">{{ problem() }}</p>
          <p><button type="button" class="btn un__btn" (click)="check()">Try again</button></p>
        }
      }
      @if (view() !== 'checking' && view() !== 'unchecked') {
        <p><a class="link" routerLink="/app/account/notifications">See all your notification settings</a> (you need to sign in)</p>
      }
    </app-auth-card>
  `,
  styles: [`.un__btn { min-height: 44px; } .un__names { overflow-wrap: anywhere; }`],
})
export class UnsubscribeComponent implements OnInit, OnDestroy {
  private readonly service = inject(NotificationSettingsService);
  private readonly meta = inject(Meta);
  @ViewChild(AuthCardComponent) private card?: AuthCardComponent;
  readonly headings = HEADINGS;

  private token = '';
  readonly view = signal<View>('checking');
  readonly about = signal<Unsubscribe | null>(null);
  readonly problem = signal('');
  readonly saving = signal(false);

  constructor() {
    this.meta.updateTag({ name: 'referrer', content: 'no-referrer' });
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
    void this.check();
  }

  async check(): Promise<void> {
    if (!this.token) return this.show('unknown');
    const token = this.token;
    this.view.set('checking');
    this.problem.set('');
    try {
      const about = await this.service.checkLink(token);
      if (token !== this.token) return;
      this.about.set(about);
      this.show(about.on ? 'ask' : 'already');
    } catch (err) {
      if (token === this.token) this.refuse(err, 'unchecked', 'Check your connection and try again.');
    }
  }

  async turnOff(): Promise<void> {
    if (this.saving()) return;
    const token = this.token;
    this.saving.set(true);
    this.problem.set('');
    try {
      await this.service.turnOff(token);
      if (token === this.token) this.show('off');
    } catch (err) {
      if (token === this.token) this.refuse(err, 'ask', "Couldn't turn them off. Check your connection and try again.");
    } finally {
      this.saving.set(false);
    }
  }

  private refuse(err: unknown, view: View, offline: string): void {
    const code = refusalCodeOf(err);
    if (code === 'UNSUBSCRIBE_LINK_INVALID' || code === 'VALIDATION_ERROR') return this.show('unknown');
    this.problem.set(code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : offline);
    if (view !== this.view()) this.show(view);
  }

  private show(view: View): void {
    this.view.set(view);
    this.card?.focusTitle();
  }
}
