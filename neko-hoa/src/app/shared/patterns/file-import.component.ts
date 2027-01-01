import { Component, ElementRef, EventEmitter, Input, OnChanges, Output, SimpleChanges, ViewChild, inject } from '@angular/core';

/** What is wrong with one cell. `row` is the row number a spreadsheet shows, so the first row under the header is 2. */
export interface ImportRowError {
  row: number;
  column: string;
  value: string;
  message: string;
}

/** The server's check of a file. With any error, nothing can be saved. */
export interface ImportCheck {
  fileName: string;
  /** How many rows would be added. */
  count: number;
  columns: string[];
  /** The first rows, as text. */
  preview: { row: number; values: string[] }[];
  errors: ImportRowError[];
}

export type ImportStep = 'choose' | 'checking' | 'review' | 'saving';

export const MAX_ERRORS_SHOWN = 50;

let nextId = 1;

/**
 * 037 FR-005: imports a CSV in two steps, all or nothing. The person chooses a file (`fileChosen`);
 * the page has the server check it and passes the `check` back; `saved` asks the page to save it. The
 * type and size checks here only save a round trip: the server must repeat them.
 */
@Component({
  selector: 'app-file-import',
  standalone: true,
  template: `
    <div class="file-import" [attr.aria-busy]="busy ? 'true' : null">
      @if (step === 'choose' || step === 'checking') {
        <p>Download the template, fill in one row for each {{ nounOne }}, then choose the file. Nothing is saved until you've seen a preview.</p>
        <p class="muted">In Excel or Google Sheets, save or download your spreadsheet as CSV.</p>
        <p><a class="link" [href]="templateHref" [attr.download]="templateName">Download the template (CSV)</a></p>
        <div class="file-import__pick" [class.file-import__pick--over]="over" (dragover)="drag($event, true)" (dragleave)="drag($event, false)" (drop)="drop($event)">
          @if (step === 'checking') {
            <p role="status">Checking {{ chosenName || 'the file' }}…</p>
          } @else {
            <label class="form-field__label" [attr.for]="id">CSV file</label>
            <input type="file" accept=".csv,text/csv" #input [id]="id" [attr.aria-describedby]="id + '-help' + (problem ? ' ' + id + '-error' : '')"
                   [attr.aria-invalid]="problem ? 'true' : null" (change)="choose(input.files); input.value = ''" />
            <p class="field-help" [id]="id + '-help'">A .csv file, up to {{ maxMegabytes }} MB. You can also drop it here.</p>
          }
        </div>
        @if (problem) { <p class="field-error" role="alert" [id]="id + '-error'">{{ problem }}</p> }
      } @else if (check) {
        <p class="file-import__file" tabindex="-1" #result><b>{{ check.fileName }}</b></p>
        @if (check.errors.length) {
          <div class="alert alert--error" role="alert"><span>Nothing was saved. Fix {{ check.errors.length === 1 ? '1 problem' : check.errors.length + ' problems' }} in your file, then choose it again.</span></div>
          <div class="file-import__scroll" tabindex="0" role="region" aria-label="Problems in the file">
            <table class="data-table list__table" role="table">
              <thead role="rowgroup"><tr role="row"><th scope="col" role="columnheader">Row</th><th scope="col" role="columnheader">Column</th><th scope="col" role="columnheader">Value</th><th scope="col" role="columnheader">Problem</th></tr></thead>
              <tbody role="rowgroup">
                @for (e of shownErrors; track $index) {
                  <tr role="row"><th scope="row" role="rowheader">Row {{ e.row }}</th><td role="cell"><span class="list__cell-label" aria-hidden="true">Column</span><span>{{ e.column }}</span></td>
                    <td role="cell"><span class="list__cell-label" aria-hidden="true">Value</span><span>@if (e.value) { {{ e.value }} } @else { <span class="muted">(empty)</span> }</span></td>
                    <td role="cell"><span class="list__cell-label" aria-hidden="true">Problem</span><span>{{ e.message }}</span></td></tr>
                }
              </tbody>
            </table>
          </div>
          @if (check.errors.length > shownErrors.length) { <p>And {{ check.errors.length - shownErrors.length }} more.</p> }
        } @else {
          <div class="alert alert--success" role="status"><span>{{ counted }} ready to add. Nothing is saved yet.</span></div>
          <div class="file-import__scroll" tabindex="0" role="region" aria-label="Preview of the file">
            <table class="data-table list__table" role="table">
              <thead role="rowgroup"><tr role="row"><th scope="col" role="columnheader">Row</th>@for (c of check.columns; track c) { <th scope="col" role="columnheader">{{ c }}</th> }</tr></thead>
              <tbody role="rowgroup">@for (r of check.preview; track r.row) { <tr role="row"><th scope="row" role="rowheader">Row {{ r.row }}</th>@for (v of r.values; track $index) { <td role="cell"><span class="list__cell-label" aria-hidden="true">{{ check.columns[$index] }}</span><span>{{ v }}</span></td> }</tr> }</tbody>
            </table>
          </div>
          @if (check.count > check.preview.length) { <p>And {{ check.count - check.preview.length }} more.</p> }
        }
        @if (refusal) { <div class="alert alert--error" role="alert"><span>{{ refusal }}</span></div> }
        <div class="edit-form__actions">
          @if (!check.errors.length) {
            <button type="button" class="btn btn--primary" [attr.aria-disabled]="step === 'saving' ? 'true' : null" (click)="save()">{{ step === 'saving' ? 'Adding…' : addLabel }}</button>
          }
          <button type="button" class="btn" [disabled]="step === 'saving'" (click)="reset.emit()">Choose another file</button>
        </div>
      }
    </div>
  `,
})
export class FileImportComponent implements OnChanges {
  /** What a row is: "home". */
  @Input({ required: true }) nounOne = '';
  /** "homes". */
  @Input({ required: true }) noun = '';
  @Input({ required: true }) templateHref = '';
  @Input() templateName = 'template.csv';
  @Input() maxMegabytes = 2;
  @Input() step: ImportStep = 'choose';
  @Input() check: ImportCheck | null = null;
  /** Why the file couldn't be checked or saved. */
  @Input() refusal = '';
  @Output() readonly fileChosen = new EventEmitter<File>();
  @Output() readonly saved = new EventEmitter<void>();
  /** "Choose another file": the page goes back to `choose`. */
  @Output() readonly reset = new EventEmitter<void>();

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  @ViewChild('result') private result?: ElementRef<HTMLElement>;

