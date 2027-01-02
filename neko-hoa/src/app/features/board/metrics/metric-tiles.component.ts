import { Component, EventEmitter, Input, Output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MetricDescriptor } from '../../../core/services/board.service';

/** 044 US1: numbers as tiles that lead to the records behind them. Drawn only from their descriptors. */
@Component({
  selector: 'app-metric-tiles',
  standalone: true,
  imports: [RouterLink],
  template: `
    <ul class="metric-tiles" role="list">
      @for (m of rows; track m.id) {
        <li class="metric-tile" [attr.data-metric-id]="m.id">
          <div class="metric-head">
            <span>{{ m.label }}</span>
            <button type="button" class="metric-help" [attr.aria-label]="'What does ' + m.label + ' mean?'" (click)="help.emit(m.id)">?</button>
          </div>
          <b [class.metric-none]="m.status === 'Unavailable'">{{ m.value }}</b>
          @if (m.detail) { <p class="muted">{{ m.detail }}</p> }
          @if (m.link) { <a class="link" [routerLink]="m.link.path">{{ m.link.label }}</a> }
        </li>
      }
    </ul>
  `,
})
export class MetricTilesComponent {
  @Input({ required: true }) rows: MetricDescriptor[] = [];
  /** The id of the number whose meaning was asked for (025 FR-033). */
  @Output() readonly help = new EventEmitter<string>();
}
