import { CurrencyPipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SetupStep } from '../../core/services/community-settings.service';
import { DisabledReasonDirective } from '../../shared/disabled-reason.directive';
import { refusalMessage } from '../../shared/refusal-messages';
import { CommunitySettingsContext } from './community-settings-context';
import { InviteOwnersComponent } from './homes/invite-owners.component';
import { SETUP_STEPS } from './setup-steps';

/**
 * 030 FR-029a: what is left before a community can go live, at the top of its Profile while it is
 * Onboarding. The server says what is done and what comes next. The next step has the main button.
 */
@Component({
  selector: 'app-setup-list',
  standalone: true,
  imports: [CurrencyPipe, RouterLink, DisabledReasonDirective, InviteOwnersComponent],
  template: `
    @if (setup(); as s) {
      <section class="card sl" aria-labelledby="sl-title">
        <h3 class="section-title" id="sl-title">Set up {{ name() }}</h3>
        <p class="muted">Residents see nothing until the community is Active.</p>
        <ol class="sl__steps">
          @for (step of steps; track step.id) {
            <li [attr.data-step]="step.id">
              <p class="sl__name"><b>{{ step.label }}</b><span class="sr-only">, </span>
                @switch (stateOf(step.id)) {
                  @case ('done') { <span class="pill pill--ok">Done</span> }
                  @case ('next') { <span class="pill pill--rose">Next</span> }
                  @default { <span class="pill">To do</span> }
                }
              </p>
              @switch (step.id) {
                @case ('appoint-manager') {
                  @if (isDone(step.id)) { <p class="muted">It has a Community Manager with no end date.</p> }
                  @else {
                    <p class="muted">It needs a Community Manager with no end date before it can be marked Active.</p>
                    <a class="btn" [class.btn--primary]="isNext(step.id)" [routerLink]="to(step.section)">Appoint a manager</a>
                  }
                }
                @case ('add-homes') {
                  @if (s.homes) { <p class="muted">{{ s.homes === 1 ? '1 home.' : s.homes + ' homes.' }}</p> }
                  @else {
                    <p class="muted">Import them from a spreadsheet, or add them one at a time.</p>
                    <a class="btn" [class.btn--primary]="isNext(step.id)" [routerLink]="to(step.section)">Add homes</a>
                  }
                }
                @case ('invite-residents') {
                  @if (!s.homes) { <p class="muted">Add homes first.</p> }
                  @else if (s.ownersToInvite) {
                    <p class="muted">{{ s.ownersToInvite === 1 ? '1 owner has' : s.ownersToInvite + ' owners have' }} an email address and no invitation. Invitations are sent when the community is marked Active.</p>
                    @if (canInvite()) { <button type="button" class="btn" [class.btn--primary]="isNext(step.id)" (click)="owners.ask()">Invite owners</button> }
                  } @else if (s.homesWithPeople) {
                    <p class="muted">{{ s.homesWithPeople }} of {{ s.homes === 1 ? '1 home has' : s.homes + ' homes have' }} a resident or an invitation.</p>
                  } @else {
                    <p class="muted">No owner has an email address. Add it on their home, or invite someone yourself.</p>
                    <a class="btn" [class.btn--primary]="isNext(step.id)" [routerLink]="to('residents')">Invite a resident</a>
                  }
                  <app-invite-owners [communityId]="communityId()" [communityName]="name()" (changed)="reload()" #owners />
                }
                @case ('check-dues') {
                  @if (s.homesCharged) {
                    <p class="muted">{{ s.homesCharged === 1 ? '1 home is' : s.homesCharged + ' homes are' }} charged {{ s.monthlyTotal | currency }} a month in total, from the first due day after the community is Active.</p>
                    <a class="link" [routerLink]="to(step.section)">Dues and late fees</a>
                  } @else if (s.homes) {
                    <p class="muted">No home is charged dues yet. Set the amount on each home.</p>
                    <a class="btn" [class.btn--primary]="isNext(step.id)" [routerLink]="to('homes')">Set dues</a>
                  } @else { <p class="muted">Each home's dues are set when you add it.</p> }
                }
                @case ('mark-active') {
                  @if (mayActivate()) {
                    <p class="muted">Residents can sign in, and invitations are sent.</p>
                    <button type="button" class="btn" [class.btn--primary]="isNext(step.id)" [appDisabledReason]="reason()" (click)="markActive()">Mark Active</button>
                  } @else { <p class="muted">A Company Administrator does this. Resident invitations are sent then.</p> }
                }
              }
            </li>
          }
        </ol>
      </section>
    }
  `,
  styles: [`
    :host { display: contents; }
    .sl { display: flex; flex-direction: column; gap: 10px; }
    .sl__steps { list-style: none; display: grid; gap: 14px; }
    .sl__steps > li { display: flex; flex-direction: column; align-items: flex-start; gap: 6px; border-left: 3px solid var(--lav-2); padding-left: 12px; }
    .sl__name { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
  `],
})
export class SetupListComponent {
  private ctx = inject(CommunitySettingsContext);

  readonly steps = SETUP_STEPS;
  readonly setup = computed(() => this.ctx.settings()?.setup ?? null);
  readonly name = computed(() => this.ctx.settings()?.communityName ?? '');
  readonly communityId = computed(() => this.ctx.communityId() ?? '');
  readonly canInvite = computed(() => !!this.ctx.settings()?.can.manageResidents);
  /** A Company Administrator gets the button, disabled with its reason while it can't be used (FR-010). */
  readonly mayActivate = computed(() => {
    const activate = this.ctx.settings()?.can.activate;
    return !!activate && (activate.allowed || !!activate.reasonCode);
  });
  readonly reason = computed(() => {
    const activate = this.ctx.settings()?.can.activate;
    return !activate || activate.allowed ? null : refusalMessage(activate.reasonCode, { communityName: this.name(), audience: this.ctx.audience() });
  });

  isDone(step: SetupStep): boolean {
    return !!this.setup()?.done.includes(step);
  }

  isNext(step: SetupStep): boolean {
    return this.setup()?.next === step;
  }

  stateOf(step: SetupStep): 'done' | 'next' | 'todo' {
    return this.isDone(step) ? 'done' : this.isNext(step) ? 'next' : 'todo';
  }

  to(section: string): string[] {
    return this.ctx.sectionPath(section);
  }

  markActive(): void {
    this.ctx.requestLifecycle('activate');
  }

  reload(): void {
    void this.ctx.reload();
  }
}
