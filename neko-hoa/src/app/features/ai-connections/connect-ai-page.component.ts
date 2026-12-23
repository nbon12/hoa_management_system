import { Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { AiConnection, AiConnections, AiConnectionService } from '../../core/services/ai-connection.service';
import { ToastService } from '../../core/services/toast.service';
import { DialogComponent } from '../../shared/dialog.component';
import { ASSISTANTS, EXAMPLES, Step } from './assistants';

/** 034 US3, US4: how to connect an AI app to the portal's documents, and the apps connected so far. */
@Component({
  selector: 'app-connect-ai-page',
  standalone: true,
  imports: [DialogComponent],
  template: `
    <h1 class="page-title">Connect your <span class="hand">AI</span></h1>
    <p class="cai__lead">Already use an AI assistant? Connect it, and ask about your association's documents in your own words. Its answers name the document and page.</p>

    @if (error()) {
      <div class="card" role="alert"><p>{{ error() }}</p><button type="button" class="btn cai__gap" (click)="load()">Try again</button></div>
    } @else if (!data()) {
      <p class="sr-only" role="status">Loading…</p>
      <div class="card" aria-hidden="true"><span class="skeleton skeleton--title"></span><span class="skeleton"></span><span class="skeleton skeleton--mid"></span></div>
    } @else if (!data()!.enabled) {
      <div class="card"><p>Connecting an AI isn't available right now. You can still search inside the documents here.</p></div>
    } @else {
      <ul class="card card--lav cai__facts">
        <li><span aria-hidden="true">✓</span> It reads the documents you can already see here.</li>
        <li><span aria-hidden="true">✕</span> It can't change anything, and it can't see payments or your neighbors' information.</li>
        <li><span aria-hidden="true">✓</span> You can disconnect it on this page at any time.</li>
      </ul>

      <section class="card" aria-labelledby="cai-steps">
        <h2 class="section-title" id="cai-steps">Which assistant do you use?</h2>
        <div class="cai__choice" role="radiogroup" aria-labelledby="cai-steps">
          @for (a of assistants; track a.key) {
            <label class="cai__pill" [class.cai__pill--on]="a.key === assistant().key">
              <input type="radio" name="assistant" [value]="a.key" [checked]="a.key === assistant().key" (change)="choose(a.key)">{{ a.label }}</label>
          }
        </div>
        <ol class="cai__steps">
          @for (step of assistant().steps; track step) {
            <li>
              <p>@for (part of step.text.split('**'); track $index) {<span [class.cai__label]="$odd">{{ part }}</span>}</p>
              @if (step.link; as l) { <a class="btn" [href]="l.href" target="_blank" rel="noopener">{{ l.label }} <span aria-hidden="true">↗</span><span class="sr-only">(opens a new tab)</span></a> }
              @if (step.copy) {
                <div class="cai__copy">
                  <code class="mono" #value>{{ valueOf(step) }}</code>
                  <button type="button" class="btn btn--primary" (click)="copy(valueOf(step), value)">{{ copied() ? 'Copied' : step.copy === 'command' ? 'Copy command' : 'Copy address' }}</button>
                </div>
              }
            </li>
          }
        </ol>
        <p role="status" [class.sr-only]="copied()">{{ announcement() }}</p>
        @if (assistant().note; as note) { <p class="muted">{{ note }}</p> }
      </section>

      <section class="card" aria-labelledby="cai-try">
        <h2 class="section-title" id="cai-try">Then try asking</h2>
        <ul class="cai__examples">@for (e of examples; track e) { <li>“{{ e }}”</li> }</ul>
      </section>
    }

    @if (data(); as d) {
      @if (d.enabled || d.items.length) {
        <section class="card" aria-labelledby="cai-list">
          <h2 class="section-title" id="cai-list" tabindex="-1" #listTitle>Connected apps</h2>
          @if (d.items.length) {
            <ul class="cai__list">
              @for (c of d.items; track c.id) {
                <li>
                  <div>
                    <b>{{ c.name }}</b> <span class="muted">{{ c.host ?? 'An app on your computer' }}</span>
                    <p class="muted">Connected {{ date(c.connectedAt) }} · {{ c.lastUsedAt ? 'Last used ' + date(c.lastUsedAt) : 'Not used yet' }}</p>
                  </div>
                  <button type="button" class="btn" [attr.aria-label]="'Disconnect ' + c.name" (click)="ask(c)">Disconnect</button>
                </li>
              }
            </ul>
          } @else { <p class="muted">Nothing is connected yet.</p> }
        </section>
      }
    }
    <p class="muted">Answers come from the assistant you connect. They can be wrong, and they aren't legal advice. Check the page it cites before you rely on one.</p>

    @if (ending(); as c) {
      <app-dialog [heading]="'Disconnect ' + c.name + '?'" [fallbackFocus]="listTitle()?.nativeElement ?? null" (dismiss)="ending.set(null)">
        <p>It stops reading your documents at once. What it already answered stays in that app. You can connect it again later.</p>
        @if (endError()) { <p class="alert alert--error dlg-refusal" role="alert">{{ endError() }}</p> }
        <div class="dlg-actions">
          <button type="button" class="btn btn--danger" [disabled]="busy()" (click)="disconnect(c)">Disconnect</button>
          <button type="button" class="btn" (click)="ending.set(null)">Cancel</button>
        </div>
      </app-dialog>
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; max-width: 760px; }
    .cai__lead { font-size: 14px; max-width: 62ch; }
    .cai__gap { margin-top: 10px; }
    ul, ol { list-style: none; }
    .cai__facts { display: flex; flex-direction: column; gap: 6px; }
    .cai__facts li { display: flex; gap: 8px; }
    .cai__facts span { font-weight: 700; }
    .cai__label { font-weight: 600; }
    .cai__choice { display: flex; flex-wrap: wrap; gap: 8px; }
    .cai__pill { display: inline-flex; align-items: center; gap: 7px; min-height: 44px; padding: 0 16px; border-radius: 999px; border: 1.5px solid var(--line); cursor: pointer; }
    .cai__pill--on { background: var(--lav-2); border-color: var(--ink); font-weight: 600; }
    .cai__pill:focus-within { outline: 2px solid var(--violet); outline-offset: 2px; }
    .cai__pill input { accent-color: var(--ink); }
    .cai__steps { counter-reset: step; margin: 16px 0 10px; display: flex; flex-direction: column; gap: 14px; }
    .cai__steps li { counter-increment: step; position: relative; padding-left: 36px; min-height: 26px; }
    .cai__steps li::before { content: counter(step); position: absolute; left: 0; top: -3px; width: 26px; height: 26px; border-radius: 50%; display: grid; place-items: center; background: var(--pink-2); border: 1.5px solid var(--ink); font-weight: 600; }
    .cai__steps a.btn { margin-top: 8px; color: var(--ink); text-decoration: none; }
    .cai__copy { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; margin-top: 8px; }
    .cai__copy code { flex: 1 1 280px; padding: 11px 12px; border: 1.5px dashed var(--ink-soft); border-radius: 10px; background: var(--paper); overflow-wrap: anywhere; user-select: all; }
    .btn { min-height: 44px; }
    .cai__examples { display: flex; flex-direction: column; gap: 6px; font-size: 14px; }
    .cai__list li { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; justify-content: space-between; padding: 10px 0; border-top: 1px dashed var(--line); }
  `],
})
export class ConnectAiPageComponent {
  private connections = inject(AiConnectionService);
  private toast = inject(ToastService);

