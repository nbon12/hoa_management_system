import { Component, EventEmitter, Input, OnChanges, Output, computed, inject, signal } from '@angular/core';
import { BoardService, MetricDescriptor, MetricSurface } from '../../../core/services/board.service';
import { StatePanelComponent } from '../../../shared/patterns/state-panel.component';
import { refusalCodeOf } from '../../../shared/refusal-messages';
import { MetricTableComponent } from './metric-table.component';
import { MetricTilesComponent } from './metric-tiles.component';

/** A question about one number, with the descriptors its section shows (025 FR-034: one source for both). */
export interface MetricQuestion {
  id: string;
  rows: MetricDescriptor[];
}

/** One section of numbers in a card. It loads by itself, so that one that fails leaves the others alone (044 US2-AS7). */
@Component({
  selector: 'app-metrics-section',
  standalone: true,
  imports: [MetricTableComponent, MetricTilesComponent, StatePanelComponent],
  template: `
    <section class="card metric-section" [attr.aria-labelledby]="'metrics-' + surface">
      <h2 class="section-title" [id]="'metrics-' + surface">{{ heading }}</h2>
      @if (state() !== 'ready') {
        <app-state-panel [kind]="$any(state())" [noun]="noun" (retry)="load()" />
      } @else if (rows().length === 0) {
        <app-state-panel kind="empty" [noun]="noun" />
      } @else if (surface === 'CommunityHomeHero') {
        @if (quiet()) { <p class="metric-quiet">Nothing is waiting.</p> }
        <app-metric-tiles [rows]="rows()" (help)="ask($event)" />
      } @else {
        <app-metric-table [rows]="rows()" (help)="ask($event)" />
      }
    </section>
  `,
  styles: ['.section-title, .metric-quiet { margin: 0 0 10px; }'],
})
export class MetricsSectionComponent implements OnChanges {
  private board = inject(BoardService);

  @Input({ required: true }) communityId = '';
  @Input({ required: true }) surface!: MetricSurface;
  @Input({ required: true }) heading = '';
  /** What is being loaded, in words: "Loading community numbers…". */
  @Input({ required: true }) noun = '';
  @Output() readonly help = new EventEmitter<MetricQuestion>();

  readonly rows = signal<MetricDescriptor[]>([]);
  readonly state = signal<'loading' | 'ready' | 'error' | 'denied'>('loading');
  /** Only when every number is known to be zero. */
  readonly quiet = computed(() => this.rows().every(m => m.status !== 'Unavailable' && m.value === '0'));
  private seq = 0;

  ngOnChanges(): void {
    void this.load();
  }

  async load(): Promise<void> {
    const seq = ++this.seq;
    this.state.set('loading');
    try {
      const page = await this.board.getMetrics(this.communityId, this.surface);
      if (seq !== this.seq) return;
      this.rows.set(page.items);
      this.state.set('ready');
    } catch (err) {
      if (seq === this.seq) this.state.set(refusalCodeOf(err) === 'FORBIDDEN' ? 'denied' : 'error');
    }
  }

  ask(id: string): void {
    this.help.emit({ id, rows: this.rows() });
  }
}
