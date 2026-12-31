import {
  Component, Directive, ElementRef, EventEmitter, HostBinding, Input, OnChanges, OnInit, Output, SimpleChanges, ViewChild, inject,
} from '@angular/core';

/** One problem in the form. `field` is the `name` of its `app-form-field`. */
export interface FormError {
  field: string;
  message: string;
}

let nextId = 1;

/**
 * 037 FR-005: a label, a control, its help text and its error, tied together. Mark the control with
 * `appFieldControl`:
 * `<app-form-field name="street" label="Street address"><input class="field" appFieldControl /></app-form-field>`.
 * Inside `app-edit-form` the error comes from the form's `errors`.
 */
@Component({
  selector: 'app-form-field',
  standalone: true,
  template: `
    <label class="form-field__label" [attr.for]="controlId">{{ label }}@if (optional) { <span class="form-field__optional"> (optional)</span> }</label>
    <ng-content />
    @if (help) { <p class="field-help" [id]="controlId + '-help'">{{ help }}</p> }
    @if (message; as m) { <p class="field-error" [id]="controlId + '-error'">{{ m }}</p> }
  `,
})
export class FormFieldComponent implements OnInit {
  @Input({ required: true }) name = '';
  @Input({ required: true }) label = '';
  @Input() optional = false;
  @Input() help = '';
  /** Only for a field outside `app-edit-form`. */
  @Input() error = '';
  /** Takes the whole row of `edit-form__grid`. */
  @Input() wide = false;

  private readonly form = inject(EditFormComponent, { optional: true });
  controlId = `field-${nextId++}`;

  @HostBinding('class') get hostClass(): string {
    return this.wide ? 'form-field edit-form__wide' : 'form-field';
  }

  ngOnInit(): void {
    if (this.form) this.controlId = this.form.controlId(this.name);
  }

  get message(): string {
    return this.error || (this.form?.errorFor(this.name) ?? '');
  }

  get describedBy(): string | null {
    return [this.help && `${this.controlId}-help`, this.message && `${this.controlId}-error`].filter(Boolean).join(' ') || null;
  }
}

/** The input, select or textarea of an `app-form-field`. */
@Directive({ selector: '[appFieldControl]', standalone: true })
export class FieldControlDirective {
  private readonly field = inject(FormFieldComponent);

  @HostBinding('id') get id(): string { return this.field.controlId; }
  @HostBinding('attr.aria-describedby') get describedBy(): string | null { return this.field.describedBy; }
  @HostBinding('attr.aria-invalid') get invalid(): string | null { return this.field.message ? 'true' : null; }
  @HostBinding('attr.aria-required') get required(): string | null { return this.field.optional ? null : 'true'; }
}

/**
 * 037 FR-005: a create or edit form. The page checks the values when `submitted` fires and passes the
 * problems back as `errors`; the summary then takes the focus and each problem links to its field. A
 * refusal from the server goes in `refusal`. Put fields in a `<div class="edit-form__grid">`.
 */
@Component({
  selector: 'app-edit-form',
  standalone: true,
  template: `
    <form class="edit-form" novalidate [attr.aria-label]="label || null" (submit)="submit($event)">
      @if (errors.length) {
        <div class="error-summary" role="alert" tabindex="-1" #summary>
          <p><b>{{ errors.length === 1 ? 'Fix 1 problem' : 'Fix ' + errors.length + ' problems' }} to continue</b></p>
          <ul>
            @for (e of errors; track e.field + e.message) {
              <li><a [attr.href]="'#' + controlId(e.field)" (click)="focusField($event, e.field)">{{ e.message }}</a></li>
            }
          </ul>
        </div>
      }
      @if (refusal) { <div class="alert alert--error" role="alert"><span>{{ refusal }}</span></div> }
      <ng-content />
      <div class="edit-form__actions">
        <button type="submit" class="btn btn--primary" [attr.aria-disabled]="saving ? 'true' : null">{{ saving ? savingLabel : submitLabel }}</button>
        <ng-content select="[form-actions]" />
        @if (cancellable) { <button type="button" class="btn btn--ghost" (click)="cancelled.emit()">Cancel</button> }
      </div>
    </form>
  `,
})
export class EditFormComponent implements OnChanges {
  /** What the button does: "Add home". */
  @Input({ required: true }) submitLabel = '';
  /** Names the form for assistive technology when the page has several. */
  @Input() label = '';
  @Input() savingLabel = 'Saving…';
  @Input() saving = false;
  @Input() errors: readonly FormError[] = [];
  @Input() refusal = '';
  @Input() cancellable = true;
  @Output() readonly submitted = new EventEmitter<void>();
  @Output() readonly cancelled = new EventEmitter<void>();

  @ViewChild('summary') private summary?: ElementRef<HTMLElement>;
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly uid = `form-${nextId++}`;

  ngOnChanges(changes: SimpleChanges): void {
    // Every failed save passes a new array, so the summary takes the focus each time.
    if (changes['errors'] && this.errors.length) setTimeout(() => this.summary?.nativeElement.focus());
  }

  controlId(field: string): string {
    return `${this.uid}-${field}`;
  }

  errorFor(field: string): string {
    return this.errors.find(e => e.field === field)?.message ?? '';
  }

  submit(event: Event): void {
    event.preventDefault();
    if (!this.saving) this.submitted.emit();
  }

  focusField(event: Event, field: string): void {
    event.preventDefault();
    this.host.nativeElement.querySelector<HTMLElement>(`[id="${this.controlId(field)}"]`)?.focus();
  }
}