  readonly assistants = ASSISTANTS;
  readonly examples = EXAMPLES;
  readonly data = signal<AiConnections | null>(null);
  readonly error = signal('');
  readonly chosen = signal(ASSISTANTS[0].key);
  readonly assistant = computed(() => ASSISTANTS.find(a => a.key === this.chosen())!);
  readonly copied = signal(false);
  readonly announcement = signal('');
  readonly ending = signal<AiConnection | null>(null);
  readonly endError = signal('');
  readonly busy = signal(false);
  readonly listTitle = viewChild<ElementRef<HTMLElement>>('listTitle');

  constructor() {
    void this.load();
  }

  async load(): Promise<void> {
    this.error.set('');
    try {
      this.data.set(await this.connections.list());
    } catch {
      this.error.set("Couldn't load this page. Check your connection and try again.");
    }
  }

  choose(key: string): void {
    this.chosen.set(key);
    this.resetCopy();
  }

  valueOf(step: Step): string {
    const address = this.data()?.serverUrl ?? '';
    return step.copy === 'command' ? `claude mcp add --transport http nekohoa ${address}` : address;
  }

  async copy(text: string, element: HTMLElement): Promise<void> {
    this.resetCopy();
    try {
      await navigator.clipboard.writeText(text);
      this.copied.set(true);
      this.announcement.set('Copied.');
    } catch {
      // The browser refused: select it, so one keystroke copies it.
      getSelection()?.selectAllChildren(element);
      this.announcement.set("Your browser didn't allow copying. The text is selected, so you can copy it from there.");
    }
  }

  private resetCopy(): void {
    this.copied.set(false);
    this.announcement.set('');
  }

  ask(connection: AiConnection): void {
    this.endError.set('');
    this.ending.set(connection);
  }

  async disconnect(connection: AiConnection): Promise<void> {
    this.busy.set(true);
    try {
      await this.connections.disconnect(connection.id);
    } catch (e) {
      // 404: it already ended, for example in another tab.
      if ((e as { status?: number }).status !== 404) {
        this.endError.set("Couldn't disconnect it. Try again.");
        return;
      }
    } finally {
      this.busy.set(false);
    }
    this.data.update(d => d && { ...d, items: d.items.filter(c => c.id !== connection.id), total: d.total - 1 });
    this.ending.set(null);
    this.toast.show(`${connection.name} is disconnected.`);
  }

  date(iso: string): string {
    return new Date(iso).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' });
  }
}
