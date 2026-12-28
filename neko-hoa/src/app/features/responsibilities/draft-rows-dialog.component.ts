import { Component, OnInit, inject, input, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DialogComponent } from '../../shared/dialog.component';
import { LibraryReference, LibraryService } from '../../core/services/library.service';
import { DraftResult, ResponsibilityService } from '../../core/services/responsibility.service';
import { errorMessage } from '../library/library-format';

/** 036 US1: choose a document for the AI to read. What it finds waits for a board member. */
@Component({
  selector: 'app-draft-rows-dialog',
  standalone: true,
  imports: [FormsModule, DialogComponent],
  template: `
    <app-dialog #dialog heading="Draft rows from a document" subheading="The AI lists who maintains, pays for and insures what. Nothing it finds is used until a board member accepts it."
                (dismiss)="cancel()">
      @if (error()) { <p class="dlg-refusal field-error" role="alert" tabindex="-1">{{ error() }}</p> }
      <form class="dlg-form" (ngSubmit)="draft()">
        <div>
          <label class="field-label" for="dr-doc">Document</label>
          <select id="dr-doc" class="field" name="document" aria-describedby="dr-help" [disabled]="busy()" [(ngModel)]="documentId">
            <option value="" disabled>Choose one</option>
            @for (d of documents(); track d.id) { <option [value]="d.id">D{{ d.number }} · {{ d.title }}</option> }
          </select>
          <p class="field-help" id="dr-help">Start with the declaration: it usually settles most of it.</p>
        </div>
        <p role="status" class="muted">{{ busy() ? 'Reading the document. This can take up to 90 seconds.' : '' }}</p>
        <div class="dlg-actions">
          <button type="submit" class="btn btn--primary" [disabled]="busy() || !documentId">{{ busy() ? 'Drafting…' : 'Draft rows' }}</button>
          <button type="button" class="btn" [disabled]="busy()" (click)="cancel()">Cancel</button>
        </div>
      </form>
    </app-dialog>
  `,
})
export class DraftRowsDialogComponent implements OnInit {
  private service = inject(ResponsibilityService);
  private library = inject(LibraryService);
  readonly communityId = input.required<string>();
  readonly drafted = output<DraftResult>();
  readonly cancelled = output<void>();

  readonly documents = signal<LibraryReference[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly dialog = viewChild.required<DialogComponent>('dialog');
  documentId = '';

  ngOnInit(): void {
    this.library.references(this.communityId()).then(l => this.documents.set(l), () => this.error.set("Couldn't load the documents. Close this and try again."));
  }

  cancel(): void {
    if (!this.busy()) this.cancelled.emit();
  }

  async draft(): Promise<void> {
    if (this.busy() || !this.documentId) return;
    this.busy.set(true);
    this.error.set('');
    try {
      this.drafted.emit(await this.service.draft(this.communityId(), this.documentId));
    } catch (e) {
      this.error.set(errorMessage(e, "Couldn't draft the rows. Try again."));
      this.dialog().focus('.dlg-refusal');
    } finally {
      this.busy.set(false);
    }
  }
}
