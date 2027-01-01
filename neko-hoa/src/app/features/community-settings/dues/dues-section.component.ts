import { CurrencyPipe } from '@angular/common';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DuesService, DuesSettings } from '../../../core/services/dues.service';
import { parseAmount } from '../../../shared/amount';
import { formatPlainDate } from '../../../shared/date-format';
import { ChoiceGroupComponent, EditFormComponent, FieldControlDirective, FormError, FormFieldComponent } from '../../../shared/patterns/form.component';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { RATE_LIMITED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';
import { CommunitySettingsContext } from '../community-settings-context';

/** The answer may have been lost after it was saved. Saving the same thing again is harmless. */
const NOT_CONFIRMED = "Couldn't confirm that it was saved. Check your connection, then save again.";

/** 039 US2: the Dues and late fees section of Community settings. The server checks the fields. */
@Component({
  selector: 'app-dues-section',
  standalone: true,
  imports: [CurrencyPipe, RouterLink, ChoiceGroupComponent, EditFormComponent, FieldControlDirective, FormFieldComponent, StatePanelComponent],
  template: `
    <h2 class="section-title" tabindex="-1" data-section-heading>Dues and late fees</h2>
    <div role="status">@if (saved()) { <div class="alert alert--success"><span>{{ saved() }}</span></div> }</div>
    @if (dues(); as d) {
      <section class="card" aria-labelledby="dues-late" data-setting-id="late-fee" tabindex="-1">
        <h3 class="section-title" id="dues-late">Late fees</h3>
        @if (d.canWrite) {
          <app-edit-form label="Late fees" submitLabel="Save late fee" [cancellable]="false" [saving]="saving()" [errors]="errors()" [refusal]="refusal()" (submitted)="save()">
            <div class="edit-form__grid">
              <app-choice-group name="enabled" label="Charge a late fee?" [wide]="true">
                <label class="dlg-radio"><input type="radio" name="late-fee" [checked]="!on()" (change)="on.set(false)" /> <span>No</span></label>
                <label class="dlg-radio"><input type="radio" name="late-fee" [checked]="on()" (change)="on.set(true)" />
                  <span>Yes<br /><span class="field-help">Added to a home that hasn't paid its dues in time.</span></span></label>
              </app-choice-group>
              @if (on()) {
                <app-form-field name="days" label="Days after the dues are charged" help="1 to 60 days.">
                  <input class="field" appFieldControl inputmode="numeric" maxlength="3" autocomplete="off" [value]="days()" (input)="days.set(text($event))" />
                </app-form-field>
                <app-form-field name="amount" label="Late fee" help="In dollars, once for each missed month.">
                  <input class="field" appFieldControl inputmode="decimal" maxlength="12" autocomplete="off" [value]="amount()" (input)="amount.set(text($event))" />
                </app-form-field>
                <div class="edit-form__wide">
                  <p class="muted">A new or stricter fee applies to dues charged from today on, not to homes that are already behind.</p>
                  <p class="muted">Your community's documents and state law limit late fees. NekoHOA doesn't check those limits.</p>
                </div>
              }
            </div>
          </app-edit-form>
        } @else {
          <p>{{ readOnlyRule() }}</p>
        }
      </section>
      <section class="card" aria-labelledby="dues-monthly" data-setting-id="monthly-dues" tabindex="-1">
        <h3 class="section-title" id="dues-monthly">Monthly dues</h3>
        @if (d.homes) {
          <p>{{ d.homes === 1 ? '1 home is' : d.homes + ' homes are' }} charged {{ d.monthlyTotal | currency }} a month{{ d.homes === 1 ? ', on its due day.' : ' in total, each on its own due day.' }}
            @if (onboarding()) { Charging starts when the community is marked Active. }</p>
          <p><a class="link" [routerLink]="homesPath()">Change dues for a home</a></p>
        } @else {
          <p>No home has dues yet.</p>
          <p><a class="link" [routerLink]="homesPath()">Go to homes</a></p>
        }
      </section>
    } @else {
      <app-state-panel [kind]="state()" noun="dues and late fees" (retry)="load()" />
    }
  `,
  styles: [`:host { display: flex; flex-direction: column; gap: 12px; } .card p { margin-top: 8px; }`],
})
export class DuesSectionComponent {
  private ctx = inject(CommunitySettingsContext);
  private svc = inject(DuesService);

  readonly dues = signal<DuesSettings | null>(null);
  readonly state = signal<'loading' | 'error' | 'denied'>('loading');
  readonly on = signal(false);
  readonly days = signal('');
  readonly amount = signal('');
  readonly saving = signal(false);
  readonly errors = signal<FormError[]>([]);
  readonly refusal = signal('');
  readonly saved = signal('');

  private readonly status = computed(() => this.ctx.settings()?.status);
  readonly onboarding = computed(() => this.status() === 'Onboarding');
  readonly homesPath = computed(() => this.ctx.mode() === 'company'
    ? ['/app/company/communities', this.ctx.communityId() ?? '', 'settings', 'homes'] : ['/app/board/settings/homes']);
  /** Nobody can change an archived community, and nothing is charged in it. */
  readonly readOnlyRule = computed(() => {
    const fee = this.dues()?.lateFee;
    if (!fee?.enabled) return 'There is no late fee.';
    return `A late fee of ${dollars(fee.amount)} was charged ${days(fee.days)} after the dues. This community is archived, so nothing is charged.`;
  });
  private seq = 0;

  constructor() {
    effect(() => {
      this.ctx.communityId();
      this.status();   // Archiving or restoring changes what may be done here.
      untracked(() => void this.load());
    });
  }

  text(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  async load(): Promise<void> {
    const id = this.ctx.communityId();
    if (!id) return;
    const seq = ++this.seq;
    this.dues.set(null);
    this.saved.set('');
    this.errors.set([]);
    this.refusal.set('');
    this.state.set('loading');
    try {
      const dues = await this.svc.get(id);
      if (seq === this.seq) this.show(dues);
    } catch (err) {
      if (seq === this.seq) this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }

  async save(): Promise<void> {
    const id = this.ctx.communityId();
    if (!id) return;
    const seq = this.seq;
    this.errors.set([]);
    this.refusal.set('');
    this.saved.set('');
    this.saving.set(true);
    try {
      // What isn't a number becomes one that the server refuses in its own words.
      const days = /^\d{1,3}$/.test(this.days().trim()) ? Number(this.days().trim()) : 0;
      const dues = await this.svc.save(id, this.on() ? { enabled: true, amount: parseAmount(this.amount()), days } : { enabled: false, amount: null, days: null });
      if (seq !== this.seq) return;
      this.show(dues);
      this.saved.set(savedMessage(dues));
    } catch (err) {
      if (seq !== this.seq) return;
      const errors = (err as { error?: { errors?: FormError[] } })?.error?.errors;
      if (refusalCodeOf(err) === 'VALIDATION_ERROR' && errors?.length) this.errors.set(errors);
      else this.refusal.set(refusalCodeOf(err) === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : serverMessageOf(err) ?? NOT_CONFIRMED);
    } finally {
      this.saving.set(false);
    }
  }

  private show(dues: DuesSettings): void {
    this.dues.set(dues);
    this.on.set(dues.lateFee.enabled);
    this.days.set(dues.lateFee.days?.toString() ?? '');
    this.amount.set(dues.lateFee.amount?.toFixed(2) ?? '');
  }
}

const dollars = (amount: number | null) => (amount ?? 0).toLocaleString('en-US', { style: 'currency', currency: 'USD' });
const days = (count: number | null) => count === 1 ? '1 day' : `${count} days`;

function savedMessage({ lateFee }: DuesSettings): string {
  if (!lateFee.enabled) return 'Saved. No late fee is charged any more. Fees already charged stay on the ledgers.';
  return `Saved. The fee applies to dues charged from ${formatPlainDate(lateFee.appliesFrom!)}.`
    + (lateFee.firstPossible ? ` The next one can be charged on ${formatPlainDate(lateFee.firstPossible)}.` : '');
}
