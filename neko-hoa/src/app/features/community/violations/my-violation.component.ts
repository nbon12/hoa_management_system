import { Component, ElementRef, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ViolationDetail, ViolationsService } from '../../../core/services/violations.service';
import { formatPlainDate } from '../../../shared/date-format';
import { ChoiceGroupComponent, EditFormComponent, FieldControlDirective, FormError, FormFieldComponent } from '../../../shared/patterns/form.component';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';
import { PhotoInputComponent } from '../../../shared/violations/photo-input.component';
import { ViolationPhotosComponent } from '../../../shared/violations/violation-photos.component';
import { ViolationDetailsComponent, ViolationHistoryComponent } from '../../../shared/violations/violation-record.component';

/** 041 US2: one violation at one of my homes, and my answer to it. */
@Component({
  selector: 'app-my-violation',
  standalone: true,
  imports: [RouterLink, StatePanelComponent, EditFormComponent, FormFieldComponent, FieldControlDirective, ChoiceGroupComponent, PhotoInputComponent,
    ViolationDetailsComponent, ViolationHistoryComponent, ViolationPhotosComponent],
  template: `
    <nav aria-label="Breadcrumb"><ol class="mv__crumbs">
      <li><a class="link" routerLink="/app/community/violations">Violations</a></li><li><span aria-hidden="true">› </span><span aria-current="page">{{ violation()?.title ?? 'Violation' }}</span></li>
    </ol></nav>
    <h1 class="page-title">{{ violation()?.title ?? 'Violation' }}</h1>
    @if (violation(); as v) {
      <p class="muted">{{ v.address }}.@if (v.status === 'open' && !v.overdue && v.fixBy) { Please fix this by {{ day(v.fixBy) }}. }</p>
      <div class="mv__said" tabindex="-1" #said>
        @if (unsent(); as text) {
          <div class="alert alert--error" role="alert"><span>This violation was closed while you were writing, so your reply wasn't sent. You have nothing more to do.
            @if (text !== ' ') { Copy your message if you want to keep it. }</span></div>
          @if (text !== ' ') { <blockquote class="mv__unsent">{{ text }}</blockquote> }
        }
        @if (sent()) { <div class="alert alert--success" role="status"><span>Your reply was sent to your Community Manager.</span></div> }
        @if (v.status === 'closed' && !unsent()) {
          <div class="alert alert--success" role="status"><span>This violation was closed{{ v.closedOn ? ' on ' + day(v.closedOn) : '' }}. You have nothing more to do.</span></div>
        } @else if (v.ownerSaysFixed) {
          <div class="alert alert--success" role="status"><span>You said this is fixed. Your Community Manager checks it, then closes it. If it turns out it isn't, reply again.</span></div>
        } @else if (v.overdue) {
          <div class="alert alert--error" role="status"><span>This was due by {{ day(v.fixBy!) }}. Please fix it, or reply to say when you will.</span></div>
        }
      </div>
      <app-violation-details [v]="v" />
      <div class="mv__cols">
        @if (v.status === 'open') {
          <!-- A new form after each reply, with nothing left in it. -->
          @for (id of [replyId()]; track id) {
            <section class="card" aria-labelledby="mv-reply">
              <h2 class="section-title" id="mv-reply">Reply</h2>
              <app-edit-form label="Reply" submitLabel="Send reply" savingLabel="Sending…" [cancellable]="false" [saving]="saving()" [errors]="errors()" [refusal]="refusal()" (submitted)="send()">
                <div class="edit-form__grid">
                  <app-form-field name="message" label="Message" help="Your Community Manager gets an email with it. Board members can read it too." [wide]="true">
                    <textarea class="field" rows="4" maxlength="2000" appFieldControl (input)="message = $any($event.target).value"></textarea>
                  </app-form-field>
                  <app-photo-input [max]="5" (photosChange)="photos = $event" (workingChange)="preparing.set($event)" />
                  <app-choice-group name="fixed" label="Is it fixed?" [wide]="true">
                    <label class="dlg-radio"><input type="radio" name="fixed" checked (change)="fixed = false" /><span>Not yet</span></label>
                    <label class="dlg-radio"><input type="radio" name="fixed" (change)="fixed = true" />
                      <span>Yes, it is fixed<br /><span class="muted">Your Community Manager checks, then closes it.</span></span></label>
                  </app-choice-group>
                </div>
              </app-edit-form>
            </section>
          }
        }
        <app-violation-history [v]="v" />
        <app-violation-photos [photos]="v.photos" [timeZoneId]="v.timeZoneId" [load]="photo" />
      </div>
    } @else {
      <app-state-panel [kind]="state() === 'denied' ? 'denied' : state() === 'error' ? 'error' : 'loading'" noun="this violation" (retry)="load()" />
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .mv__crumbs { list-style: none; display: flex; flex-wrap: wrap; gap: 6px; color: var(--ink-soft); }
    .mv__said { display: grid; gap: 10px; } .mv__said:empty { display: none; }
    .mv__unsent { margin: 0; padding-left: 10px; border-left: 3px solid var(--lav-2); white-space: pre-line; overflow-wrap: anywhere; }
    .mv__cols { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(280px, 100%), 1fr)); gap: 14px; align-items: start; }
  `],
})
export class MyViolationComponent {
  private violations = inject(ViolationsService);
  private route = inject(ActivatedRoute);
  private params = toSignal(this.route.paramMap, { initialValue: this.route.snapshot.paramMap });
  readonly id = computed(() => this.params().get('violationId')!);
  readonly day = formatPlainDate;

  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly violation = signal<ViolationDetail | null>(null);
  readonly photo = (photoId: string) => this.violations.myPhoto(this.id(), photoId);

