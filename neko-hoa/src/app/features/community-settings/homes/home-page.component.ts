import { CurrencyPipe } from '@angular/common';
import { Component, DestroyRef, ElementRef, Injector, afterNextRender, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Home, HomeDetail, HomeFields, HomesService } from '../../../core/services/homes.service';
import { ToastService } from '../../../core/services/toast.service';
import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';
import { DisabledReasonDirective } from '../../../shared/disabled-reason.directive';
import { EditFormComponent, FieldControlDirective, FormError, FormFieldComponent } from '../../../shared/patterns/form.component';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { injectSettingsAddress } from '../settings-address';
import { HomeAccessPillComponent } from './home-access-pill.component';
import { HomeResidentsComponent } from './home-residents.component';
import { HomeStatusDialogComponent } from './home-status-dialog.component';
import { InviteOwnerDialogComponent, canInviteOwner } from './invite-owner-dialog.component';

type Draft = Record<'address' | 'city' | 'state' | 'zip' | 'ownerName' | 'secondOwner' | 'ownerEmail' | 'monthlyDues' | 'dueDay', string>;

const BLANK: Draft = { address: '', city: '', state: '', zip: '', ownerName: '', secondOwner: '', ownerEmail: '', monthlyDues: '', dueDay: '1' };

function draftOf(home: Home): Draft {
  return {
    address: home.address, city: home.city, state: home.state, zip: home.zip, ownerName: home.ownerName, secondOwner: home.secondOwner ?? '',
    ownerEmail: home.ownerEmail ?? '', monthlyDues: home.monthlyDues.toFixed(2), dueDay: String(home.dueDay),
  };
}

/**
 * The amount as typed, such as "$1,185.00". A comma counts only between thousands, so "185,00" isn't read as 18500.
 * What isn't an amount becomes -1, which the server refuses in its own words.
 */
export function parseDues(text: string): number {
  const plain = text.replace(/[$\s]/g, '');
  return /^(\d{1,9}|\d{1,3}(,\d{3}){1,2})(\.\d{1,4})?$/.test(plain) ? Number(plain.replace(/,/g, '')) : -1;
}

/** The same idea: 0 isn't a day. */
export function parseDay(text: string): number {
  return /^\d{1,3}$/.test(text.trim()) ? Number(text.trim()) : 0;
}

/**
 * 038 US1: add a home (`…/settings/homes/new`) or change one (`…/settings/homes/:homeId`). The server
 * checks every field, so this page holds no rules of its own; an edit sends only what changed.
 */
