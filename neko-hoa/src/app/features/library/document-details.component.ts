import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LibraryDetail, LibraryPatch, LibraryReference, LibraryService } from '../../core/services/library.service';
import { AUTHORITIES, CATEGORIES, VISIBILITIES, errorMessage } from './library-format';

interface DetailsForm {
  title: string;
  category: string;
  authority: string;
  effectiveDate: string;
  visibility: string;
  supersedesDocumentId: string;
  summary: string;
}

/** 033 US3: the document's details. Only what changed is sent; suggestions are shown, never applied. */
@Component({
  selector: 'app-document-details',
  standalone: true,
  imports: [FormsModule],
  template: `
    <section class="card" aria-labelledby="dd-title">
      <h2 class="section-title" id="dd-title">Details</h2>
      <form class="dd" (ngSubmit)="save()">
        <div class="dd__wide">
          <label class="field-label" for="dd-name">Title</label>
          <input id="dd-name" class="field" name="title" maxlength="200" required [(ngModel)]="form.title">
        </div>
        <div>
          <label class="field-label" for="dd-visibility">Who can see it</label>
          <select id="dd-visibility" class="field" name="visibility" [(ngModel)]="form.visibility" aria-describedby="dd-who">
            @for (v of detail().allowedVisibilities; track v) { <option [value]="v">{{ visibilities[v].label }}</option> }
          </select>
          <p class="field-help" id="dd-who">{{ who() }}
            @if (suggestion(); as s) { <br><b>Suggested by AI: {{ s }}.</b> }
          </p>
        </div>
        <div>
          <label class="field-label" for="dd-category">Category</label>
          <select id="dd-category" class="field" name="category" [(ngModel)]="form.category">
            @for (c of categories; track c) { <option [value]="c">{{ c }}</option> }
          </select>
          @if (detail().suggestedCategory; as s) { @if (s !== detail().document.category) { <p class="field-help"><b>Suggested by AI: {{ s }}.</b></p> } }
        </div>
        <div>
          <label class="field-label" for="dd-authority">Kind of document</label>
          <select id="dd-authority" class="field" name="authority" [(ngModel)]="form.authority" aria-describedby="dd-authority-help">
            @for (a of authorities; track a.value) { <option [value]="a.value">{{ a.label }}</option> }
          </select>
          <p class="field-help" id="dd-authority-help">When two documents disagree, the higher kind in this list wins.</p>
        </div>
        <div>
          <label class="field-label" for="dd-date">In effect from</label>
          <input id="dd-date" class="field" type="date" name="effectiveDate" required [(ngModel)]="form.effectiveDate">
        </div>
        <div class="dd__wide">
          <label class="field-label" for="dd-supersedes">Replaces</label>
          <select id="dd-supersedes" class="field" name="supersedes" [(ngModel)]="form.supersedesDocumentId">
            <option value="">Nothing</option>
            @for (o of choices(); track o.id) { <option [value]="o.id">D{{ o.number }} · {{ o.title }}</option> }
          </select>
        </div>
        <div class="dd__wide">
          <label class="field-label" for="dd-summary">Summary</label>
          <textarea id="dd-summary" class="field" name="summary" rows="4" maxlength="2000" [(ngModel)]="form.summary"></textarea>
        </div>
        <div class="dd__wide dd__actions">
          <button type="submit" class="btn btn--primary" [disabled]="busy()">{{ busy() ? 'Saving…' : 'Save details' }}</button>
          <span role="status" class="muted">{{ saved() ? 'Saved' : '' }}</span>
          @if (error()) { <p class="field-error" role="alert">{{ error() }}</p> }
        </div>
      </form>
    </section>
  `,
  styles: [`
    .dd { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 14px; }
    .dd__wide { grid-column: 1 / -1; }
    .dd__actions { display: flex; gap: 10px; align-items: center; flex-wrap: wrap; }
    textarea { resize: vertical; }
  `],
})
export class DocumentDetailsComponent {
  private library = inject(LibraryService);
  readonly communityId = input.required<string>();
  readonly detail = input.required<LibraryDetail>();
  readonly changed = output<LibraryDetail>();

  readonly categories = CATEGORIES;
  readonly authorities = AUTHORITIES;
  readonly visibilities = VISIBILITIES;
  readonly busy = signal(false);
  readonly saved = signal(false);
  readonly error = signal('');
  readonly others = signal<LibraryReference[]>([]);
  form: DetailsForm = { title: '', category: '', authority: '', effectiveDate: '', visibility: '', supersedesDocumentId: '', summary: '' };
  private original: DetailsForm = { ...this.form };

  readonly suggestion = computed(() => {
    const { suggestedVisibility: s, document } = this.detail();
    return s && s !== document.visibility ? VISIBILITIES[s].label : null;
  });
  /** The current choice is listed even when it's outside the first hundred documents. */
  readonly choices = computed(() => {
    const own = this.detail().document.id;
    const current = this.detail().supersedes;
    const list = this.others().filter(o => o.id !== own);
    return current && !list.some(o => o.id === current.id) ? [current, ...list] : list;
  });

  constructor() {
    effect(() => {
      const d = this.detail();
      const next: DetailsForm = {
        title: d.document.title, category: d.document.category, authority: d.document.authority,
        effectiveDate: d.document.effectiveDate, visibility: d.document.visibility,
        supersedesDocumentId: d.supersedes?.id ?? '', summary: d.summary ?? '',
      };
      // A refresh while converting must not undo what the person is typing.
      const keep = this.original.title ? this.form : next;
      const merged = { ...next };
      for (const key of Object.keys(next) as (keyof DetailsForm)[])
        if (this.original.title && keep[key] !== this.original[key]) merged[key] = keep[key];
      this.original = next;
      this.form = merged;
    });
    effect(() => {
      const id = this.communityId();
      untracked(() => this.library.list(id, { limit: 100 }).then(
        l => this.others.set(l.items.map(({ id: other, number, title }) => ({ id: other, number, title }))), () => undefined));
    });
  }

  who(): string {
    return VISIBILITIES[this.form.visibility as keyof typeof VISIBILITIES]?.who ?? '';
  }

  async save(): Promise<void> {
    if (this.busy()) return;
    const patch: Record<string, string | null> = {};
    for (const key of Object.keys(this.form) as (keyof DetailsForm)[]) {
      const value = this.form[key];
      if (value !== this.original[key]) patch[key] = (key === 'summary' || key === 'supersedesDocumentId') && !value.trim() ? null : value;
    }
    this.error.set('');
    this.saved.set(false);
    if (!Object.keys(patch).length) {
      this.saved.set(true);
      return;
    }
    this.busy.set(true);
    // The fields stay editable meanwhile: what is typed now isn't saved yet.
    const sent = { ...this.form };
    try {
      const detail = await this.library.update(this.communityId(), this.detail().document.id, patch as LibraryPatch);
      this.original = sent;
      this.saved.set((Object.keys(sent) as (keyof DetailsForm)[]).every(key => sent[key] === this.form[key]));
      this.changed.emit(detail);
    } catch (e) {
      this.error.set(errorMessage(e, "Couldn't save the details. Try again."));
    } finally {
      this.busy.set(false);
    }
  }
}
