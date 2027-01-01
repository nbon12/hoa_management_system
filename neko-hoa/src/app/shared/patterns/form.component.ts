import {
  Component, Directive, ElementRef, EventEmitter, HostBinding, Input, OnChanges, OnInit, Output, SimpleChanges, ViewChild, inject, signal,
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
 * 037 FR-005: a question with several radio buttons or checkboxes. The choices keep their own labels:
 * `<app-choice-group name="when" label="When should residents see it?"><label class="dlg-radio"><input type="radio" name="when" /> Now</label>…</app-choice-group>`.
 * An error links to the group.
 */
@Component({
  selector: 'app-choice-group',
  standalone: true,
  template: `
    <fieldset class="dlg-fieldset" tabindex="-1" [id]="controlId" [attr.aria-describedby]="describedBy">
      <legend>{{ label }}@if (optional) { <span class="form-field__optional"> (optional)</span> }</legend>
      <ng-content />
    </fieldset>
    @if (help) { <p class="field-help" [id]="controlId + '-help'">{{ help }}</p> }
    @if (message; as m) { <p class="field-error" [id]="controlId + '-error'">{{ m }}</p> }
  `,
})
export class ChoiceGroupComponent extends FormFieldComponent {}

/**
 * 037 FR-005: a create or edit form. The page checks the values when `submitted` fires and passes the
 * problems back as `errors`; the summary then takes the focus and each problem links to its field. A
 * refusal from the server goes in `refusal`, and takes the focus when `saving` ends. Nothing but a save
 * moves the focus, so a page may update `errors` while the person types. A second button, such as
 * "Save as draft", goes in `form-actions` and is off while saving. Put fields in a `<div class="edit-form__grid">`.
 */
@Component({
  selector: 'app-edit-form',
  standalone: true,
  template: `
    <form class="edit-form" novalidate [attr.aria-label]="label || null" (submit)="submit($event)">
      @if (list(); as errors) { @if (errors.length) {
        <div class="error-summary" role="alert" tabindex="-1" #summary>
          <p><b>{{ errors.length === 1 ? 'Fix 1 problem' : 'Fix ' + errors.length + ' problems' }} to continue</b></p>
          <ul>
            @for (e of errors; track e.field + e.message) {
              <li><a [attr.href]="'#' + controlId(e.field)" (click)="focusField($event, e.field)">{{ e.message }}</a></li>
            }
          </ul>
        </div>
      } }
      @if (refusal) { <div class="alert alert--error" role="alert" tabindex="-1" #refused><span>{{ refusal }}</span></div> }
      <ng-content />
      <div class="edit-form__actions">
        <button type="submit" class="btn btn--primary" [attr.aria-disabled]="saving ? 'true' : null">{{ saving ? savingLabel : submitLabel }}</button>
        <fieldset class="edit-form__others" [disabled]="saving">
          <ng-content select="[form-actions]" />
          @if (cancellable) { <button type="button" class="btn btn--ghost" (click)="cancelled.emit()">Cancel</button> }
        </fieldset>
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
  @Input() set errors(value: readonly FormError[]) { this.list.set(value); }
  get errors(): readonly FormError[] { return this.list(); }
  @Input() refusal = '';
  @Input() cancellable = true;
  @Output() readonly submitted = new EventEmitter<void>();
  @Output() readonly cancelled = new EventEmitter<void>();

  /** A signal, so that fields inside an OnPush component see it too. */
  protected readonly list = signal<readonly FormError[]>([]);
  /** True from a save until its result has had the focus. */
  private awaiting = false;

  @ViewChild('summary') private summary?: ElementRef<HTMLElement>;
  @ViewChild('refused') private refused?: ElementRef<HTMLElement>;
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly uid = `form-${nextId++}`;

  ngOnChanges(changes: SimpleChanges): void {
    if (!this.awaiting || this.saving) return;
    if (this.errors.length) this.show(() => this.summary);
    else if (this.refusal) this.show(() => this.refused);
    else if (changes['saving']) this.awaiting = false;
  }

  private show(target: () => ElementRef<HTMLElement> | undefined): void {
    this.awaiting = false;
    setTimeout(() => target()?.nativeElement.focus());
  }

  controlId(field: string): string {
    return `${this.uid}-${field}`;
  }

  errorFor(field: string): string {
    return this.errors.find(e => e.field === field)?.message ?? '';
  }

  submit(event: Event): void {
    event.preventDefault();
    if (this.saving) return;
    this.awaiting = true;
    this.submitted.emit();
    // The same problems again may be the same array, which changes no input.
    setTimeout(() => { if (this.awaiting && !this.saving && this.errors.length) this.show(() => this.summary); });
  }

  focusField(event: Event, field: string): void {
    event.preventDefault();
    this.host.nativeElement.querySelector<HTMLElement>(`[id="${this.controlId(field)}"]`)?.focus();
  }
}
