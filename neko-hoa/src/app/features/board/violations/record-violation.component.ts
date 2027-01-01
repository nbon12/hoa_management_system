import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Home, HomesService } from '../../../core/services/homes.service';
import { ToastService } from '../../../core/services/toast.service';
import { ViolationsService } from '../../../core/services/violations.service';
import { ComboPickerComponent, PickerOption } from '../../../shared/combo-picker.component';
import { EditFormComponent, FieldControlDirective, FormError, FormFieldComponent } from '../../../shared/patterns/form.component';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';
import { PhotoInputComponent } from '../../../shared/violations/photo-input.component';
import { libraryContext } from '../../library/library-context';
import { emailOutcome } from './email-outcome';

const LIST = '/app/board/violations';
const BLANK = { category: 'Maintenance', title: '', ruleCited: '', description: '', fixBy: '' };

/** 041 US1: record a violation at a home. The server holds every rule. */
@Component({
  selector: 'app-record-violation',
  standalone: true,
  imports: [RouterLink, EditFormComponent, FormFieldComponent, FieldControlDirective, ComboPickerComponent, PhotoInputComponent, StatePanelComponent],
  template: `
    <nav aria-label="Breadcrumb"><ol class="rv__crumbs">
      <li><a class="link" routerLink="/app/board/violations">Violations</a></li><li><span aria-hidden="true">› </span><span aria-current="page">Record a violation</span></li>
    </ol></nav>
    <h1 class="page-title">Record a violation</h1>
    @if (denied()) { <app-state-panel kind="denied" noun="this page" /> } @else {
      <app-edit-form #form label="Record a violation" [submitLabel]="noEmail() ? 'Record violation' : 'Record and email the owner'" [saving]="saving()"
                     [errors]="errors()" [refusal]="refusal()" (submitted)="save()" (cancelled)="leave()">
        @if (noEmail()) {
          <div class="alert alert--error" role="status"><span>This home has no owner email, so the owner won't be emailed.
            <a class="link" [routerLink]="['/app/board/settings/homes', home()!.homeId]">Add one under Homes</a></span></div>
        }
        <div class="edit-form__grid">
          <app-combo-picker class="edit-form__wide" label="Home" [helper]="homesFailed() ? homesProblem : 'Type an address or an owner to search.'" [dropdown]="true" [noun]="['home', 'homes']"
                            [inputId]="form.controlId('homeId')" [options]="options()" [value]="home()?.homeId ?? null" [error]="errorFor('homeId')"
                            (queryChange)="find($event)" (valueChange)="choose($event)" />
          <app-form-field name="category" label="Category">
            <select class="field" appFieldControl (change)="set('category', $event)">
              @for (c of categories; track c) { <option [value]="c" [selected]="c === draft().category">{{ c }}</option> }
            </select>
          </app-form-field>
          <app-form-field name="fixBy" label="Fix by">
            <input class="field" type="date" appFieldControl [value]="draft().fixBy" (input)="set('fixBy', $event)" />
          </app-form-field>
          <app-form-field name="title" label="Title" help="A few words the owner will recognize." [wide]="true">
            <input class="field" appFieldControl maxlength="150" autocomplete="off" [value]="draft().title" (input)="set('title', $event)" />
          </app-form-field>
          <app-form-field name="ruleCited" label="Rule cited" [wide]="true">
            <input class="field" appFieldControl maxlength="300" autocomplete="off" [value]="draft().ruleCited" (input)="set('ruleCited', $event)" />
          </app-form-field>
          <app-form-field name="description" label="What you saw" help="The owner sees this." [wide]="true">
            <textarea class="field" appFieldControl rows="5" maxlength="2000" [value]="draft().description" (input)="set('description', $event)"></textarea>
          </app-form-field>
          <app-photo-input [max]="10" note="The owner sees them." (photosChange)="photos = $event" (workingChange)="preparing.set($event)" />
        </div>
      </app-edit-form>
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .rv__crumbs { list-style: none; display: flex; flex-wrap: wrap; gap: 6px; color: var(--ink-soft); }
  `],
})
export class RecordViolationComponent {
  readonly ctx = libraryContext();
  private router = inject(Router);
  private homes = inject(HomesService);
  private violations = inject(ViolationsService);
  private toasts = inject(ToastService);

