import { AfterViewChecked, Component, ElementRef, EventEmitter, Input, OnDestroy, Output, QueryList, ViewChildren } from '@angular/core';
import { MetricDescriptor } from '../../../core/services/board.service';

/**
 * 025 FR-033, FR-034: what the numbers mean, from the same descriptors that draw them. Render it with `@if` while it
 * is open. It lies over the right side of the page (all of a phone), opens at the number that was asked about and
 * moves the focus there, closes on Esc or its button, and returns the focus to the button that opened it.
 */
@Component({
  selector: 'app-glossary-panel',
  standalone: true,
  template: `
    <aside class="metric-glossary glossary" role="dialog" aria-modal="false" aria-labelledby="glossary-title" (keydown.escape)="close.emit()">
      <div class="metric-head">
        <h2 class="section-title" id="glossary-title">What the numbers mean</h2>
        <button type="button" class="btn" aria-label="Close the definitions" (click)="close.emit()">Close</button>
      </div>
      <dl>
        @for (m of descriptors; track m.id) {
          <div #entry class="metric-glossary__item" [class.metric-glossary__item--target]="m.id === target"
               [attr.data-glossary-id]="m.id" tabindex="-1">
            <dt>{{ m.label }}</dt>
            <dd>{{ m.definitionText }}</dd>
          </div>
        }
      </dl>
    </aside>
  `,
  styles: [`
    .glossary {
      position: fixed; inset: 0 0 0 auto; z-index: 900; width: min(380px, 100vw); overflow-y: auto;
      border-left: 1.5px solid var(--ink); box-shadow: -6px 0 24px color-mix(in srgb, var(--ink) 18%, transparent);
    }
    .section-title { margin: 0; }
    @media (max-width: 767.98px) { .glossary { width: 100vw; border-left: 0; } }
  `],
})
export class GlossaryPanelComponent implements AfterViewChecked, OnDestroy {
  @Input({ required: true }) descriptors: MetricDescriptor[] = [];
  @Input({ required: true }) target: string | null = null;
  @Output() readonly close = new EventEmitter<void>();

  @ViewChildren('entry') private entries!: QueryList<ElementRef<HTMLElement>>;
  private opener = document.activeElement instanceof HTMLElement ? document.activeElement : null;
  private focused: string | null = null;

  ngAfterViewChecked(): void {
    if (!this.target || this.target === this.focused) return;
    const entry = this.entries.find(e => e.nativeElement.dataset['glossaryId'] === this.target)?.nativeElement;
    if (!entry) return;
    // Asked about another number while the panel was open: that button gets the focus back.
    if (this.focused && document.activeElement instanceof HTMLElement) this.opener = document.activeElement;
    this.focused = this.target;
    entry.scrollIntoView({ block: 'nearest' });
    entry.focus();
  }

  ngOnDestroy(): void {
    if (this.opener?.isConnected) this.opener.focus();
  }
}
