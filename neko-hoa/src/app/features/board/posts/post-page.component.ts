import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { PostMailService } from '../../../core/services/post-mail.service';
import { AnnouncementDetail, EventDetail, PostEmails, PostInput, PostKind, PostsService } from '../../../core/services/posts.service';
import { ToastService } from '../../../core/services/toast.service';
import { formatDateTimeInZone, zoneLabel } from '../../../shared/date-format';
import { ConfirmDialogComponent } from '../../../shared/patterns/confirm-dialog.component';
import { ChoiceGroupComponent, EditFormComponent, FieldControlDirective, FormError, FormFieldComponent } from '../../../shared/patterns/form.component';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { RATE_LIMITED_MESSAGE, SAVE_FAILED_MESSAGE, refusalCodeOf, serverMessageOf } from '../../../shared/refusal-messages';
import { libraryContext } from '../../library/library-context';
import { EventGoingComponent } from './event-going.component';
import { RemovePostDialogComponent } from './remove-post-dialog.component';

const LIST = '/app/board/posts';
const CATEGORIES: Record<PostKind, string[]> = {
  announcement: ['Board', 'Maintenance', 'Events', 'Emergencies'],
  event: ['Board', 'Amenity', 'Social', 'Maintenance'],
};

interface Draft {
  title: string; body: string; category: string; pinned: boolean;
  startsAt: string; location: string; description: string; rsvpEnabled: boolean;
  when: 'now' | 'at'; publishAt: string; emailResidents: boolean;
}
const BLANK: Draft = {
  title: '', body: '', category: 'Board', pinned: false, startsAt: '', location: '', description: '', rsvpEnabled: false, when: 'now', publishAt: '', emailResidents: false,
};

function draftOf(post: AnnouncementDetail | EventDetail): Draft {
  return { ...BLANK, ...post, when: post.status === 'scheduled' ? 'at' : 'now', publishAt: post.publishAt ?? '' };
}

function mailResult(m: PostEmails): string {
  const all = m.total === 1 ? '1 resident' : `${m.total} residents`;
  if (m.remaining) return `Emails: ${m.sent} of ${m.total} sent so far.`;
  return m.failed ? `Emailed to ${m.sent} of ${all}. ${m.failed} couldn't be delivered.` : `Emailed to ${all}.`;
}

/**
 * 040 US1, US2: write or change one announcement (`…/posts/announcements/…`) or event (`…/posts/events/…`). The
 * server holds every rule and knows the community's clock, so this page sends times as they were typed.
 */