  readonly categories = ['Maintenance', 'Landscape', 'Architectural', 'Parking', 'Noise', 'Other'];
  readonly homesProblem = "The homes couldn't be loaded. Type again to try again.";
  readonly draft = signal(BLANK);
  readonly home = signal<Home | null>(null);
  readonly noEmail = computed(() => !!this.home() && !this.home()!.ownerEmail);
  private readonly found = signal<Home[]>([]);
  readonly homesFailed = signal(false);
  /** The chosen home stays an option, whatever was searched after it. */
  readonly options = computed<PickerOption[]>(() => {
    const chosen = this.home();
    const homes = chosen && !this.found().some(h => h.homeId === chosen.homeId) ? [chosen, ...this.found()] : this.found();
    return homes.map(h => ({ id: h.homeId, label: h.address, detail: h.ownerName, keywords: h.ownerName }));
  });

  readonly saving = signal(false);
  readonly preparing = signal(false);
  readonly denied = signal(false);
  readonly errors = signal<FormError[]>([]);
  readonly refusal = signal('');
  photos: readonly File[] = [];
  private readonly id = crypto.randomUUID();
  private seq = 0;
  private gone = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => { this.gone = true; });
    effect(() => {
      const community = this.ctx.communityId();
      untracked(() => {
        if (!community) { void this.router.navigate(['/app/board/communities']); return; }
        this.home.set(null);
        void this.find('');
      });
    });
  }

  errorFor(field: string): string | null {
    return this.errors().find(e => e.field === field)?.message ?? null;
  }

  async find(search: string): Promise<void> {
    const seq = ++this.seq;
    try {
      const page = await this.homes.list(this.ctx.communityId()!, { search, filter: 'current' });
      if (seq !== this.seq) return;
      this.found.set(page.items);
      this.homesFailed.set(false);
    } catch (err) {
      if (seq !== this.seq) return;
      if (refusalCodeOf(err) === 'FORBIDDEN') this.denied.set(true); else this.homesFailed.set(true);
    }
  }

  choose(id: string | null): void {
    this.home.set(this.found().find(h => h.homeId === id) ?? null);
  }

  set(field: keyof typeof BLANK, event: Event): void {
    this.draft.update(d => ({ ...d, [field]: (event.target as HTMLInputElement).value }));
  }

  async save(): Promise<void> {
    const community = this.ctx.communityId();
    if (!community || this.saving()) return;
    if (this.preparing()) { this.errors.set([{ field: 'photos', message: 'Wait until the photos are ready, then try again.' }]); return; }
    this.saving.set(true);
    this.errors.set([]);
    this.refusal.set('');
    try {
      const saved = await this.violations.record(community, { id: this.id, homeId: this.home()?.homeId ?? '', ...this.draft() }, this.photos);
      this.toasts.show(`“${saved.title}” is recorded. ${emailOutcome(saved)}`);
      if (!this.gone) void this.router.navigate([LIST, saved.id]);
    } catch (err) {
      const code = refusalCodeOf(err);
      const errors = (err as { error?: { errors?: FormError[] } | null } | null)?.error?.errors ?? [];
      if (code === 'FORBIDDEN') this.denied.set(true);
      else if (code === 'VALIDATION_ERROR' && errors.length) this.errors.set(errors);
      else this.refusal.set(code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : (code && serverMessageOf(err)) || SAVE_FAILED_MESSAGE);
    } finally {
      this.saving.set(false);
    }
  }

  leave(): void {
    void this.router.navigate([LIST]);
  }
}
