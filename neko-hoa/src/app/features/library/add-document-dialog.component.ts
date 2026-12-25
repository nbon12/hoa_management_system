import { Component, inject, input, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DialogComponent } from '../../shared/dialog.component';
import { DocumentVisibility, LibraryDocument, LibraryService } from '../../core/services/library.service';
import { CATEGORIES, VISIBILITIES, errorMessage } from './library-format';

/** 033 US2: add a PDF. "Board" is preselected; a level the person couldn't read isn't offered. */
@Component({
  selector: 'app-add-document-dialog',
  standalone: true,
  imports: [FormsModule, DialogComponent],
  template: `
    <app-dialog #dialog heading="Add a document" subheading="A PDF becomes searchable page by page. You check the text before it counts as reviewed."
                (dismiss)="cancel()">
      @if (error()) { <p class="dlg-refusal field-error" role="alert" tabindex="-1">{{ error() }}</p> }
      <form class="dlg-form" (ngSubmit)="save()">
        <div>
          <label class="field-label" for="ad-file">PDF file</label>
          <input id="ad-file" class="field" type="file" accept="application/pdf,.pdf" (change)="choose($any($event.target).files)"
                 aria-describedby="ad-file-help">
          <p class="field-help" id="ad-file-help">Up to {{ maxMb() }} MB.
            @if (!aiConversion()) { Scanned documents can't be converted yet: AI conversion is switched off here. }
          </p>
        </div>
        <div>
          <label class="field-label" for="ad-title">Title</label>
          <input id="ad-title" class="field" name="title" maxlength="200" [(ngModel)]="title" autocomplete="off">
        </div>
        <div>
          <label class="field-label" for="ad-category">Category</label>
          <select id="ad-category" class="field" name="category" [(ngModel)]="category">
            @for (c of categories; track c) { <option [value]="c">{{ c }}</option> }
          </select>
        </div>
        <fieldset class="dlg-fieldset">
          <legend>Who can see it</legend>
          @for (v of allowed(); track v) {
            <label class="dlg-radio">
              <input type="radio" name="visibility" [value]="v" [(ngModel)]="visibility">
              <span><b>{{ visibilities[v].label }}</b><br><span class="muted">{{ visibilities[v].who }}</span></span>
            </label>
          }
          @if (visibility === 'Board') { <p class="field-help">You can open it to owners after checking it.</p> }
        </fieldset>
        <div class="dlg-actions">
          <button type="submit" class="btn btn--primary" [disabled]="busy()">{{ busy() ? 'Adding…' : 'Add document' }}</button>
          <button type="button" class="btn" [disabled]="busy()" (click)="cancel()">Cancel</button>
        </div>
      </form>
    </app-dialog>
  `,
})
export class AddDocumentDialogComponent {
  private library = inject(LibraryService);
  readonly communityId = input.required<string>();
  readonly allowed = input.required<DocumentVisibility[]>();
  readonly maxFileBytes = input.required<number>();
  readonly aiConversion = input(true);
  readonly added = output<LibraryDocument>();
  readonly cancelled = output<void>();

  readonly categories = CATEGORIES;
  readonly visibilities = VISIBILITIES;
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly dialog = viewChild.required<DialogComponent>('dialog');
  file: File | null = null;
  title = '';
  category: string = CATEGORIES[0];
  visibility: DocumentVisibility = 'Board';
  /** The title came from a file name, so choosing another file may replace it. */
  private suggested = '';

  maxMb(): number {
    return Math.floor(this.maxFileBytes() / (1024 * 1024));
  }

  choose(files: FileList | null): void {
    this.file = files?.[0] ?? null;
    this.error.set('');
    if (!this.file || (this.title && this.title !== this.suggested)) return;
    this.title = this.suggested = this.file.name.replace(/\.pdf$/i, '').replace(/[_-]+/g, ' ').replace(/\s+/g, ' ').trim().slice(0, 200);
  }

  async save(): Promise<void> {
    if (this.busy()) return;
    if (!this.file) return this.refuse('Choose a PDF file.');
    if (this.file.size > this.maxFileBytes()) return this.refuse(`The file must be at most ${this.maxMb()} MB.`);
    this.busy.set(true);
    this.error.set('');
    try {
      this.added.emit(await this.library.add(this.communityId(), this.file, {
        // An untouched suggestion is left out: the server derives the same one, and lets the AI improve it.
        title: this.title === this.suggested ? '' : this.title, category: this.category, visibility: this.visibility,
      }));
    } catch (e) {
      this.refuse(errorMessage(e, "Couldn't add the document. Check your connection and try again."));
    } finally {
      this.busy.set(false);
    }
  }

  cancel(): void {
    if (!this.busy()) this.cancelled.emit();
  }

  private refuse(message: string): void {
    this.error.set(message);
    this.dialog().focus('.dlg-refusal');
  }
}
