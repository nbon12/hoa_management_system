import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../../core/services/auth.service';
import { BoardService, CommunityOverview } from '../../../core/services/board.service';
import { formatPlainDate } from '../../../shared/date-format';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { refusalCodeOf } from '../../../shared/refusal-messages';
import { libraryContext } from '../../library/library-context';
import { arcContext } from '../architectural/arc-context';
import { NeedsYourVoteCardComponent } from '../architectural/needs-your-vote-card.component';
import { GlossaryPanelComponent } from '../metrics/glossary-panel.component';
import { MetricQuestion, MetricsSectionComponent } from '../metrics/metrics-section.component';

/** 044: where board mode opens. What is waiting, how the community is doing, and what it is. */
@Component({
  selector: 'app-community-home',
  standalone: true,
  imports: [RouterLink, GlossaryPanelComponent, MetricsSectionComponent, NeedsYourVoteCardComponent, StatePanelComponent],
  template: `
    <div>
      <div class="home__title">
        <h1 class="page-title">{{ name() }}</h1>
        @if (overview()?.status === 'Onboarding') { <span class="pill">Onboarding</span> }
      </div>
      @if (overview()?.homes) { <p class="muted">{{ homes() }}</p> }
    </div>

    @if (state() === 'denied') {
      <app-state-panel kind="denied" noun="this community" />
    } @else {
      <!-- 027 US5: only board members vote. -->
      @if (isBoardMember()) { <app-arc-needs-your-vote-card /> }

      @if (!answered()) {
        <app-state-panel kind="loading" noun="this community" />
      } @else if (noHomes()) {
        <section class="card">
          <app-state-panel kind="empty" noun="homes" [detail]="noHomesDetail()">
            @if (roles.isManager()) { <a class="btn btn--primary" routerLink="/app/board/settings/homes">Go to homes</a> }
          </app-state-panel>
        </section>
      } @else {
        <app-metrics-section [communityId]="ctx.communityId()!" surface="CommunityHomeHero" heading="Needs attention" noun="what needs attention" (help)="question.set($event)" />
        <div class="metric-columns">
          <app-metrics-section [communityId]="ctx.communityId()!" surface="CommunityMetrics" heading="Community numbers" noun="community numbers" (help)="question.set($event)" />
          <app-metrics-section [communityId]="ctx.communityId()!" surface="WorkProcessed" heading="Done in the last 30 days" noun="what was done lately" (help)="question.set($event)" />
        </div>
      }

      @if (answered() && state() !== 'ready') {
        <section class="card" aria-labelledby="about-title">
          <h2 class="section-title" id="about-title">About this community</h2>
          <app-state-panel [kind]="$any(state())" noun="the community's details" (retry)="load()" />
        </section>
      } @else if (overview(); as o) {
        <section class="card" aria-labelledby="about-title">
          <div class="metric-head home__about">
            <h2 class="section-title" id="about-title">About this community</h2>
            @if (roles.isManager()) { <a class="link" routerLink="/app/board/settings/profile">Edit the profile</a> }
          </div>
          @if (o.description) { <p class="home__description">{{ o.description }}</p> }
          <dl class="metric-facts">
            @for (fact of facts(); track fact[0]) {
              <div><dt>{{ fact[0] }}</dt><dd [class.muted]="!fact[1]">{{ fact[1] || 'Not added yet' }}</dd></div>
            }
            <div><dt>Community ID</dt><dd class="mono">{{ o.id }}</dd></div>
          </dl>
        </section>
      }
    }

    @if (question(); as q) { <app-glossary-panel [descriptors]="q.rows" [target]="q.id" (close)="question.set(null)" /> }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .home__title { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; }
    .home__about { margin-bottom: 10px; }
    .home__about .section-title { margin: 0; }
    .home__description { max-width: 72ch; margin: 0 0 12px; white-space: pre-line; overflow-wrap: anywhere; }
    a.btn { text-decoration: none; }
  `],
})
export class CommunityHomeComponent {
  private auth = inject(AuthService);
  private board = inject(BoardService);
  private router = inject(Router);
  /** Keeps the community in the address, so that a reload opens the same one (FR-009). */
  readonly ctx = libraryContext();
  readonly roles = arcContext();

  readonly overview = signal<CommunityOverview | null>(null);
  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  /** Known or failed once: from then on the numbers stay on the page, also while the details are tried again. */
  readonly answered = signal(false);
  /** The number whose meaning is open. */
  readonly question = signal<MetricQuestion | null>(null);

  private readonly memberships = computed(() => (this.auth.user()?.memberships ?? []).filter(m => m.communityId === this.ctx.communityId()));
  readonly isBoardMember = computed(() => this.memberships().some(m => m.role === 'BoardMember'));
  readonly name = computed(() => this.overview()?.communityName ?? this.memberships()[0]?.communityName ?? 'Community');
  readonly homes = computed(() => { const n = this.overview()!.homes; return `${n.toLocaleString('en-US')} ${n === 1 ? 'home' : 'homes'}`; });
  /** Retired homes can still owe money, so the numbers stay while there are any. */
  readonly noHomes = computed(() => this.overview()?.homes === 0 && this.overview()?.retiredHomes === 0);
  readonly noHomesDetail = computed(() => 'The numbers about dues, violations and residents start once homes are added.'
    + (this.roles.isManager() ? '' : ' A Community Manager can add them.'));
  readonly facts = computed<[string, string | null][]>(() => {
    const o = this.overview()!;
    const date = (value: string | null) => value && formatPlainDate(value);
    return [['Legal name', o.legalName], ['County', o.county], ['Formed', date(o.formationDate)], ['Managed since', date(o.managementStartDate)]];
  });
  private seq = 0;

  constructor() {
    effect(() => {
      const community = this.ctx.communityId();
      untracked(() => {
        this.overview.set(null);
        this.answered.set(false);
        this.question.set(null);
        if (community) void this.load(); else void this.router.navigate(['/app/board/communities']);
      });
    });
  }

  async load(): Promise<void> {
    const seq = ++this.seq;
    this.state.set('loading');
    try {
      const overview = await this.board.getOverview(this.ctx.communityId()!);
      if (seq !== this.seq) return;
      this.overview.set(overview);
      this.state.set('ready');
    } catch (err) {
      if (seq === this.seq) this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    } finally {
      if (seq === this.seq) this.answered.set(true);
    }
  }
}
