import { Component, computed, inject, input, output, signal } from '@angular/core';
import { CalendarEvent } from '../../../core/models';
import { CommunityService } from '../../../core/services/community.service';
import { formatDayAndTimeInZone } from '../../../shared/date-format';
import { refusalCodeOf } from '../../../shared/refusal-messages';

/** 040: one event as residents read and answer it, in the month and in the timeline. */
@Component({
  selector: 'app-event-item',
  standalone: true,
  template: `
    <h3 class="ei__title">{{ event().title }} <span class="pill">{{ event().category }}</span></h3>
    <p>{{ when() }}@if (event().location) { · {{ event().location }} }</p>
    @if (event().description) { <p class="muted ei__details">{{ event().description }}</p> }
    @if (asks()) {
      <p class="muted" role="status">{{ count() }}</p>
      <p class="ei__ask">Are you going?</p>
      <div class="ei__answers" role="group" [attr.aria-label]="'Are you going to ' + event().title + '?'">
        @for (a of ANSWERS; track a.label) {
          <button type="button" class="btn" [class.btn--primary]="event().attending === a.value" [attr.aria-pressed]="event().attending === a.value"
                  [attr.aria-disabled]="busy() ? 'true' : null" (click)="answer(a.value)">
            @if (event().attending === a.value) { <span aria-hidden="true">✓ </span> }{{ a.label }}<span class="sr-only"> to {{ event().title }}</span>
          </button>
        }
      </div>
      @if (event().attending !== null) { <p class="muted">You can change your answer until the event starts.</p> }
    }
    @if (problem()) { <div class="alert alert--error" role="alert"><span>{{ problem() }}</span></div> }
  `,
  styles: [`
    :host { display: grid; gap: 6px; padding: 12px 0; }
    .ei__title { font-size: 15px; overflow-wrap: anywhere; }
    .ei__details { white-space: pre-line; overflow-wrap: anywhere; }
    .ei__ask { font-weight: 600; }
    .ei__answers { display: flex; flex-wrap: wrap; gap: 8px; }
    .ei__answers .btn { min-height: 44px; }
  `],
})
export class EventItemComponent {
  private community = inject(CommunityService);

  readonly event = input.required<CalendarEvent>();
  /** The event with the answer that was saved, or without its question when it takes none any more. */
  readonly changed = output<CalendarEvent>();

  readonly ANSWERS = [{ label: 'Going', value: true }, { label: 'Not going', value: false }] as const;
  readonly when = computed(() => formatDayAndTimeInZone(this.event().startsAt, this.event().timeZoneId));
  readonly asks = computed(() => this.event().rsvpEnabled && new Date(this.event().startsAt) > new Date());
  readonly count = computed(() => {
    const { going, attending } = this.event();
    if (attending) return going > 1 ? `${going} going, and you are one of them` : 'You are the first one going';
    return (going ? `${going} going` : 'Nobody is going yet') + (attending === false ? ". You said you're not going." : '');
  });
  readonly busy = signal(false);
  readonly problem = signal('');

  async answer(attending: boolean): Promise<void> {
    const event = this.event();
    if (this.busy() || event.attending === attending) return;
    this.busy.set(true);
    this.problem.set('');
    try {
      await this.community.answerEvent(event.id, attending);
      this.changed.emit({ ...event, attending, going: event.going + (attending ? 1 : event.attending ? -1 : 0) });
    } catch (err) {
      const code = refusalCodeOf(err);
      if (code === 'RSVP_CLOSED' || code === 'NOT_FOUND') {
        this.problem.set(code === 'NOT_FOUND' ? `${event.title} isn't on the calendar any more. Nothing was saved.`
          : `${event.title} no longer takes answers. Nothing was saved.`);
        this.changed.emit({ ...event, rsvpEnabled: false });
      } else this.problem.set(`Your answer for ${event.title} wasn't saved. Choose Going or Not going again.`);
    } finally {
      this.busy.set(false);
    }
  }
}
