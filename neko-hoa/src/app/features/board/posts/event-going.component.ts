import { Component, effect, inject, input, signal, untracked } from '@angular/core';
import { GoingPerson, PostsService } from '../../../core/services/posts.service';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { refusalCodeOf } from '../../../shared/refusal-messages';

/** 040 US4-AS2: who is coming to an event, 25 at a time. */
@Component({
  selector: 'app-event-going',
  standalone: true,
  imports: [StatePanelComponent],
  template: `
    <section class="card" aria-labelledby="going-title">
      <h2 class="section-title" id="going-title">Who is coming</h2>
      @if (state() !== 'ready') {
        <app-state-panel [kind]="state() === 'denied' ? 'denied' : state() === 'error' ? 'error' : 'loading'" noun="who is coming" (retry)="load()" />
      } @else if (!people().length) {
        <app-state-panel kind="empty" noun="answers" heading="Nobody has answered “Going” yet." detail="Residents answer on the calendar." />
      } @else {
        <p>{{ total() }} going</p>
        <table class="data-table">
          <thead><tr><th scope="col">Name</th><th scope="col">Home</th></tr></thead>
          <tbody>@for (p of people(); track $index) { <tr><td>{{ p.name }}</td><td>{{ p.address }}</td></tr> }</tbody>
        </table>
        @if (people().length < total()) { <button type="button" class="btn" [disabled]="busy()" (click)="more()">Show more</button> }
        @if (failed()) { <p class="field-error" role="alert">Couldn't load more. Try again.</p> }
      }
    </section>
  `,
  styles: ['.card { display: grid; gap: 10px; } .btn { justify-self: start; } td { overflow-wrap: anywhere; }'],
})
export class EventGoingComponent {
  private posts = inject(PostsService);
  readonly communityId = input.required<string>();
  readonly eventId = input.required<string>();

  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly people = signal<GoingPerson[]>([]);
  readonly total = signal(0);
  readonly busy = signal(false);
  readonly failed = signal(false);

  constructor() {
    effect(() => {
      this.communityId();
      this.eventId();
      untracked(() => void this.load());
    });
  }

  async load(): Promise<void> {
    this.state.set('loading');
    this.people.set([]);
    try {
      await this.fetch();
      this.state.set('ready');
    } catch (err) {
      this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }

  async more(): Promise<void> {
    this.busy.set(true);
    this.failed.set(false);
    try { await this.fetch(); } catch { this.failed.set(true); } finally { this.busy.set(false); }
  }

  private async fetch(): Promise<void> {
    const page = await this.posts.going(this.communityId(), this.eventId(), this.people().length);
    this.people.update(before => [...before, ...page.items]);
    this.total.set(page.total);
  }
}