@Component({
  selector: 'app-post-page',
  standalone: true,
  imports: [RouterLink, EditFormComponent, FormFieldComponent, FieldControlDirective, ChoiceGroupComponent, StatePanelComponent, ConfirmDialogComponent, RemovePostDialogComponent, EventGoingComponent],
  template: `
    <nav aria-label="Breadcrumb">
      <ol class="pp__crumbs">
        <li><a class="link" routerLink="/app/board/posts">Announcements and events</a></li>
        <li><span aria-hidden="true">› </span><span aria-current="page">{{ title() }}</span></li>
      </ol>
    </nav>
    <h1 class="page-title" #heading tabindex="-1">{{ title() }}</h1>
    @if (state() === 'ready') {
      @if (post(); as p) {
        <p>
          <span class="pill" [class.pill--ok]="p.status === 'published'" [class.pill--warn]="p.status === 'draft'">{{ STATUS[p.status] }}</span>
          <span class="muted"> {{ about() }}</span>
        </p>
      }
      <div [class.pp__cols]="showsGoing()">
      <div class="pp__form">
      <app-edit-form [label]="title()" [submitLabel]="published() ? 'Save changes' : draft().when === 'at' ? 'Schedule' : 'Publish'" [saving]="saving()"
                     [errors]="errors()" [refusal]="refusal()" (submitted)="submit()" (cancelled)="leave()">
        <div class="edit-form__grid">
          <app-form-field name="title" label="Title" [wide]="true">
            <input class="field" appFieldControl maxlength="150" autocomplete="off" [value]="draft().title" (input)="set('title', $event)" />
          </app-form-field>
          @if (kind === 'announcement') {
            <app-form-field name="body" label="Message" help="Up to 5,000 characters." [wide]="true">
              <textarea class="field" appFieldControl rows="6" maxlength="5000" [value]="draft().body" (input)="set('body', $event)"></textarea>
            </app-form-field>
          } @else {
            <app-form-field name="startsAt" label="Starts" [help]="zone() + '.'">
              <input class="field" type="datetime-local" appFieldControl [value]="draft().startsAt" (input)="set('startsAt', $event)" />
            </app-form-field>
          }
          <app-form-field name="category" label="Category" help="Residents can filter by it.">
            <select class="field" appFieldControl (change)="set('category', $event)">
              @for (c of categories; track c) { <option [value]="c" [selected]="c === draft().category">{{ c }}</option> }
            </select>
          </app-form-field>
          @if (kind === 'event') {
            <app-form-field name="location" label="Place" [wide]="true">
              <input class="field" appFieldControl maxlength="200" autocomplete="off" [value]="draft().location" (input)="set('location', $event)" />
            </app-form-field>
            <app-form-field name="description" label="Details" [optional]="true" [wide]="true">
              <textarea class="field" appFieldControl rows="4" maxlength="5000" [value]="draft().description" (input)="set('description', $event)"></textarea>
            </app-form-field>
          }
          @if (!published()) {
            <app-choice-group name="publish" label="When should residents see it?" [wide]="true">
              <label class="dlg-radio"><input type="radio" name="when" [checked]="draft().when === 'now'" (change)="change({ when: 'now' })" /><span>Now</span></label>
              <label class="dlg-radio"><input type="radio" name="when" [checked]="draft().when === 'at'" (change)="change({ when: 'at' })" />
                <span>At a date and time<br /><span class="muted">Until then, residents can't see it.</span></span></label>
            </app-choice-group>
            @if (draft().when === 'at') {
              <app-form-field name="publishAt" label="Residents see it from" [help]="zone() + '.'">
                <input class="field" type="datetime-local" appFieldControl [value]="draft().publishAt" (input)="set('publishAt', $event)" />
              </app-form-field>
            }
          }
          <app-choice-group name="options" label="Options" [wide]="true">
            @if (kind === 'announcement') {
              <label class="dlg-radio"><input type="checkbox" [checked]="draft().pinned" (change)="change({ pinned: !draft().pinned })" />
                <span>Pin it to the top<br /><span class="muted">It stays first until you unpin it, and shows on the dashboard.</span></span></label>
            } @else {
              <label class="dlg-radio"><input type="checkbox" [checked]="draft().rsvpEnabled" (change)="change({ rsvpEnabled: !draft().rsvpEnabled })" />
                <span>Ask residents if they're coming<br /><span class="muted">{{ askHelp() }}</span></span></label>
            }
            @if (!published()) {
              <label class="dlg-radio"><input type="checkbox" [checked]="draft().emailResidents" (change)="change({ emailResidents: !draft().emailResidents })" />
                <span>Also email it to residents<br /><span class="muted">{{ emailHelp() }}</span></span></label>
            }
          </app-choice-group>
        </div>
        @if (!published()) { <button form-actions type="button" class="btn" (click)="save('draft')">Save as draft</button> }
      </app-edit-form>
      @if (conflict()) {
        <div class="pp__after">
          <a class="link" [href]="here" target="_blank" rel="noopener">See their version in a new tab</a>
          <button type="button" class="btn" (click)="load()">Discard my changes and reload</button>
        </div>
      }
      @if (post()) {
        <div class="pp__after">
          @if (published()) { <p class="muted">Residents see your changes at once.@if (post()?.emailedCount) { They aren't emailed again. }</p> }
          @if (told()) { <p class="muted">{{ goers() }} an email if you change the time or place.</p> }
          <button type="button" class="btn btn--danger" [disabled]="saving()" (click)="removing.set(true)">Remove {{ kind }}</button>
        </div>
      }
      </div>
      @if (showsGoing()) { <app-event-going [communityId]="ctx.communityId()!" [eventId]="post()!.id" /> }
      </div>
    } @else {
      <app-state-panel [kind]="state() === 'denied' ? 'denied' : state() === 'error' ? 'error' : 'loading'" [noun]="'this ' + kind" (retry)="load()" />
    }
    @if (confirming(); as publish) {
      <app-confirm-dialog [heading]="(publish === 'at' ? 'Schedule' : 'Publish') + ' “' + draft().title + '”?'" [confirmLabel]="publish === 'at' ? 'Schedule with email' : 'Publish and email'"
                          [happens]="happens()" [note]="noRecall" (confirmed)="confirming.set(null); save(publish)" (dismissed)="confirming.set(null)" />
    }
    @if (moving()) {
      <app-confirm-dialog [heading]="'Change “' + post()!.title + '”?'" confirmLabel="Save and email them" [happens]="['The calendar shows the new time and place.', goers() + ' an email with them.']"
                          [unchanged]="['They stay on the list until they change their answer.']" (confirmed)="moving.set(false); save('now')" (dismissed)="moving.set(false)" />
    }
    @if (removing() && post(); as p) {
      <app-remove-post-dialog [communityId]="ctx.communityId()!" [post]="{ id: p.id, kind, title: p.title, status: p.status, going: event()?.going ?? null, startsAt: event()?.eventDate ?? null }" [fallbackFocus]="heading"
                              (removed)="leave()" (dismissed)="removing.set(false)" />
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .pp__crumbs { list-style: none; display: flex; flex-wrap: wrap; gap: 6px; color: var(--ink-soft); }
    .pp__form { display: flex; flex-direction: column; gap: 14px; }
    .pp__cols { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(320px, 100%), 1fr)); gap: 14px; align-items: start; }
    .pp__after { display: flex; flex-direction: column; align-items: flex-start; gap: 10px; }
  `],
})
export class PostPageComponent {
  readonly ctx = libraryContext();
  private router = inject(Router);
  private posts = inject(PostsService);
  private toasts = inject(ToastService);
  private mail = inject(PostMailService);

