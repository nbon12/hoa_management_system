import { Component, ElementRef, OnDestroy, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { ChatEvent, ChatState, ChatTurn, DocumentChatService } from '../../core/services/document-chat.service';
import { LibraryService } from '../../core/services/library.service';
import { ToastService } from '../../core/services/toast.service';
import { MarkdownComponent } from '../../shared/markdown.component';
import { Citation } from '../../shared/markdown';
import { openInTab } from '../../shared/open-in-tab';
import { refusalCodeOf, serverMessageOf } from '../../shared/refusal-messages';
import { askContext } from './ask-context';

const EXAMPLES = ['Who repairs the roof, me or the association?', 'What do I need approval for before changing the outside of my home?', 'What are the pool hours and guest rules?'];

/** 035: ask a question about the association's documents and check the page it came from. */
@Component({
  selector: 'app-ask-page',
  standalone: true,
  imports: [DatePipe, MarkdownComponent, RouterLink],
  template: `
    <div class="page-header">
      <h1 class="page-title">Ask your <span class="hand">documents</span></h1>
      @if (turns().length) {
        <div class="page-header__actions"><button type="button" class="btn" (click)="startOver()">New conversation</button></div>
      }
    </div>

    @if (!ctx.communityId()) {
      <div class="card"><p class="muted">No active community selected.</p></div>
    } @else if (refused()) {
      <div class="card" role="alert"><p>{{ refused() }}</p></div>
    } @else if (loadError()) {
      <div class="card" role="alert"><p>Couldn't open this page.</p><button type="button" class="btn ask__gap" (click)="load(ctx.communityId()!)">Try again</button></div>
    } @else if (!state()) {
      <p class="sr-only" role="status">Loading…</p>
      <div class="card" aria-hidden="true"><span class="skeleton skeleton--title"></span><span class="skeleton"></span></div>
    } @else if (state()!.blocked === 'OwnersNotIncluded') {
      <div class="card">
        <p>Your board hasn't opened this to owners. If you use an AI assistant, you can connect it and ask there.</p>
        <p class="ask__gap"><a class="btn btn--primary" [routerLink]="ctx.connectLink()">Connect your AI</a></p>
      </div>
    } @else if (state()!.blocked === 'Unavailable') {
      <div class="card">
        <p>Asking questions isn't available right now.</p>
        <p class="ask__gap ask__row">@if (ctx.documentsLink(); as link) { <a class="btn" [routerLink]="link">Search the documents</a> } <a class="btn" [routerLink]="ctx.connectLink()">Connect your AI</a></p>
      </div>
    } @else {
      <p class="muted">Answers come from the documents you can read, with the page to check.</p>

      @if (!turns().length && !asking()) {
        <ul class="ask__examples" aria-label="Example questions">
          @for (e of examples; track e) { <li><button type="button" class="btn" [disabled]="!!limited()" (click)="ask(e)">{{ e }}</button></li> }
        </ul>
      }

      <div role="log" aria-label="Conversation" class="ask__log" [attr.aria-busy]="!!asking()">
        @if (shortened()) { <p class="muted">This conversation is long, so the AI no longer sees its beginning.</p> }
        @for (t of turns(); track $index) {
          <p class="ask__q"><span class="sr-only">You asked: </span>{{ t.question }}</p>
          <div class="ask__a">
            <app-markdown [text]="t.answer" [citations]="true" (cite)="open($event)" />
            <button type="button" class="btn btn--ghost" (click)="copy(t.answer)">Copy</button>
          </div>
        }
        @if (asking(); as q) {
          <p class="ask__q" #pending><span class="sr-only">You asked: </span>{{ q }}</p>
          @if (partial()) { <div class="ask__a"><app-markdown [text]="partial()" [citations]="true" (cite)="open($event)" /></div> }
        }
      </div>
      <p class="muted ask__status" role="status">{{ asking() && !partial() ? doing() : '' }}</p>

      <form class="ask__box" (submit)="$event.preventDefault(); ask(box.value)">
        @if (limited()) { <p class="alert alert--error" role="alert">{{ limited() }} You can ask again {{ state()!.resetsAt | date:'MMM d, h:mm a' }}.</p> }
        @else if (problem()) { <p class="alert alert--error" role="alert">{{ problem() }}</p> }
        <div class="ask__row">
          <label class="sr-only" for="ask-q">Your question</label>
          <textarea id="ask-q" #box class="field" rows="1" maxlength="2000" placeholder="Ask about rules, repairs, budgets…" (input)="grow(box)" (keydown.enter)="entered($event, box.value)"></textarea>
          @if (asking()) { <button type="button" class="btn" (click)="stop()">Stop</button> }
          @else { <button type="submit" class="btn btn--primary" [disabled]="!!limited()">Send</button> }
        </div>
        <p class="ask__note">Answers can be wrong and aren't legal advice. Check the page it cites.
          @if (state()!.leftToday > 0 && state()!.leftToday <= 5) { <b>{{ state()!.leftToday }} {{ state()!.leftToday === 1 ? 'question' : 'questions' }} left today.</b> }</p>
      </form>
    }

    @if (state()?.canManage) {
      <section class="card card--dashed" aria-label="Who can ask">
        <label class="ask__owners"><input type="checkbox" #owners [checked]="state()!.ownersCanAsk" [disabled]="saving()" (change)="letOwnersAsk(owners)"> <b>Owners can ask too</b></label>
        <p class="muted">They get answers only from documents set to Owner. Their questions count toward the month.</p>
        <p class="ask__gap">{{ state()!.usedThisMonth }} of {{ state()!.monthlyLimit }} questions used this month</p>
      </section>
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; max-width: 780px; }
    .ask__gap { margin-top: 10px; }
    .ask__row { display: flex; flex-wrap: wrap; gap: 8px; align-items: flex-end; }
    .btn { min-height: 44px; }
    a.btn { color: var(--ink); text-decoration: none; }
    .ask__examples { list-style: none; display: flex; flex-direction: column; align-items: flex-start; gap: 8px; }
    .ask__examples .btn { text-align: left; white-space: normal; }
    .ask__log { display: flex; flex-direction: column; gap: 14px; }
    .ask__q { align-self: flex-end; max-width: 85%; padding: 10px 14px; border-radius: 16px 16px 4px 16px; background: var(--lav); font-size: 14px; white-space: pre-wrap; overflow-wrap: anywhere; scroll-margin-top: 12px; }
    .ask__a { min-width: 0; }
    .ask__a .btn { min-height: 32px; margin-top: 4px; }
    /* -22px: the page's own bottom padding, where text would show under the box. */
    .ask__box { position: sticky; bottom: -22px; z-index: 1; background: var(--paper); padding: 10px 0 14px; border-top: 1px dashed var(--line); }
    .ask__box .ask__row { flex-wrap: nowrap; }
    .ask__box textarea { font-size: 16px; line-height: 22px; min-height: 44px; max-height: 154px; resize: none; }
    .ask__box .alert { margin-bottom: 8px; }
    .ask__note { font-size: 11px; color: var(--ink-soft); margin-top: 6px; }
    .ask__owners { display: inline-flex; align-items: center; gap: 8px; min-height: 32px; cursor: pointer; }
  `],
})
export class AskPageComponent implements OnDestroy {
  private chat = inject(DocumentChatService);
  private library = inject(LibraryService);
  private toast = inject(ToastService);
  readonly ctx = askContext();
  readonly examples = EXAMPLES;

