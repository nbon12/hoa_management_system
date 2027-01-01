import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CalendarEvent, EventCategory } from '../../../core/models';
import { CommunityService } from '../../../core/services/community.service';
import { dayInZone, zoneLabel } from '../../../shared/date-format';
import { refusalCodeOf } from '../../../shared/refusal-messages';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { EventItemComponent } from './event-item.component';

const EVENT_COLORS: Record<EventCategory, string> = {
  Board:       'var(--lav-2)',
  Amenity:     'var(--pink-2)',
  Social:      'var(--social)',
  Maintenance: 'var(--maintenance)',
};

interface Day { key: string; date: number; isToday: boolean; otherMonth: boolean; events: CalendarEvent[] }

const pad = (n: number) => String(n).padStart(2, '0');

/**
 * The resident's calendar. Every day and hour is the community's (040 FR-008), so an evening event is on the same
 * day for a resident who is travelling. The timeline lists everything that is still to come (040 US2-AS5).
 */
@Component({
  selector: 'app-calendar',
  standalone: true,
  imports: [EventItemComponent, StatePanelComponent],
  template: `
    <div class="page-header">
      <h1 class="page-title">Community calendar</h1>
      <div class="page-header__actions" role="group" aria-label="View">
        @for (v of views; track v.key) {
          <button type="button" class="btn" [class.btn--violet]="view() === v.key" [attr.aria-pressed]="view() === v.key" (click)="view.set(v.key)">
            @if (view() === v.key) { <span aria-hidden="true">✓ </span> }{{ v.label }}
          </button>
        }
      </div>
    </div>

    @if (state() !== 'ready') {
      <div class="card"><app-state-panel [kind]="state() === 'denied' ? 'denied' : state() === 'error' ? 'error' : 'loading'" noun="the calendar" (retry)="load()" /></div>
    } @else {
      @if (zone()) { <p class="muted">Times are {{ zone() }}.</p> }
      <div class="cal__filters" role="group" aria-label="Show these categories">
        @for (cat of categories; track cat) {
          <button type="button" class="btn" [attr.aria-pressed]="activeCategories().has(cat)" [style.background]="activeCategories().has(cat) ? EVENT_COLORS[cat] : null"
                  (click)="toggleCategory(cat)"><span aria-hidden="true">{{ activeCategories().has(cat) ? '✓' : '○' }}</span> {{ cat }}</button>
        }
      </div>

      @if (view() === 'month') {
        <section class="card cal__month" aria-labelledby="cal-month">
          <div class="cal__head">
            <button type="button" class="btn" aria-label="Previous month" (click)="prevMonth()">‹</button>
            <h2 class="section-title" id="cal-month" aria-live="polite">{{ monthLabel() }}</h2>
            <button type="button" class="btn" aria-label="Next month" (click)="nextMonth()">›</button>
          </div>
          <!-- The same events are listed below in full, so the grid is a picture of the month. -->
          <div aria-hidden="true">
            <div class="cal__grid cal__grid--names">@for (d of dayHeaders; track d) { <div>{{ d }}</div> }</div>
            <div class="cal__grid">
              @for (day of calendarDays(); track day.key) {
                <div class="cal__day" [class.cal__day--today]="day.isToday" [class.cal__day--other]="day.otherMonth">
                  <div>{{ day.date }}</div>
                  @for (ev of day.events; track ev.id) { <div class="cal__event" [style.background]="EVENT_COLORS[ev.category]">{{ ev.title }}</div> }
                </div>
              }
            </div>
          </div>
        </section>
        <section class="card" aria-labelledby="cal-list">
          <h2 class="section-title" id="cal-list">In {{ monthLabel() }}</h2>
          @if (monthEvents().length) {
            <ul class="cal__list">@for (ev of monthEvents(); track ev.id) { <li><app-event-item [event]="ev" (changed)="replace($event)" /></li> }</ul>
          } @else { <p class="muted">No events this month.</p> }
        </section>
      } @else {
        @for (month of timeline(); track month.key) {
          <section class="card" [attr.aria-labelledby]="'cal-' + month.key">
            <h2 class="section-title" [id]="'cal-' + month.key">{{ month.label }}</h2>
            <ul class="cal__list">@for (ev of month.events; track ev.id) { <li><app-event-item [event]="ev" (changed)="replace($event)" /></li> }</ul>
          </section>
        } @empty {
          <div class="card"><app-state-panel kind="empty" noun="events" heading="No events are coming up." detail="Events your community adds show here." /></div>
        }
      }
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .cal__filters { display: flex; flex-wrap: wrap; gap: 8px; }
    .cal__head { display: flex; align-items: center; gap: 10px; margin-bottom: 10px; }
    .cal__head .section-title { margin: 0; min-width: 130px; text-align: center; }
    .cal__month { container-type: inline-size; }
    .cal__grid { display: grid; grid-template-columns: repeat(7, minmax(0, 1fr)); gap: 4px; }
    .cal__grid--names { font-size: 11px; color: var(--ink-soft); text-align: center; padding-bottom: 6px; }
    .cal__day { min-height: 58px; padding: 5px; border: 1.5px solid var(--line-soft); border-radius: 8px; font-size: 11px; display: flex; flex-direction: column; gap: 3px; }
    .cal__day--today { border-color: var(--ink); background: var(--pink); font-weight: 700; }
    .cal__day--other { color: var(--ink-soft); background: var(--line-soft); }
    .cal__event { border-radius: 6px; padding: 2px 5px; font-size: 10px; font-weight: 400; color: var(--ink); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .cal__list { list-style: none; padding: 0; }
    .cal__list li + li { border-top: 1.5px dashed var(--line); }
    /* Too narrow for titles: a coloured bar says that something is on. */
    @container (max-width: 560px) { .cal__day { min-height: 44px; } .cal__event { height: 7px; padding: 0; font-size: 0; } }
  `],
})
export class CalendarComponent implements OnInit {
  private svc = inject(CommunityService);