  readonly STATUS = { draft: 'Draft', scheduled: 'Scheduled', published: 'Published' } as const;
  readonly kind: PostKind = inject(ActivatedRoute).snapshot.data['kind'];
  readonly categories = CATEGORIES[this.kind];
  /** Null when writing a new one. */
  readonly postId = computed(() => this.ctx.params().get('postId'));
  readonly here = location.href;

  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly post = signal<AnnouncementDetail | EventDetail | null>(null);
  readonly draft = signal<Draft>(BLANK);
  readonly timeZoneId = signal('UTC');
  readonly zone = computed(() => zoneLabel(this.timeZoneId()));
  readonly published = computed(() => this.post()?.status === 'published');
  readonly title = computed(() => this.post()?.title
    ?? (this.postId() ? (this.kind === 'event' ? 'Event' : 'Announcement') : this.kind === 'event' ? 'Add an event' : 'Write an announcement'));
  readonly about = computed(() => {
    const p = this.post();
    if (!p) return '';
    const at = p.publishedAt ? formatDateTimeInZone(p.publishedAt, p.timeZoneId) : '';
    const by = p.authorName ? `, by ${p.authorName}` : '';
    const mailed = p.emails?.total ? ` ${mailResult(p.emails)}` : '';
    return p.status === 'published' ? `Since ${at}${by}.${mailed}` : p.status === 'scheduled' ? `Residents see it ${at}.` : "Residents can't see it.";
  });

  readonly event = computed(() => (this.kind === 'event' ? this.post() as EventDetail | null : null));
  /** People who are going, if they are still told about a change: the event is published and hasn't started. */
  readonly told = computed(() => { const e = this.event(); return e && this.published() && new Date(e.eventDate) > new Date() ? e.going : 0; });
  readonly goers = computed(() => this.told() === 1 ? 'The person who is going gets' : `The ${this.told()} people who are going get`);
  readonly showsGoing = computed(() => { const e = this.event(); return !!e && this.published() && (e.rsvpEnabled || e.going > 0); });
  readonly askHelp = computed(() => !this.draft().rsvpEnabled && this.event()?.going
    ? `Residents can't answer any more. The answers are kept, and ${this.event()!.going === 1 ? 'the person who is going still hears' : 'the people who are going still hear'} if the event changes.`
    : 'They answer on the calendar. You see who is going.');
  /** A change that emails the people who are going is being confirmed. */
  readonly moving = signal(false);

  /** How many residents an email would go to now. */
  readonly recipients = signal(0);
  readonly people = computed(() => this.recipients() === 1 ? '1 resident' : `${this.recipients()} residents`);
  readonly emailHelp = computed(() => this.draft().when === 'at'
    ? `Goes to everyone who is a resident then, ${this.recipients()} today, within half an hour of that time.`
    : this.recipients() ? `Goes to ${this.people()}.` : 'No resident would get it yet.');
  /** What is being confirmed, because it emails people. */
  readonly noRecall = ["Emails can't be called back."];
  readonly confirming = signal<'now' | 'at' | null>(null);
  readonly happens = computed(() => this.confirming() === 'at'
    ? ['Residents see it from the time you chose.', `Everyone who is a resident then gets an email, ${this.recipients()} today.`]
    : [this.kind === 'event' ? 'Residents see it on their calendar now.' : 'Residents see it now.',
      `${this.people()} ${this.recipients() === 1 ? 'gets' : 'get'} an email with ${this.kind === 'event' ? 'the time, place and details' : 'the whole message'}.`]);