  readonly state = signal<ChatState | null>(null);
  readonly loadError = signal(false);
  /** Why the community can't be asked about at all, such as being archived. Trying again wouldn't help. */
  readonly refused = signal<string | null>(null);
  readonly turns = signal<ChatTurn[]>([]);
  /** The question being answered. */
  readonly asking = signal<string | null>(null);
  readonly partial = signal('');
  readonly doing = signal('');
  readonly problem = signal<string | null>(null);
  readonly shortened = signal(false);
  readonly saving = signal(false);
  private readonly box = viewChild<ElementRef<HTMLTextAreaElement>>('box');
  private readonly pending = viewChild<ElementRef<HTMLElement>>('pending');
  private running: Subscription | null = null;

  constructor() {
    // A conversation belongs to one community, so another one starts afresh.
    effect(() => {
      const id = this.ctx.communityId();
      untracked(() => {
        this.startOver();
        this.state.set(null);
        if (id) void this.load(id);
      });
    });
    // A page left open unblocks itself when the limit resets. Every state, new or the same, sets this again.
    effect(onCleanup => {
      const state = this.state();
      const id = untracked(() => this.ctx.communityId());
      if (!state || !id || !this.limited()) return;
      const wait = Date.parse(state.resetsAt) - Date.now() + 1000;
      // At most an hour, because a timer can't run for a month; at least a minute, in case this clock is ahead.
      const timer = setTimeout(() => void this.load(id), Math.min(Math.max(wait, 60_000), 3_600_000));
      onCleanup(() => clearTimeout(timer));
    });
  }

  ngOnDestroy(): void { this.running?.unsubscribe(); }

  async load(communityId: string): Promise<void> {
    this.loadError.set(false);
    this.refused.set(null);
    try {
      const state = await this.chat.state(communityId);
      if (this.ctx.communityId() === communityId) this.state.set({ ...state });
    } catch (e) {
      if (this.ctx.communityId() !== communityId) return;
      if (e instanceof HttpErrorResponse && e.status === 409) this.refused.set(serverMessageOf(e) ?? "This community's documents can't be asked about.");
      else if (this.state()) this.state.update(s => ({ ...s! }));
      else this.loadError.set(true);
    }
  }

