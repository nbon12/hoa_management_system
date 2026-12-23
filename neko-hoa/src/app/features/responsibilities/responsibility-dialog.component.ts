import { Component, OnInit, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DialogComponent } from '../../shared/dialog.component';
import { DocumentVisibility } from '../../core/services/library.service';
import { CitableDocument, Confidence, Responsibility, ResponsibilityList, ResponsibilityService } from '../../core/services/responsibility.service';
import { VISIBILITIES, errorMessage } from '../library/library-format';
import { CONFIDENCES, partyFrom, partyKey, partyOptions } from './responsibility-format';

interface SourceRow { documentId: string; pageNumber: number | null; section: string }

const PARTIES = [
  { key: 'maintains', label: 'Who maintains it' },
  { key: 'pays', label: 'Who pays' },
  { key: 'insures', label: 'Who insures it' },
] as const;

/** 036 US1: add a row, or change one. */
@Component({
  selector: 'app-responsibility-dialog',
  standalone: true,
  imports: [FormsModule, DialogComponent],
  template: `
    <app-dialog #dialog [heading]="row() ? 'Change this row' : 'Add a row'" (dismiss)="cancel()">
      @if (error()) { <p class="dlg-refusal field-error" role="alert" tabindex="-1">{{ error() }}</p> }
      <form class="dlg-form" (ngSubmit)="save()">
        <div>
          <label class="field-label" for="rd-item">What it is</label>
          <input id="rd-item" class="field" name="item" maxlength="200" required autocomplete="off" placeholder="Roofs and siding" [(ngModel)]="form.item">
        </div>
        <div>
          <label class="field-label" for="rd-aliases">Other names for it</label>
          <input id="rd-aliases" class="field" name="aliases" autocomplete="off" aria-describedby="rd-aliases-help" [(ngModel)]="form.aliases">
          <p class="field-help" id="rd-aliases-help">Separate them with commas. A question that uses one finds this row.</p>
        </div>
        <div class="rd__parties">
          @for (p of parties; track p.key) {
            <div>
              <label class="field-label" [for]="'rd-' + p.key">{{ p.label }}</label>
              <select class="field" [id]="'rd-' + p.key" [name]="p.key" [(ngModel)]="form[p.key]">
                @for (o of options(); track o.value) { <option [value]="o.value">{{ o.label }}</option> }
              </select>
            </div>
          }
        </div>
        <fieldset class="dlg-fieldset">
          <legend>Pages that say so</legend>
          @for (s of sources; track s; let i = $index) {
            <div class="rd__source">
              <div class="rd__doc">
                <label class="field-label" [for]="'rd-doc-' + i">Document</label>
                <select class="field" [id]="'rd-doc-' + i" [name]="'doc' + i" [(ngModel)]="s.documentId">
                  <option value="" disabled>Choose one</option>
                  @for (d of documents(); track d.id) { <option [value]="d.id">D{{ d.number }} · {{ d.title }}{{ d.association ? ' (' + d.association + ')' : '' }}</option> }
                </select>
              </div>
              <div>
                <label class="field-label" [for]="'rd-page-' + i">Page</label>
                <input class="field" type="number" min="1" [id]="'rd-page-' + i" [name]="'page' + i" [(ngModel)]="s.pageNumber">
              </div>
              <div>
                <label class="field-label" [for]="'rd-section-' + i">Section</label>
                <input class="field" maxlength="40" autocomplete="off" [id]="'rd-section-' + i" [name]="'section' + i" [(ngModel)]="s.section">
              </div>
              <button type="button" class="btn btn--ghost" [attr.aria-label]="'Remove source ' + (i + 1)" (click)="sources.splice(i, 1)">Remove</button>
            </div>
          }
          @if (sources.length < 10) { <div><button type="button" class="btn" (click)="addSource()">Add a page</button></div> }
        </fieldset>
        <div>
          <label class="field-label" for="rd-confidence">How sure is it?</label>
          <select id="rd-confidence" class="field" name="confidence" aria-describedby="rd-confidence-help" [(ngModel)]="form.confidence">
            @for (c of confidences(); track c) { <option [value]="c">{{ labels[c].label }}</option> }
          </select>
          <p class="field-help" id="rd-confidence-help">{{ labels[form.confidence].help }}</p>
        </div>
        <div>
          <label class="field-label" for="rd-notes">Notes</label>
          <textarea id="rd-notes" class="field" name="notes" rows="2" maxlength="1000" placeholder="Limits and exceptions" [(ngModel)]="form.notes"></textarea>
        </div>
        <div>
          <label class="field-label" for="rd-visibility">Who can see it</label>
          <select id="rd-visibility" class="field" name="visibility" aria-describedby="rd-who" [(ngModel)]="form.visibility">
            @for (v of list().allowedVisibilities; track v) { <option [value]="v">{{ visibilities[v].label }}</option> }
          </select>
          <p class="field-help" id="rd-who">{{ visibilities[form.visibility].who }} A page in a document they can't open isn't shown to them.</p>
        </div>
        <div class="dlg-actions">
          <button type="submit" class="btn btn--primary" [disabled]="busy()">{{ busy() ? 'Saving…' : 'Save' }}</button>
          <button type="button" class="btn" [disabled]="busy()" (click)="cancel()">Cancel</button>
        </div>
      </form>
    </app-dialog>
  `,
  styles: [`
    .rd__parties { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 10px; }
    .rd__source { display: grid; grid-template-columns: 72px 90px 1fr; gap: 8px; align-items: end; padding-bottom: 10px; margin-bottom: 10px; border-bottom: 1px dashed var(--line); }
    .rd__doc { grid-column: 1 / -1; min-width: 0; }
    .rd__source .btn { justify-self: end; }
    textarea { resize: vertical; }
  `],
})
export class ResponsibilityDialogComponent implements OnInit {
  private service = inject(ResponsibilityService);
  readonly communityId = input.required<string>();
  readonly list = input.required<ResponsibilityList>();
  /** The row to change; none adds one. */
  readonly row = input<Responsibility | null>(null);
  readonly saved = output<Responsibility>();
  readonly cancelled = output<void>();

