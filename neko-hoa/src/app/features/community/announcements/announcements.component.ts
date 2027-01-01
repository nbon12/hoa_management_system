import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { Announcement, AnnouncementCategory, Poll } from '../../../core/models';
import { CommunityService } from '../../../core/services/community.service';
import { formatDateTimeInZone } from '../../../shared/date-format';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { refusalCodeOf } from '../../../shared/refusal-messages';

const CATEGORIES: (AnnouncementCategory | 'All')[] = ['All', 'Board', 'Maintenance', 'Events', 'Emergencies'];

const CATEGORY_COLORS: Record<AnnouncementCategory, string> = {
  Board: 'var(--lav-2)', Events: 'var(--pink-2)', Maintenance: 'var(--maintenance)', Emergencies: 'var(--warn-bg)',
};

@Component({
  selector: 'app-announcements',
  standalone: true,
  imports: [StatePanelComponent],
  template: `
    <div class="page-header"><h1 class="page-title">Community feed</h1></div>

    <div class="tab-bar" role="group" aria-label="Category">
      @for (cat of categories; track cat) {
        <button type="button" class="tab" [class.tab--active]="activeCategory() === cat" [attr.aria-pressed]="activeCategory() === cat" (click)="activeCategory.set(cat)">{{ cat }}</button>
      }
    </div>

    <div class="feed" [class.feed--poll]="poll()">
      <div class="flex-col">
        @if (state() !== 'ready') {
          <div class="card"><app-state-panel [kind]="state() === 'denied' ? 'denied' : state() === 'error' ? 'error' : 'loading'" noun="announcements" (retry)="load()" /></div>
        } @else {
          @for (a of filtered(); track a.id) {
            <article class="card" [class.card--pink]="a.pinned" [attr.aria-labelledby]="'a-' + a.id">
              <div class="feed__by">
                <div class="avatar" aria-hidden="true">{{ a.authorInitials }}</div>
                <div>
                  <div class="feed__author">{{ a.authorLabel }}</div>
                  <div class="muted">{{ time(a) }}</div>
                </div>
                <div class="feed__pills">
                  @if (a.pinned) { <span class="pill pill--warn"><span aria-hidden="true">📌 </span>pinned</span> }
                  <span class="pill" [style.background]="COLORS[a.category]">{{ a.category }}</span>
                </div>
              </div>
              <h2 class="feed__title" [id]="'a-' + a.id">{{ a.title }}</h2>
              <p class="feed__body">{{ a.body }}</p>
            </article>
          } @empty {
            <div class="card"><app-state-panel kind="empty" noun="announcements"
              [heading]="activeCategory() === 'All' ? 'Nothing has been posted yet.' : 'No announcements in this category.'" /></div>
          }
        }
      </div>

      @if (poll(); as p) {
        <div class="card card--lav">
          <div class="section-title">📊 Quick poll</div>
          <p style="font-size:13px;font-weight:500;margin-top:4px;">{{ p.question }}</p>
          <div style="display:flex;flex-direction:column;gap:6px;margin-top:8px;font-size:12px;">
            @for (opt of p.options; track opt.label) {
              <div style="position:relative;padding:8px 10px;border:1.5px solid var(--line);border-radius:8px;overflow:hidden;">
                <div style="position:absolute;inset:0;background:var(--pink);" [style.width]="opt.percent + '%'"></div>
                <div style="position:relative;display:flex;">
                  <span>{{ opt.label }}</span>
                  <span style="margin-left:auto;font-family:'Geist Mono',monospace;">{{ opt.percent }}%</span>
                </div>
              </div>
            }
          </div>
          <div class="muted" style="font-size:11px;margin-top:6px;">{{ p.totalVotes }} votes · {{ p.closesLabel }}</div>
        </div>
      }
    </div>
  `,
  styles: [`
    .feed { display: grid; grid-template-columns: minmax(0, 1fr); gap: 14px; align-items: start; }
    @media (min-width: 900px) { .feed--poll { grid-template-columns: minmax(0, 2fr) minmax(0, 1fr); } }
    .feed__by { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; font-size: 11.5px; }
    .feed__author { font-size: 13px; font-weight: 500; }
    .feed__pills { margin-left: auto; display: flex; gap: 6px; }
    .feed__title { font-size: 16px; font-weight: 600; margin-top: 8px; overflow-wrap: anywhere; }
    .feed__body { margin-top: 6px; white-space: pre-line; overflow-wrap: anywhere; }
  `],
})
export class AnnouncementsComponent implements OnInit {
  private svc = inject(CommunityService);

  readonly COLORS = CATEGORY_COLORS;
  readonly categories = CATEGORIES;
  readonly activeCategory = signal<AnnouncementCategory | 'All'>('All');
  readonly poll = signal<Poll | null>(null);
  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  private readonly all = signal<Announcement[]>([]);

  /** In the order the server sends: pinned first, then the newest. */
  readonly filtered = computed(() => {
    const cat = this.activeCategory();
    return cat === 'All' ? this.all() : this.all().filter(a => a.category === cat);
  });

  ngOnInit(): void {
    void this.load();
  }

  async load(): Promise<void> {
    this.state.set('loading');
    try {
      const [announcements, poll] = await Promise.all([this.svc.getAnnouncements(), this.svc.getPoll()]);
      this.all.set(announcements);
      this.poll.set(poll);
      this.state.set('ready');
    } catch (err) {
      this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }

  time(a: Announcement): string {
    return formatDateTimeInZone(a.publishedAt, a.timeZoneId);
  }
}
