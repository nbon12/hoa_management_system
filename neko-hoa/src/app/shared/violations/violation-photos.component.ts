import { Component, computed, effect, input, signal, untracked } from '@angular/core';
import { ViolationPhoto } from '../../core/services/violations.service';
import { dayInZone, formatPlainDate } from '../date-format';
import { DialogComponent } from '../dialog.component';

/** 041: the photos of a violation. Each loads by itself through `load`, so one that fails doesn't hide the others. */
@Component({
  selector: 'app-violation-photos',
  standalone: true,
  imports: [DialogComponent],
  template: `
    <section class="card" aria-labelledby="violation-photos">
      <h2 class="section-title" id="violation-photos" #heading tabindex="-1">Photos</h2>
      @if (!photos().length) { <p class="muted">No photos were added.</p> }
      <ul class="vph">
        @for (p of shown(); track p.id) {
          <li>
            @if (p.src) {
              <button type="button" class="vph__open" (click)="opened.set(p.id)"><img [src]="p.src" alt="" /><span class="link">{{ p.name }}</span></button>
            } @else if (p.failed) {
              <div class="ph vph__box">This photo couldn't be loaded</div>
              <button type="button" class="btn" [attr.aria-label]="'Try again: ' + p.name" (click)="fetch(p.id)">Try again</button>
              <span class="muted">{{ p.name }}</span>
            } @else { <div class="vph__box skeleton" role="status"><span class="sr-only">Loading {{ p.name }}…</span></div> }
          </li>
        }
      </ul>
    </section>
    @if (big(); as p) {
      <app-dialog [heading]="p.name" [fallbackFocus]="heading" (dismiss)="opened.set(null)">
        <img class="vph__big" [src]="p.src" [alt]="p.name" />
        <div class="dlg-actions"><button type="button" class="btn" (click)="opened.set(null)">Close</button></div>
      </app-dialog>
    }
  `,
  styles: [`
    .vph { list-style: none; display: grid; gap: 12px; grid-template-columns: repeat(auto-fill, minmax(130px, 1fr)); }
    .vph li { display: grid; gap: 6px; align-content: start; }
    .vph__open { display: grid; gap: 4px; padding: 0; border: 0; background: none; color: inherit; font: inherit; text-align: left; cursor: pointer; }
    .vph__open img { width: 100%; height: 120px; object-fit: cover; border-radius: 10px; border: 1.5px solid var(--line); }
    .vph__box { height: 120px; width: 100%; }
    .vph__big { display: block; max-width: 100%; max-height: 70vh; margin: 10px auto; }
  `],
})
export class ViolationPhotosComponent {
  readonly photos = input.required<readonly ViolationPhoto[]>();
  readonly timeZoneId = input.required<string>();
  /** Gets one photo as a `data:` address. */
  readonly load = input.required<(photoId: string) => Promise<string>>();

  /** By photo: its address, or null if it couldn't be loaded. Nothing while it loads. */
  private readonly loaded = signal<Readonly<Record<string, string | null>>>({});
  private readonly asked = new Set<string>();
  readonly opened = signal<string | null>(null);
  readonly shown = computed(() => this.photos().map((p, i) => ({
    id: p.id, name: `Photo ${i + 1}, from ${p.addedBy}, ${formatPlainDate(dayInZone(p.at, this.timeZoneId()))}`,
    src: this.loaded()[p.id] ?? null, failed: this.loaded()[p.id] === null,
  })));
  readonly big = computed(() => this.shown().find(p => p.id === this.opened() && p.src));

  constructor() {
    effect(() => {
      const ids = this.photos().map(p => p.id);
      untracked(() => { for (const id of ids) if (!this.asked.has(id)) void this.fetch(id); });
    });
  }

  async fetch(id: string): Promise<void> {
    this.asked.add(id);
    this.loaded.update(({ [id]: _, ...rest }) => rest);
    let src: string | null = null;
    try { src = await this.load()(id); } catch { /* shown as "couldn't be loaded" */ }
    this.loaded.update(all => ({ ...all, [id]: src }));
  }
}