  message = '';
  photos: readonly File[] = [];
  fixed = false;
  readonly replyId = signal(crypto.randomUUID() as string);
  readonly saving = signal(false);
  readonly preparing = signal(false);
  readonly errors = signal<FormError[]>([]);
  readonly refusal = signal('');
  readonly sent = signal(false);
  /** What was being written when the violation was closed. A space when there was only a photo. */
  readonly unsent = signal('');
  private readonly said = viewChild<ElementRef<HTMLElement>>('said');
  private seq = 0;

  constructor() {
    effect(() => {
      this.id();
      untracked(() => {
        this.violation.set(null);
        this.sent.set(false);
        this.unsent.set('');
        this.newForm();
        void this.load();
      });
    });
  }

  async load(): Promise<void> {
    const seq = ++this.seq;
    this.state.set('loading');
    try {
      const v = await this.violations.getMine(this.id());
      if (seq !== this.seq) return;
      this.violation.set(v);
      this.state.set('ready');
    } catch (err) {
      if (seq !== this.seq) return;
      this.violation.set(null);
      this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }

  async send(): Promise<void> {
    if (this.saving()) return;
    this.sent.set(false);
    this.refusal.set('');
    if (this.preparing()) { this.errors.set([{ field: 'photos', message: 'Wait until the photos are ready, then try again.' }]); return; }
    if (!this.message.trim() && !this.photos.length) { this.errors.set([{ field: 'message', message: 'Write a message or add a photo.' }]); return; }
    const id = this.id();
    this.errors.set([]);
    this.saving.set(true);
    try {
      const after = await this.violations.reply(id, { id: this.replyId(), message: this.message, fixed: this.fixed }, this.photos);
      if (id !== this.id()) return;
      this.violation.set(after);
      this.sent.set(true);
      this.newForm();
      this.focusSaid();   // The button that had the focus is gone.
    } catch (err) {
      if (id === this.id()) await this.refuse(err);
    } finally {
      this.saving.set(false);
    }
  }

  private async refuse(err: unknown): Promise<void> {
    const code = refusalCodeOf(err);
    const errors = (err as { error?: { errors?: FormError[] } | null } | null)?.error?.errors ?? [];
    if (code === 'VIOLATION_CLOSED') {
      this.unsent.set(this.message.trim() || ' ');
      await this.load();
      this.focusSaid();
    } else if (code === 'FORBIDDEN') { this.violation.set(null); this.state.set('denied'); }
    else if (code === 'VALIDATION_ERROR' && errors.length) this.errors.set(errors);
    else this.refusal.set(code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : (code && serverMessageOf(err)) || SAVE_FAILED_MESSAGE);
  }

  private newForm(): void {
    this.replyId.set(crypto.randomUUID());
    [this.message, this.photos, this.fixed] = ['', [], false];
  }

  private focusSaid(): void {
    setTimeout(() => this.said()?.nativeElement.focus());
  }
}