  readonly EVENT_COLORS = EVENT_COLORS;
  readonly categories: EventCategory[] = ['Board', 'Amenity', 'Social', 'Maintenance'];
  readonly dayHeaders = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
  readonly views = [{ key: 'month', label: 'Month' }, { key: 'timeline', label: 'Timeline' }] as const;

  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  readonly view = signal<'month' | 'timeline'>('month');
  readonly currentYear = signal(new Date().getFullYear());
  readonly currentMonth = signal(new Date().getMonth());
  readonly activeCategories = signal<ReadonlySet<EventCategory>>(new Set(this.categories));
  private readonly events = signal<CalendarEvent[]>([]);

  private readonly visible = computed(() => this.events().filter(e => this.activeCategories().has(e.category)));
  private readonly timeZoneId = computed(() => this.events()[0]?.timeZoneId ?? null);
  readonly zone = computed(() => { const id = this.timeZoneId(); return id ? zoneLabel(id) : ''; });

  /** An answer changes one event, and nothing has to load again. */
  replace(event: CalendarEvent): void {
    this.events.update(all => all.map(e => (e.id === event.id ? event : e)));
  }

  ngOnInit(): void {
    void this.load();
  }

  async load(): Promise<void> {
    this.state.set('loading');
    try {
      this.events.set(await this.svc.getCalendarEvents());
      const today = this.today();
      this.currentYear.set(Number(today.slice(0, 4)));
      this.currentMonth.set(Number(today.slice(5, 7)) - 1);
      this.state.set('ready');
    } catch (err) {
      this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }

  /** Today in the community. Without events there is no zone to know, and nothing that depends on it. */
  private today(): string {
    return dayInZone(new Date().toISOString(), this.timeZoneId() ?? Intl.DateTimeFormat().resolvedOptions().timeZone);
  }

  private label(year: number, month: number): string {
    return new Date(Date.UTC(year, month, 1)).toLocaleString('en-US', { month: 'long', year: 'numeric', timeZone: 'UTC' });
  }

  readonly monthLabel = computed(() => this.label(this.currentYear(), this.currentMonth()));

  prevMonth(): void { this.move(-1); }
  nextMonth(): void { this.move(1); }
  private move(by: number): void {
    const to = new Date(Date.UTC(this.currentYear(), this.currentMonth() + by, 1));
    this.currentYear.set(to.getUTCFullYear());
    this.currentMonth.set(to.getUTCMonth());
  }

  toggleCategory(cat: EventCategory): void {
    const next = new Set(this.activeCategories());
    if (!next.delete(cat)) next.add(cat);
    this.activeCategories.set(next);
  }

  readonly monthEvents = computed(() => {
    const month = `${this.currentYear()}-${pad(this.currentMonth() + 1)}`;
    return this.visible().filter(e => e.date.startsWith(month));
  });

  /** Six weeks, from the Sunday on or before the 1st. */
  readonly calendarDays = computed<Day[]>(() => {
    const [year, month] = [this.currentYear(), this.currentMonth()];
    const today = this.today();
    const before = new Date(Date.UTC(year, month, 1)).getUTCDay();
    return Array.from({ length: 42 }, (_, i) => {
      const day = new Date(Date.UTC(year, month, 1 - before + i));
      const key = day.toISOString().slice(0, 10);
      const otherMonth = day.getUTCMonth() !== month;
      return { key, date: day.getUTCDate(), isToday: key === today, otherMonth, events: otherMonth ? [] : this.visible().filter(e => e.date === key) };
    });
  });

  /** Everything from today on, by the month it is in. The server sends events in order of time. */
  readonly timeline = computed(() => {
    const today = this.today();
    const months: { key: string; label: string; events: CalendarEvent[] }[] = [];
    for (const event of this.visible().filter(e => e.date >= today)) {
      const key = event.date.slice(0, 7);
      if (months.at(-1)?.key !== key) months.push({ key, label: this.label(Number(key.slice(0, 4)), Number(key.slice(5)) - 1), events: [] });
      months.at(-1)!.events.push(event);
    }
    return months;
  });
}