@Component({
  selector: 'app-home-page',
  standalone: true,
  imports: [CurrencyPipe, RouterLink, EditFormComponent, FormFieldComponent, FieldControlDirective, StatePanelComponent, DisabledReasonDirective, HomeAccessPillComponent, HomeResidentsComponent, HomeStatusDialogComponent, InviteOwnerDialogComponent],
  template: `
    <nav aria-label="Breadcrumb">
      <ol class="hp__crumbs">
        <li><a class="link" [routerLink]="address.base()">Community settings</a></li>
        <li><span aria-hidden="true">› </span><a class="link" [routerLink]="list()">Homes</a></li>
        <li><span aria-hidden="true">› </span><span aria-current="page">{{ title() }}</span></li>
      </ol>
    </nav>
    <h1 class="page-title">{{ title() }}</h1>
    @if (state() === 'ready') {
      <div [class.hp__cols]="detail()">
        @if (canEdit()) {
          <app-edit-form [label]="title()" [submitLabel]="homeId() ? 'Save changes' : 'Add home'" [saving]="saving()" [errors]="errors()" [refusal]="refusal()"
                         (submitted)="save()" (cancelled)="leave()">
            <div class="edit-form__grid">
              <app-form-field name="address" label="Street address" help="Include the unit, such as 3 Harbor Court, Unit B." [wide]="true">
                <input class="field" appFieldControl maxlength="200" autocomplete="off" [value]="draft().address" (input)="set('address', $event)" />
              </app-form-field>
              <app-form-field name="city" label="City"><input class="field" appFieldControl maxlength="100" autocomplete="off" [value]="draft().city" (input)="set('city', $event)" /></app-form-field>
              <app-form-field name="state" label="State" help="Two letters."><input class="field" appFieldControl maxlength="2" autocomplete="off" [value]="draft().state" (input)="set('state', $event)" /></app-form-field>
              <app-form-field name="zip" label="ZIP code"><input class="field" appFieldControl maxlength="10" inputmode="numeric" autocomplete="off" [value]="draft().zip" (input)="set('zip', $event)" /></app-form-field>
              <app-form-field name="ownerName" label="Owner" help="A person, or a company such as Juniper Holdings LLC." [wide]="true">
                <input class="field" appFieldControl maxlength="200" autocomplete="off" [value]="draft().ownerName" (input)="set('ownerName', $event)" />
              </app-form-field>
              <app-form-field name="secondOwner" label="Second owner" [optional]="true" [wide]="true">
                <input class="field" appFieldControl maxlength="200" autocomplete="off" [value]="draft().secondOwner" (input)="set('secondOwner', $event)" />
              </app-form-field>
              <app-form-field name="ownerEmail" label="Owner email" [optional]="true" [wide]="true" [help]="emailHelp()">
                <input class="field" type="email" appFieldControl maxlength="254" autocomplete="off" [value]="draft().ownerEmail" (input)="set('ownerEmail', $event)" />
              </app-form-field>
              <app-form-field name="monthlyDues" label="Monthly dues" help="In dollars.">
                <input class="field" appFieldControl maxlength="15" inputmode="decimal" autocomplete="off" [value]="draft().monthlyDues" (input)="set('monthlyDues', $event)" />
              </app-form-field>
              <app-form-field name="dueDay" label="Due day" help="Day of the month, 1 to 28.">
                <input class="field" appFieldControl maxlength="2" inputmode="numeric" autocomplete="off" [value]="draft().dueDay" (input)="set('dueDay', $event)" />
              </app-form-field>
            </div>
          </app-edit-form>
        }
        @if (detail(); as d) {
          <div class="hp__side">
          @if (d.home.retired) {
            <section class="card" aria-labelledby="hp-retired">
              <h2 class="section-title" id="hp-retired">This home is retired</h2>
              <p class="muted">No dues are charged to it, and nobody can be invited to it.</p>
              @if (canWrite()) { <button type="button" class="btn hp__action" (click)="changingStatus.set(true)">Bring back</button> }
            </section>
            <app-home-residents [communityId]="address.communityId() ?? ''" [homeId]="d.home.homeId" [mode]="address.mode" [canWrite]="canWrite()" />
          }
          <section class="card" aria-labelledby="hp-about">
            <h2 class="section-title" id="hp-about">About this home</h2>
            <dl class="hp__facts">
              <div><dt>Account number</dt><dd>{{ d.home.accountNumber }}</dd></div>
              @if (!d.home.retired) { <div><dt>Resident access</dt><dd><app-home-access-pill [home]="d.home" /></dd></div> }
              @if (d.balance !== null) { <div><dt>Balance</dt><dd>{{ d.balance | currency }}</dd></div> }
              @if (!canEdit()) {
                <div><dt>City, state and ZIP code</dt><dd>{{ d.home.city }}, {{ d.home.state }} {{ d.home.zip }}</dd></div>
                <div><dt>Owner</dt><dd>{{ d.home.ownerName }}</dd></div>
                @if (d.home.secondOwner) { <div><dt>Second owner</dt><dd>{{ d.home.secondOwner }}</dd></div> }
                <div><dt>Owner email</dt><dd>{{ d.home.ownerEmail || 'None' }}</dd></div>
                <div><dt>Monthly dues</dt><dd>{{ d.home.monthlyDues | currency }}</dd></div>
                <div><dt>Due day</dt><dd>{{ d.home.dueDay }}</dd></div>
              }
            </dl>
            @if (canWrite() && canInvite(d.home)) {
              @if (d.home.ownerEmail) {
                <button type="button" class="btn hp__action" [appDisabledReason]="unsaved()" (click)="inviting.set(true)">{{ d.home.access === 'InvitationExpired' ? 'Invite again' : 'Invite owner' }}</button>
              } @else { <p class="muted hp__action">Add an owner email to invite them.</p> }
            }
          </section>
          @if (canEdit()) {
            <section class="card" aria-labelledby="hp-retire">
              <h2 class="section-title" id="hp-retire">Retire this home</h2>
              <p class="muted">For lots that were merged, or a home added by mistake. Its history stays.</p>
              <button type="button" class="btn btn--danger hp__action" [appDisabledReason]="unsaved()" (click)="changingStatus.set(true)">Retire home</button>
            </section>
          }
          </div>
        }
      </div>
      @if (changingStatus() && detail(); as d) {
        <app-home-status-dialog [communityId]="address.communityId() ?? ''" [home]="d.home" [detail]="d" (done)="onDone($event)" (dismissed)="changingStatus.set(false)" />
      }
      @if (inviting() && detail(); as d) {
        <app-invite-owner-dialog [communityId]="address.communityId() ?? ''" [communityName]="'the community'" [home]="d.home" [sendsNow]="d.sendsNow"
                                 (invited)="onDone($event)" (dismissed)="inviting.set(false)" />
      }
    } @else {
      <app-state-panel [kind]="state() === 'denied' ? 'denied' : state() === 'error' ? 'error' : 'loading'" noun="this home" (retry)="load()" />
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .hp__crumbs { list-style: none; display: flex; flex-wrap: wrap; gap: 6px; color: var(--ink-soft); }
    .hp__cols { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(300px, 100%), 1fr)); gap: 14px; align-items: start; }
    .hp__facts { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 10px 16px; margin-top: 10px; }
    .hp__side { display: flex; flex-direction: column; gap: 14px; }
    .hp__action { margin-top: 12px; }
    .hp__facts dt { font-size: 12px; color: var(--ink-soft); }
    .hp__facts dd { overflow-wrap: anywhere; }
  `],
})
export class HomePageComponent {
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private homes = inject(HomesService);
  private toasts = inject(ToastService);
  private injector = inject(Injector);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);
  readonly address = injectSettingsAddress();

  private readonly params = toSignal(this.route.paramMap, { initialValue: this.route.snapshot.paramMap });
  /** Null when adding. */
  readonly homeId = computed(() => this.params().get('homeId'));
  readonly list = computed(() => [...this.address.base(), 'homes']);

  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly detail = signal<HomeDetail | null>(null);
  readonly draft = signal<Draft>(BLANK);
  readonly saving = signal(false);
  readonly errors = signal<FormError[]>([]);
  readonly refusal = signal('');
  readonly inviting = signal(false);
  readonly changingStatus = signal(false);
  readonly canInvite = canInviteOwner;
  /** An action on the home reloads it, and an invitation goes to the saved email, so edits are saved first. */
  readonly unsaved = computed(() => this.detail() && Object.keys(this.changes()).length ? 'Save your changes first.' : null);
  /** What changing the email does: it never changes who has access. */
  readonly emailHelp = computed(() => {
    const access = this.detail()?.home.access;
    return access === 'Invited' ? 'If an invitation was sent to this address and you change it, that invitation stops working. You can then send a new one.'
      : access === 'HasAccess' ? "Changing it doesn't change who can see the home in the app."
        : "Used to invite the owner. They aren't emailed until you invite them.";
  });
  readonly canWrite = computed(() => this.detail()?.canWrite ?? true);
  /** A retired home is brought back before it is changed. */
  readonly canEdit = computed(() => this.canWrite() && !this.detail()?.home.retired);
  readonly title = computed(() => this.detail()?.home.address ?? (this.homeId() ? 'Home' : 'Add a home'));
  private seq = 0;
  /** The person went somewhere else while a save was running, so don't pull them back. */
  private gone = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => { this.gone = true; });
    effect(() => {
      this.address.communityId();
      this.homeId();
      untracked(() => void this.load());
    });
  }

  async load(): Promise<void> {
    const [communityId, homeId] = [this.address.communityId(), this.homeId()];
    const seq = ++this.seq;
    this.detail.set(null);
    // Board mode with several managed communities and none chosen: choose one first.
    if (!communityId) { void this.router.navigate(['/app/board/communities']); return; }
    if (!homeId) { this.draft.set(BLANK); this.state.set('ready'); return; }
    this.state.set('loading');
    try {
      const detail = await this.homes.get(communityId, homeId);
      if (seq !== this.seq) return;
      this.detail.set(detail);
      this.draft.set(draftOf(detail.home));
      this.state.set('ready');
      // "Add email" on the list opens the home at that field.
      if (this.route.snapshot.queryParamMap.get('field') === 'ownerEmail')
        afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>('input[type=email]')?.focus(), { injector: this.injector });
    } catch (err) {
      if (seq === this.seq) this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }

  set(field: keyof Draft, event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.draft.update(d => ({ ...d, [field]: value }));
  }

  async save(): Promise<void> {
    const communityId = this.address.communityId();
    if (!communityId || this.saving()) return;
    const homeId = this.homeId();
    const fields = this.changes();
    if (homeId && !Object.keys(fields).length) { this.leave(); return; }
    this.saving.set(true);
    this.errors.set([]);
    this.refusal.set('');
    try {
      const home = homeId ? await this.homes.edit(communityId, homeId, fields) : await this.homes.add(communityId, fields);
      this.toasts.show(homeId ? `Changes to ${home.address} were saved.` : `${home.address} was added.`);
      if (!this.gone) this.leave();
    } catch (err) {
      this.refuse(err);
    } finally {
      this.saving.set(false);
    }
  }

  onDone(message: string): void {
    this.inviting.set(false);
    this.changingStatus.set(false);
    this.toasts.show(message);
    void this.load();
  }

  leave(): void {
    void this.router.navigate(this.list());
  }

  /** Every field when adding. When editing, those that differ from what was loaded. */
  private changes(): HomeFields {
    const loaded = this.detail();
    const before = loaded ? draftOf(loaded.home) : null;
    const now = this.draft();
    const fields: HomeFields = {};
    for (const key of Object.keys(now) as (keyof Draft)[]) {
      if (before && before[key] === now[key]) continue;
      if (key === 'monthlyDues') fields.monthlyDues = now.monthlyDues.trim() || before ? parseDues(now.monthlyDues) : null;
      else if (key === 'dueDay') fields.dueDay = parseDay(now.dueDay);
      else fields[key] = now[key];
    }
    return fields;
  }

  private refuse(err: unknown): void {
    const code = refusalCodeOf(err);
    const errors = (err as { error?: { errors?: FormError[] } | null } | null)?.error?.errors ?? [];
    if (code === 'FORBIDDEN') this.state.set('denied');
    else if (code === 'VALIDATION_ERROR' && errors.length) this.errors.set(errors.map(e => ({ field: e.field, message: e.message })));
    else if (code === 'RATE_LIMITED') this.refusal.set(RATE_LIMITED_MESSAGE);
    else this.refusal.set((code && serverMessageOf(err)) || SAVE_FAILED_MESSAGE);
  }
}
