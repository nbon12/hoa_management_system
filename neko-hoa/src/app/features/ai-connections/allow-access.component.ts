import { Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AccessPreview, AccessRequest, AiConnectionService } from '../../core/services/ai-connection.service';
import { AuthService } from '../../core/services/auth.service';
import { serverMessageOf } from '../../shared/refusal-messages';
import { LandingFrameComponent } from '../landing/landing-frame.component';

const LEVELS: Record<AccessPreview['communities'][number]['level'], string> = {
  Owner: 'Owner documents', Board: 'Owner and board documents', Manager: 'All documents',
};

/**
 * 034 US1: an AI app sent the person here to ask for access to their documents. They see who asks,
 * where the access goes and what it covers, and answer. A request that can't be used offers no
 * Allow button and sends them nowhere.
 */
@Component({
  selector: 'app-allow-access',
  standalone: true,
  imports: [LandingFrameComponent, RouterLink],
  template: `
    <app-landing-frame>
      @if (leavingTo(); as site) {
        <section class="card aa"><p role="status">Taking you back to {{ site }}…</p></section>
      } @else if (refusal()) {
        <section class="card aa" aria-labelledby="aa-title">
          <h1 class="page-title" id="aa-title" tabindex="-1" #title>This request can't be used</h1>
          <p>{{ refusal() }}</p>
          <p>Nothing was shared. Start again from your AI app, or follow the steps in the portal.</p>
          <a class="btn aa__btn" routerLink="/app/connect-ai">Connect your AI</a>
        </section>
      } @else if (failed()) {
        <section class="card aa" role="alert">
          <p>Couldn't check this request. Check your connection and try again.</p>
          <button type="button" class="btn aa__btn" (click)="load()">Try again</button>
        </section>
      } @else if (preview()) {
        @let p = preview()!;
        <section class="card aa" aria-labelledby="aa-title">
          <h1 class="page-title" id="aa-title" tabindex="-1" #title>Allow <span class="aa__name">{{ p.clientName }}</span> to read your documents?</h1>
          @if (p.isLocalApp) {
            <p class="alert aa__warn"><span aria-hidden="true">⚠</span> <span><b>This app runs on your computer.</b> Allow it only if you just started connecting an app there.</span></p>
          } @else {
            <p class="aa__to">Access will be sent to <b>{{ p.sentTo }}</b>.</p>
          }
          @if (p.communities.length) {
            <div>
              <h2 class="section-title">It can read</h2>
              <ul class="aa__list">
                @for (c of p.communities; track $index) { <li><b>{{ c.name }}</b><span>{{ levels[c.level] }}</span></li> }
              </ul>
            </div>
            <p><b>It can't</b> change anything, or see payments or other people's information.</p>
          } @else {
            <p>There is nothing to share yet: this account can't read any association's documents.</p>
          }
          <p>Signed in as <b>{{ email() }}</b>. <button type="button" class="link aa__link" (click)="switchAccount()">Use another account</button></p>
          @if (error()) { <p class="alert alert--error" role="alert">{{ error() }}</p> }
          <div class="aa__actions">
            @if (p.communities.length) {
              <button type="button" class="btn btn--primary aa__btn" [disabled]="busy()" (click)="answer(true)">Allow</button>
            }
            <button type="button" class="btn aa__btn" [disabled]="busy()" (click)="answer(false)">Don't allow</button>
          </div>
          <p class="muted">NekoHOA doesn't check who makes this app. You can disconnect it at any time under Connect your AI.</p>
        </section>
      } @else {
        <p class="sr-only" role="status">Checking the request…</p>
        <div class="card" aria-hidden="true"><span class="skeleton skeleton--title"></span><span class="skeleton"></span><span class="skeleton skeleton--block"></span></div>
      }
    </app-landing-frame>
  `,
  styles: [`
    .aa { display: flex; flex-direction: column; gap: 14px; padding: 24px; font-size: 14px; }
    .aa h1:focus-visible { outline: 2px solid var(--violet); outline-offset: 4px; border-radius: 4px; }
    .aa__name { overflow-wrap: anywhere; }
    .aa__to b { overflow-wrap: anywhere; }
    .aa__warn { background: var(--warn-bg); border: 1.5px solid var(--ink); font-size: 14px; }
    .aa__list { list-style: none; }
    .aa__list li { display: flex; flex-wrap: wrap; gap: 4px 12px; justify-content: space-between; padding: 8px 0; border-top: 1px dashed var(--line); }
    .aa__link { background: none; border: none; font: inherit; padding: 0; color: var(--ink); }
    .aa__actions { display: grid; grid-template-columns: repeat(auto-fit, minmax(140px, 1fr)); gap: 10px; }
    .aa__btn { min-height: 44px; justify-content: center; font-size: 14px; }
    a.aa__btn { color: var(--ink); text-decoration: none; align-self: flex-start; }
  `],
})
export class AllowAccessComponent {
  private connections = inject(AiConnectionService);
  private auth = inject(AuthService);
  private router = inject(Router);
  private query = inject(ActivatedRoute).snapshot.queryParamMap;

  readonly levels = LEVELS;
  readonly preview = signal<AccessPreview | null>(null);
  readonly refusal = signal('');
  readonly failed = signal(false);
  readonly error = signal('');
  readonly busy = signal(false);
  readonly leavingTo = signal('');
  readonly email = computed(() => this.auth.user()?.email ?? '');
  private readonly title = viewChild<ElementRef<HTMLElement>>('title');

  private readonly request: AccessRequest = {
    clientId: this.query.get('client_id'),
    redirectUri: this.query.get('redirect_uri'),
    responseType: this.query.get('response_type'),
    codeChallenge: this.query.get('code_challenge'),
    codeChallengeMethod: this.query.get('code_challenge_method'),
    scope: this.query.get('scope'),
    resource: this.query.get('resource'),
    state: this.query.get('state'),
  };

  /** Leaves the portal. Replaced in tests. */
  leave = (url: string): void => window.location.assign(url);

  constructor() {
    void this.load();
  }

  async load(): Promise<void> {
    this.failed.set(false);
    try {
      this.preview.set(await this.connections.check(this.request));
    } catch (e) {
      this.refuse(e, () => this.failed.set(true));
    }
    setTimeout(() => this.title()?.nativeElement.focus());
  }

  async answer(allow: boolean): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const url = await this.connections.answer(this.request, allow);
      this.leavingTo.set(this.preview()!.isLocalApp ? this.preview()!.clientName : this.preview()!.sentTo);
      this.leave(url);
    } catch (e) {
      this.refuse(e, () => this.error.set("That didn't work. Check your connection and try again."));
    } finally {
      this.busy.set(false);
    }
  }

  switchAccount(): void {
    const returnUrl = this.router.url;
    this.auth.logout();
    void this.router.navigate(['/login'], { queryParams: { returnUrl } });
  }

  /** A request the server won't accept can't be fixed by trying again; anything else can. */
  private refuse(e: unknown, otherwise: () => void): void {
    const status = (e as { status?: number }).status;
    if (status === 404) this.refusal.set("Connecting an AI isn't available right now.");
    else if (status === 400 || status === 409 || status === 422) this.refusal.set(serverMessageOf(e) ?? "The app that sent you here didn't send a complete request.");
    else otherwise();
  }
}