  readonly parties = PARTIES;
  readonly labels = CONFIDENCES;
  readonly visibilities = VISIBILITIES;
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly citable = signal<CitableDocument[]>([]);
  private readonly dialog = viewChild.required<DialogComponent>('dialog');
  /** With the associations the row already names: the community may have moved to another master since. */
  readonly options = computed(() => {
    const row = this.row();
    const own = (row ? [row.maintains, row.pays, row.insures] : []).filter(p => p.communityId).map(p => ({ id: p.communityId!, name: p.label }));
    return partyOptions([...new Map([...this.list().associations, ...own].map(a => [a.id, a])).values()]);
  });
  /** "Checked" is what accepting gives a row, so it can't be chosen for one nobody accepted. */
  readonly confidences = computed(() => (Object.keys(CONFIDENCES) as Confidence[])
    .filter(c => this.row()?.status === 'Accepted' ? c !== 'Documented' : c !== 'Confirmed'));
  /** The row's own sources too, so that they show before the rest has loaded. */
  readonly documents = computed(() => {
    const own = (this.row()?.sources ?? []).map(s => ({ id: s.documentId, number: s.number, title: s.title, association: null }));
    return [...new Map([...own, ...this.citable()].map(d => [d.id, d])).values()].sort((a, b) => a.number - b.number);
  });

  form = {
    item: '', aliases: '', maintains: 'Unknown', pays: 'Unknown', insures: 'Unknown', confidence: 'Documented' as Confidence, notes: '',
    visibility: 'Board' as DocumentVisibility,
  };
  sources: SourceRow[] = [];

  ngOnInit(): void {
    const row = this.row();
    if (row) {
      this.form = {
        item: row.item, aliases: row.aliases.join(', '), maintains: partyKey(row.maintains), pays: partyKey(row.pays), insures: partyKey(row.insures),
        confidence: row.confidence, notes: row.notes ?? '', visibility: row.visibility,
      };
      this.sources = row.sources.map(s => ({ documentId: s.documentId, pageNumber: s.pageNumber, section: s.section ?? '' }));
    } else {
      this.addSource();
    }
    this.service.documents(this.communityId()).then(l => this.citable.set(l), () => this.error.set("Couldn't load the documents to choose from. Close this and try again."));
  }

  addSource(): void { this.sources.push({ documentId: '', pageNumber: null, section: '' }); }

  cancel(): void {
    if (!this.busy()) this.cancelled.emit();
  }

  async save(): Promise<void> {
    if (this.busy()) return;
    if (!this.form.item.trim()) return this.refuse('Say what this row is about.');
    // A line nobody filled in isn't a source. One that is half filled in is a mistake worth pointing out.
    const sources = this.sources.filter(s => s.documentId || s.pageNumber || s.section.trim());
    if (sources.some(s => !s.documentId || !s.pageNumber)) return this.refuse('Choose a document and a page for each source, or remove it.');
    this.busy.set(true);
    this.error.set('');
    try {
      this.saved.emit(await this.service.save(this.communityId(), {
        item: this.form.item.trim(), aliases: this.form.aliases.split(',').map(a => a.trim()).filter(Boolean),
        maintains: partyFrom(this.form.maintains), pays: partyFrom(this.form.pays), insures: partyFrom(this.form.insures),
        confidence: this.form.confidence, notes: this.form.notes.trim(), visibility: this.form.visibility,
        sources: sources.map(s => ({ documentId: s.documentId, pageNumber: s.pageNumber!, section: s.section.trim() || null })),
      }, this.row()));
    } catch (e) {
      this.refuse(errorMessage(e, "Couldn't save the row. Try again."));
    } finally {
      this.busy.set(false);
    }
  }

  private refuse(message: string): void {
    this.error.set(message);
    this.dialog().focus('.dlg-refusal');
  }
}