  readonly id = `import-${nextId++}`;
  chosenName = '';
  over = false;
  private localProblem = '';

  get problem(): string { return this.localProblem || this.refusal; }
  get busy(): boolean { return this.step === 'checking' || this.step === 'saving'; }
  get shownErrors(): ImportRowError[] { return this.check?.errors.slice(0, MAX_ERRORS_SHOWN) ?? []; }
  get counted(): string { return this.check?.count === 1 ? `1 ${this.nounOne} is` : `${this.check?.count} ${this.noun} are`; }
  get addLabel(): string { return `Add ${this.check?.count} ${this.check?.count === 1 ? this.nounOne : this.noun}`; }

  /** The controls of one step go away with it, so the focus moves to the next one. */
  ngOnChanges(changes: SimpleChanges): void {
    const step = changes['step'];
    if (!step || step.firstChange) return;
    // From saving, only if the save button went away: the save found rows to fix.
    if (this.step === 'review' && (step.previousValue !== 'saving' || this.check?.errors.length)) setTimeout(() => this.result?.nativeElement.focus());
    if (this.step === 'choose') setTimeout(() => this.host.nativeElement.querySelector<HTMLElement>(`#${this.id}`)?.focus());
  }

  choose(files: FileList | null | undefined): void {
    const file = files?.[0];
    if (!file || this.step !== 'choose') return;
    this.localProblem = this.problemWith(file);
    this.chosenName = file.name;
    if (!this.localProblem) this.fileChosen.emit(file);
  }

  save(): void {
    if (this.step === 'review' && this.check?.errors.length === 0) this.saved.emit();
  }

  drag(event: DragEvent, over: boolean): void {
    event.preventDefault();
    this.over = over && this.step === 'choose';
  }

  drop(event: DragEvent): void {
    this.drag(event, false);
    this.choose(event.dataTransfer?.files);
  }

  private problemWith(file: File): string {
    if (!/\.csv$/i.test(file.name)) return `${file.name} isn't a CSV file. In your spreadsheet, save it as CSV and choose that file.`;
    if (file.size === 0) return `${file.name} is empty.`;
    if (file.size > this.maxMegabytes * 1024 * 1024) return `${file.name} is larger than ${this.maxMegabytes} MB. Split it into smaller files.`;
    return '';
  }
}
