import { Component, ElementRef, EventEmitter, Input, Output, ViewChild } from '@angular/core';
import { RouterLink } from '@angular/router';

export type StateKind = 'loading' | 'error' | 'empty' | 'no-match' | 'denied';

/**
 * 037 FR-005: what an area shows instead of its data. `noun` is what is listed ("homes"), or the one
 * thing being shown ("this home"). Projected content is the next step for an empty area, such as an
 * "Add a home" button. The denied state never says what was asked for.
 */
@Component({
  selector: 'app-state-panel',
  standalone: true,
  imports: [RouterLink],
  template: `
    <!-- Stays while the kind changes, so the focus has somewhere to be when "Try again" goes away. -->
    <div tabindex="-1" class="state-panel__area" #area>
    @switch (kind) {
      @case ('loading') {
        <div class="state-panel" role="status">
          <span class="sr-only">Loading {{ noun }}…</span>
          <div class="state-panel__rows" aria-hidden="true">
            <span class="skeleton skeleton--mid"></span><span class="skeleton"></span><span class="skeleton"></span><span class="skeleton skeleton--short"></span>
          </div>
        </div>
      }
      @case ('error') {
        <div class="state-panel state-panel--error" role="alert">
          <p class="state-panel__title">{{ heading || "Couldn't load " + noun + '.' }}</p>
          <p class="state-panel__detail">{{ detail || 'Check your connection and try again.' }}</p>
          <div class="state-panel__actions"><button type="button" class="btn" (click)="tryAgain()">Try again</button></div>
        </div>
      }
      @case ('no-match') {
        <div class="state-panel" role="status">
          <p class="state-panel__title">{{ heading || 'No ' + noun + ' match your search and filters.' }}</p>
          @if (detail) { <p class="state-panel__detail">{{ detail }}</p> }
          <div class="state-panel__actions"><button type="button" class="btn" (click)="clear.emit()">Clear search and filters</button></div>
        </div>
      }
      @case ('denied') {
        <div class="state-panel" role="alert">
          <p class="state-panel__title">You don't have access to this.</p>
          <p class="state-panel__detail">If you think you should, ask the person who manages your community.</p>
          <div class="state-panel__actions"><a class="btn" routerLink="/app">Go to my start page</a></div>
        </div>
      }
      @default {
        <div class="state-panel">
          <p class="state-panel__title">{{ heading || 'There are no ' + noun + ' yet.' }}</p>
          @if (detail) { <p class="state-panel__detail">{{ detail }}</p> }
          <div class="state-panel__actions"><ng-content /></div>
        </div>
      }
    }
    </div>
  `,
})
export class StatePanelComponent {
  @Input({ required: true }) kind!: StateKind;
  @Input({ required: true }) noun = '';
  /** Replaces the standard sentence, except for `loading` and `denied`. */
  @Input() heading = '';
  @Input() detail = '';
  /** "Try again". */
  @Output() readonly retry = new EventEmitter<void>();
  /** "Clear search and filters". */
  @Output() readonly clear = new EventEmitter<void>();

  @ViewChild('area', { static: true }) private area!: ElementRef<HTMLElement>;

  tryAgain(): void {
    this.area.nativeElement.focus();
    this.retry.emit();
  }
}