  limited(): string | null {
    const blocked = this.state()?.blocked;
    return blocked === 'PersonLimit' ? "You've used your questions for today."
      : blocked === 'CommunityLimit' ? 'Your community has used its questions for this month.' : null;
  }

  entered(event: Event, value: string): void {
    const key = event as KeyboardEvent;
    if (key.shiftKey || key.isComposing) return;
    key.preventDefault();
    this.ask(value);
  }

  ask(text: string): void {
    const question = text.trim();
    const communityId = this.ctx.communityId();
    if (!question || !communityId || this.asking() || this.limited()) return;
    this.problem.set(null);
    this.partial.set('');
    this.doing.set('Thinking…');
    this.asking.set(question);
    this.fill('');
    setTimeout(() => this.pending()?.nativeElement.scrollIntoView({ block: 'start', behavior: 'smooth' }));

    let finished = false;
    this.running = this.chat.ask(communityId, question, this.turns()).subscribe({
      next: event => { finished = this.received(event, question) || finished; },
      error: e => this.failed(question, communityId, refusalCodeOf(e) === 'RATE_LIMITED' ? 'Too many questions at once. Wait a minute, then try again.'
        : serverMessageOf(e) ?? "The answer didn't come through. Try again."),
      complete: () => { if (!finished) this.failed(question, communityId, "The answer didn't come through. Try again."); },
    });
  }

  /** True once the answer is over, however it ended. */
  private received(event: ChatEvent, question: string): boolean {
    switch (event.type) {
      case 'lookup':
        this.partial.set('');
        this.doing.set(event.tool === 'search' ? `Searching for “${event.detail}”` : event.tool === 'read_document' ? `Reading ${event.detail}`
          : event.tool === 'who_is_responsible' ? `Looking up who's responsible for “${event.detail}”` : 'Looking through the documents');
        return false;
      case 'text':
        this.partial.update(t => t + event.text);
        return false;
      case 'done': {
        const answer = this.partial().trim() + (event.cutShort ? '\n\n*This answer was cut short. Ask for the rest.*' : '');
        this.turns.update(t => [...t, { question, answer }]);
        this.shortened.set(event.historyShortened);
        this.state.update(s => s && { ...s, leftToday: event.leftToday, blocked: event.leftToday > 0 ? s.blocked : 'PersonLimit',
          usedThisMonth: s.usedThisMonth === null ? null : s.usedThisMonth + 1 });
        this.asking.set(null);
        // The server says when the limit resets.
        if (event.leftToday === 0) void this.load(this.ctx.communityId()!);
        return true;
      }
      case 'problem':
        this.failed(question, this.ctx.communityId()!, event.message);
        return true;
    }
  }

  /** The question goes back in the box, unless something else has been typed there. */
  private failed(question: string, communityId: string, message: string): void {
    this.asking.set(null);
    this.problem.set(message);
    if (!this.box()?.nativeElement.value) this.fill(question);
    // Whether it counted, and when a limit resets, is the server's to say.
    void this.load(communityId);
  }

  stop(): void {
    const question = this.asking();
    this.running?.unsubscribe();
    this.asking.set(null);
    if (question && !this.box()?.nativeElement.value) this.fill(question);
    this.box()?.nativeElement.focus();
    void this.load(this.ctx.communityId()!);
  }

  startOver(): void {
    this.running?.unsubscribe();
    this.asking.set(null);
    this.turns.set([]);
    this.problem.set(null);
    this.shortened.set(false);
    this.box()?.nativeElement.focus();
  }

  async open(citation: Citation): Promise<void> {
    try {
      await openInTab(() => this.library.link(citation.reference, citation.page));
    } catch (e) {
      this.toast.show(refusalCodeOf(e) === 'DOCUMENT_NOT_FOUND'
        ? `There is no ${citation.reference} that you can open. Don't rely on that part of the answer.` : "Couldn't open that page. Try again.");
    }
  }

  async copy(answer: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(answer);
      this.toast.show('Answer copied.');
    } catch {
      this.toast.show("Couldn't copy it. Select the text instead.");
    }
  }

  async letOwnersAsk(box: HTMLInputElement): Promise<void> {
    const enabled = box.checked;
    const communityId = this.ctx.communityId()!;
    this.saving.set(true);
    try {
      const saved = await this.chat.letOwnersAsk(communityId, enabled);
      if (this.ctx.communityId() === communityId) this.state.set(saved);
      this.toast.show(enabled ? 'Owners can ask now.' : 'Owners can no longer ask.');
    } catch {
      if (this.ctx.communityId() === communityId) box.checked = !enabled;
      this.toast.show("Couldn't save that. Try again.");
    } finally {
      this.saving.set(false);
    }
  }

  grow(box: HTMLTextAreaElement): void {
    box.style.height = 'auto';
    box.style.height = `${box.scrollHeight + 3}px`;
  }

  private fill(text: string): void {
    const box = this.box()?.nativeElement;
    if (!box) return;
    box.value = text;
    this.grow(box);
  }
}
