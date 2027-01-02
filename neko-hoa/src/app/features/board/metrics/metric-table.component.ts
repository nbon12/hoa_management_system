import { Component, EventEmitter, Input, Output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MetricDescriptor } from '../../../core/services/board.service';

/**
 * 025 FR-030, FR-032, FR-036: numbers as a table, drawn only from their descriptors. The help button is the
 * right-most column. A number that isn't available says so and why, next to the ones that are.
 */
@Component({
  selector: 'app-metric-table',
  standalone: true,
  imports: [RouterLink],
  template: `
    <table class="metric-table">
      <thead class="sr-only"><tr><th scope="col">Measure</th><th scope="col">Value</th><th scope="col">Help</th></tr></thead>
      <tbody>
        @for (m of rows; track m.id) {
          <tr [attr.data-metric-id]="m.id">
            <th scope="row">
              @if (m.link) { <a class="link" [routerLink]="m.link.path">{{ m.label }}</a> } @else { {{ m.label }} }
              @if (m.detail) { <p class="muted">{{ m.detail }}</p> }
            </th>
            <td class="metric-table__value" [class.metric-none]="m.status === 'Unavailable'">{{ m.value }}</td>
            <td class="metric-table__help">
              <button type="button" class="metric-help" [attr.aria-label]="'What does ' + m.label + ' mean?'" (click)="help.emit(m.id)">?</button>
            </td>
          </tr>
        }
      </tbody>
    </table>
  `,
})
export class MetricTableComponent {
  @Input({ required: true }) rows: MetricDescriptor[] = [];
  /** The id of the number whose meaning was asked for (025 FR-033). */
  @Output() readonly help = new EventEmitter<string>();
}
