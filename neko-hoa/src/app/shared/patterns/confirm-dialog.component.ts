import { Component, ElementRef, EventEmitter, Input, OnChanges, Output, SimpleChanges, ViewChild } from '@angular/core';
import { DialogComponent } from '../dialog.component';
import { FieldControlDirective, FormFieldComponent } from './form.component';

/**
 * 037 FR-005: confirms one change to one named thing (030 conventions §7.4). Render it with `@if`
 * while it is open. `confirmed` carries the reason, which is empty unless `reasonLabel` asks for one.
 * Project extra fields if the change needs them.
 */
@Component({
  selector: 'app-confirm-dialog',
  standalone: true,
  imports: [DialogComponent, FormFieldComponent, FieldControlDirective],
  template: `
    <app-dialog [heading]="heading" [fallbackFocus]="fallbackFocus" (dismiss)="cancel()">
      @if (refusal) { <div class="alert alert--error dlg-refusal" role="alert" tabindex="-1"><span>{{ refusal }}</span></div> }
      @if (happens.length) {
        <div class="dlg-section"><h3>What happens</h3><ul>@for (line of happens; track line) { <li>{{ line }}</li> }</ul></div>
      }
      @if (unchanged.length) {
        <div class="dlg-section"><h3>What doesn't change</h3><ul>@for (line of unchanged; track line) { <li>{{ line }}</li> }</ul></div>
      }
      @if (note.length) {
        <div class="dlg-section"><h3>Good to know</h3><ul>@for (line of note; track line) { <li>{{ line }}</li> }</ul></div>
      }
      <div class="dlg-form">
        @if (!closed) { <ng-content /> }
        @if (reasonLabel && !closed) {
          <app-form-field name="reason" [label]="reasonLabel" [help]="reasonHelp" [error]="missing ? 'Enter a reason.' : ''">
            <textarea class="field" rows="3" maxlength="500" appFieldControl #reason (input)="missing = false"></textarea>
          </app-form-field>
        }
      </div>
      <div class="dlg-actions">
        @if (closed) {
          <button type="button" class="btn" (click)="dismissed.emit()">Close</button>
        } @else {
          <button type="button" class="btn" [class.btn--primary]="!danger" [class.btn--danger]="danger"
                  [attr.aria-disabled]="busy ? 'true' : null" (click)="confirm()">{{ busy ? busyLabel : confirmLabel }}</button>
          <button type="button" class="btn" [disabled]="busy" (click)="cancel()">Cancel</button>
        }
      </div>
    </app-dialog>
  `,
})
export class ConfirmDialogComponent implements OnChanges {
  /** A question that names the thing: "Retire 16 Lantern Way?" */
  @Input({ required: true }) heading = '';
  /** The verb and the object: "Retire home". */
  @Input({ required: true }) confirmLabel = '';
  @Input() busyLabel = 'Saving…';
  @Input() happens: readonly string[] = [];
  @Input() unchanged: readonly string[] = [];
  /** "Good to know": a warning that is neither an effect nor something that stays. */
  @Input() note: readonly string[] = [];
  @Input() danger = false;
  @Input() busy = false;
  @Input() refusal = '';
  /** False when nothing in the dialog can fix the refusal: "Close" is then the only button. */
  @Input() canRetry = false;
  /** Asks for a reason, and doesn't confirm without one. */
  @Input() reasonLabel = '';
  @Input() reasonHelp = '';
  @Input() fallbackFocus: HTMLElement | null = null;
  @Output() readonly confirmed = new EventEmitter<string>();
  @Output() readonly dismissed = new EventEmitter<void>();

  @ViewChild('reason') private reason?: ElementRef<HTMLTextAreaElement>;
  @ViewChild(DialogComponent) private dialog?: DialogComponent;
  missing = false;

  /** The refusal may replace the focused button, so it takes the focus. */
  ngOnChanges(changes: SimpleChanges): void {
    const answered = changes['refusal'] || (changes['busy'] && !this.busy);
    if (answered && this.refusal && !this.busy) this.dialog?.focus('.dlg-refusal');
  }

  get closed(): boolean {
    return !!this.refusal && !this.canRetry;
  }

  confirm(): void {
    if (this.busy) return;
    const reason = this.reason?.nativeElement.value.trim() ?? '';
    if (this.reasonLabel && !reason) {
      this.missing = true;
      this.reason?.nativeElement.focus();
      return;
    }
    this.confirmed.emit(reason);
  }

  cancel(): void {
    if (!this.busy) this.dismissed.emit();
  }
}
