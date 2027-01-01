import { Component, computed, input } from '@angular/core';
import { CalendarEvent } from '../../../core/models';
import { formatDayAndTimeInZone } from '../../../shared/date-format';

/** 040: one event as residents read it, in the month and in the timeline. */
@Component({
  selector: 'app-event-item',
  standalone: true,
  template: `
    <h3 class="ei__title">{{ event().title }} <span class="pill">{{ event().category }}</span></h3>
    <p>{{ when() }}@if (event().location) { · {{ event().location }} }</p>
    @if (event().description) { <p class="muted ei__details">{{ event().description }}</p> }
  `,
  styles: [`
    :host { display: grid; gap: 6px; padding: 12px 0; }
    .ei__title { font-size: 15px; overflow-wrap: anywhere; }
    .ei__details { white-space: pre-line; overflow-wrap: anywhere; }
  `],
})
export class EventItemComponent {
  readonly event = input.required<CalendarEvent>();
  readonly when = computed(() => formatDayAndTimeInZone(this.event().startsAt, this.event().timeZoneId));
}
