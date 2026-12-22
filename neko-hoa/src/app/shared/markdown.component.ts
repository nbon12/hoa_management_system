import { Component, computed, input, output } from '@angular/core';
import { Citation, citationOf, renderMarkdown } from './markdown';

/** Rendered Markdown (033 page text, 035 chat answers). See markdown.ts; styles are `.md` in styles.scss. */
@Component({
  selector: 'app-markdown',
  standalone: true,
  template: `<div class="md" [innerHTML]="html()" (click)="clicked($event)"></div>`,
})
export class MarkdownComponent {
  readonly text = input.required<string>();
  /** Turn `[D12 p.3]` into links that emit `cite`. */
  readonly citations = input(false);
  readonly cite = output<Citation>();
  readonly html = computed(() => renderMarkdown(this.text(), { citations: this.citations() }));

  clicked(event: Event): void {
    const citation = citationOf(event);
    if (!citation) return;
    event.preventDefault();
    this.cite.emit(citation);
  }
}