  readonly saving = signal(false);
  readonly errors = signal<FormError[]>([]);
  readonly refusal = signal('');
  readonly conflict = signal(false);
  readonly removing = signal(false);
  private newId = '';
  private seq = 0;
  /** The person went somewhere else while a save was running, so don't pull them back. */
  private gone = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => { this.gone = true; });
    effect(() => {
      this.ctx.communityId();
      this.postId();
      untracked(() => void this.load());
    });
  }

  async load(): Promise<void> {
    const [communityId, postId] = [this.ctx.communityId(), this.postId()];
    const seq = ++this.seq;
    if (!communityId) { void this.router.navigate(['/app/board/communities']); return; }
    this.state.set('loading');
    this.post.set(null);
    this.failed([], '');
    try {
      const post = postId ? await this.posts.get(communityId, this.kind, postId) : null;
      // A published post asks nothing that depends on the options.
      const options = post?.status === 'published' ? null : await this.posts.options(communityId);
      if (seq !== this.seq) return;
      this.newId = crypto.randomUUID();
      this.post.set(post);
      this.timeZoneId.set(post?.timeZoneId ?? options!.timeZoneId);
      this.recipients.set(options ? (this.kind === 'event' ? options.eventRecipients : options.announcementRecipients) : 0);
      this.draft.set(post ? draftOf(post) : BLANK);
      this.state.set('ready');
    } catch (err) {
      if (seq === this.seq) this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }

  set(field: 'title' | 'body' | 'category' | 'startsAt' | 'location' | 'description' | 'publishAt', event: Event): void {
    this.change({ [field]: (event.target as HTMLInputElement).value });
  }

  change(part: Partial<Draft>): void {
    this.draft.update(d => ({ ...d, ...part }));
  }

  /** Publishing or scheduling with the email asks first (037: confirm what emails people). */
  submit(): void {
    if (this.saving()) return;
    const { when, emailResidents, startsAt, location } = this.draft();
    const event = this.event();
    if (this.told() && event && (startsAt !== event.startsAt || location.trim() !== event.location)) this.moving.set(true);
    else if (!this.published() && emailResidents && this.recipients()) this.confirming.set(when); else void this.save(when);
  }

  async save(publish: 'draft' | 'now' | 'at'): Promise<void> {
    const communityId = this.ctx.communityId();
    if (!communityId || this.saving()) return;
    const before = this.post();
    this.saving.set(true);
    this.failed([], '');
    try {
      const input = this.input(publish);
      const after = before ? await this.posts.save(communityId, this.kind, before.id, input) : await this.posts.add(communityId, this.kind, input);
      // The list shows how the emails are going, and says that the post is published.
      if (before?.status !== 'published' && after.emailedCount) void this.mail.send(communityId, after);
      else this.toasts.show(this.result(before, after));
      if ('notified' in after && after.notified) void this.mail.sendQuietly(communityId, after.id);
      if (!this.gone) this.leave();
    } catch (err) {
      this.refuse(err);
    } finally {
      this.saving.set(false);
    }
  }

  leave(): void {
    void this.router.navigate([LIST]);
  }

  private input(publish: 'draft' | 'now' | 'at'): PostInput {
    const d = this.draft();
    const post = this.post();
    return {
      ...(post ? { version: post.version } : { id: this.newId }),
      title: d.title, category: d.category, publish, publishAt: publish === 'at' ? d.publishAt : null, timeZoneId: this.timeZoneId(), emailResidents: d.emailResidents,
      ...(this.kind === 'announcement' ? { body: d.body, pinned: d.pinned }
        : { startsAt: d.startsAt, location: d.location, description: d.description, rsvpEnabled: d.rsvpEnabled }),
    };
  }

  /** The server's answer decides the words: a scheduled post may have come out while the form was open. */
  private result(before: { status: string } | null, after: AnnouncementDetail | EventDetail): string {
    const name = `“${after.title}”`;
    if (after.status === 'draft') return `${name} is saved as a draft. Residents can't see it.`;
    if (after.status === 'scheduled') return `${name} is scheduled. Residents see it ${formatDateTimeInZone(after.publishedAt!, after.timeZoneId)}.`;
    const notified = 'notified' in after && after.notified ? ` ${after.notified === 1 ? '1 person is' : `${after.notified} people are`} being emailed.` : '';
    return before?.status === 'published' ? `Your changes to ${name} are saved.${notified}` : `${name} is published.`;
  }

  private failed(errors: FormError[], refusal: string, conflict = false): void {
    this.errors.set(errors);
    this.refusal.set(refusal);
    this.conflict.set(conflict);
  }

  private refuse(err: unknown): void {
    const code = refusalCodeOf(err);
    const errors = (err as { error?: { errors?: FormError[] } | null } | null)?.error?.errors ?? [];
    if (code === 'FORBIDDEN') this.state.set('denied');
    else if (code === 'VALIDATION_ERROR' && errors.length) this.failed(errors.map(e => ({ field: e.field, message: e.message })), '');
    else if (code === 'POST_CHANGED') {
      if (this.post()) this.failed([], `Someone else changed this ${this.kind} while you were editing. Your changes aren't saved.`, true);
      else this.failed([], `An earlier copy of this ${this.kind} was already saved. Open it from Announcements and events to change it.`);
    } else this.failed([], code === 'RATE_LIMITED' ? RATE_LIMITED_MESSAGE : (code && serverMessageOf(err)) || SAVE_FAILED_MESSAGE);
  }
}
