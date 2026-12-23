import { Component, ElementRef, OnDestroy, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { LibraryDetail, LibraryPage, LibraryService } from '../../core/services/library.service';
import { ToastService } from '../../core/services/toast.service';
import { DialogComponent } from '../../shared/dialog.component';
import { MarkdownComponent } from '../../shared/markdown.component';
import { PdfPageComponent } from '../../shared/pdf-page.component';
import { refusalCodeOf } from '../../shared/refusal-messages';
import { formatPlainDate } from '../../shared/date-format';
import { DocumentDetailsComponent } from './document-details.component';
import { runConversion } from './conversion-runner';
import { libraryContext } from './library-context';
import { errorMessage, inQueue, statusLabel, statusTone } from './library-format';

type Ask = 'delete' | 'startOver' | null;

/** 033 US3: a PDF page beside its converted text, with one page control for both. */
@Component({
  selector: 'app-document-review',
  standalone: true,
  imports: [RouterLink, DialogComponent, MarkdownComponent, PdfPageComponent, DocumentDetailsComponent],
  template: `
    <a class="link rv__back" [routerLink]="ctx.link()">‹ All documents</a>
    @if (error()) {
      <div class="card" role="alert"><p>{{ error() }}</p></div>
    } @else if (detail(); as d) {
      <div class="page-header">
        <h1 class="page-title">{{ d.document.title }}</h1>
        <span class="mono">D{{ d.document.number }}</span>
        <span class="pill" [class]="tone(d.document)">{{ status(d.document) }}</span>
        <div class="page-header__actions">
          <button type="button" class="btn btn--ghost" (click)="openPdf()">Open PDF</button>
          @if (d.document.conversionStatus === 'Converted') {
            <button type="button" class="btn" [class.btn--primary]="!reviewed()" [disabled]="busy() || editing()" (click)="setReviewed(!reviewed())">
              {{ reviewed() ? 'Reopen' : 'Mark reviewed' }}</button>
          }
        </div>
      </div>
      @if (reviewed() && d.reviewedBy) { <p class="muted">Reviewed by {{ d.reviewedBy }} on {{ date(d.reviewedAt!) }}.</p> }
      @if (d.supersededBy; as s) { <p class="alert alert--error" role="note">Replaced by D{{ s.number }} · {{ s.title }}.</p> }

      <div role="status" [hidden]="!waiting()">
        @if (waiting()) {
          <div class="card card--lav">
            <p><b>{{ status(d.document) }}.</b> You can leave this page; the rest finishes on its own.</p>
            <progress class="rv__progress" [value]="d.document.pagesConverted" [max]="d.document.pageCount ?? 1" aria-label="Pages converted"></progress>
          </div>
        }
      </div>
      @if (d.document.conversionStatus === 'Converted' && d.emptyPages.length) {
        <p class="card" role="note">No text was found on {{ pageList(d.emptyPages) }}. If the PDF shows text there, it's a picture of text and can't be searched. Use Edit to type in what matters.</p>
      }
      @if (d.document.conversionStatus === 'Failed') {
        <div class="card card--rose" role="alert">
          <p><b>The conversion failed.</b> {{ d.document.conversionError }}</p>
          <button type="button" class="btn rv__gap" [disabled]="busy()" (click)="convert(false)">Try again</button>
        </div>
      }
      @if (d.document.conversionStatus === 'Converted' && d.document.conversionError) {
        <p class="card card--rose" role="note"><b>The last conversion didn't finish.</b> {{ d.document.conversionError }} Pages it didn't reach keep their earlier text.</p>
      }
      @if (d.document.conversionStatus === 'NotRequested') {
        <div class="card">
          <p>This document isn't searchable yet. Converting it reads every page into text you can check.</p>
          <button type="button" class="btn btn--primary rv__gap" [disabled]="busy()" (click)="convert(false)">Make it searchable</button>
        </div>
      }

      <div class="rv__pager" role="group" aria-label="Page">
        <button type="button" class="btn" [disabled]="page() <= 1 || editing()" (click)="go(page() - 1)">Previous</button>
        <label>Page <input class="field rv__number" type="number" min="1" [max]="pageCount()" [value]="page()" [disabled]="editing()"
                           (change)="go(+$any($event.target).value); $any($event.target).value = page()"></label>
        <span>of {{ pageCount() }}</span>
        <button type="button" class="btn" [disabled]="page() >= pageCount() || editing()" (click)="go(page() + 1)">Next</button>
      </div>

      <div class="rv__panes">
        <section class="card" aria-label="PDF page">
          @if (fileError()) { <p class="field-error" role="alert">{{ fileError() }}</p> }
          @else { <app-pdf-page [data]="file()" [page]="page()" (opened)="pdfPages.set($event)" /> }
        </section>
        <section class="card" aria-label="Converted text">
          <div class="rv__texthead">
            <h2 class="section-title">Text of page {{ page() }}</h2>
            @if (text()?.pageNumber === page() && !editing()) { <button type="button" #edit class="btn" (click)="startEdit()">Edit</button> }
          </div>
          @if (editing()) {
            <textarea #editor class="field mono rv__editor" aria-label="Text of this page, in Markdown" [readonly]="busy()" [value]="draft()" (input)="draft.set(editor.value)"></textarea>
            @if (saveError()) { <p class="field-error" role="alert">{{ saveError() }}</p> }
            @if (theirs(); as t) {
              <div class="alert alert--error rv__gap" role="alert">
                <span>Someone else changed this page after you opened it.
                  <button type="button" class="btn" (click)="useTheirs(t)">Show their version</button>
                  <button type="button" class="btn" (click)="keepMine(t)">Keep mine</button></span>
              </div>
            }
            <div class="dlg-actions">
              <button type="button" class="btn btn--primary" [disabled]="busy() || !!theirs()" (click)="saveText()">Save</button>
              <button type="button" class="btn" [disabled]="busy()" (click)="stopEdit()">Cancel</button>
            </div>
          } @else if (textLoading()) {
            <span class="skeleton"></span><span class="skeleton skeleton--mid"></span><span class="skeleton"></span>
          } @else if (textError()) {
            <p class="field-error" role="alert">{{ textError() }}</p>
          } @else if (text(); as t) {
            @if (t.markdown.trim()) { <app-markdown [text]="t.markdown" /> } @else { <p class="muted">No text on this page.</p> }
            @if (t.editedAt) { <p class="muted rv__gap">Edited by {{ t.editedBy || 'someone' }} on {{ date(t.editedAt) }}.</p> }
          } @else { <p class="muted">This page isn't converted yet.</p> }
        </section>
      </div>

      <app-document-details [communityId]="ctx.communityId()!" [detail]="d" (changed)="detail.set($event)" />

      <section class="card card--dashed rv__danger" aria-label="Start over or delete">
        @if (d.document.conversionStatus === 'Converted' || d.document.conversionStatus === 'Failed') {
          <button type="button" class="btn btn--ghost" [disabled]="editing()" (click)="ask.set('startOver')">Convert again from the start</button>
        }
        <button type="button" class="btn btn--danger" (click)="ask.set('delete')">Delete document</button>
      </section>
    } @else {
      <p class="sr-only" role="status">Loading the document…</p>
      <div class="card" aria-hidden="true"><span class="skeleton skeleton--title"></span><span class="skeleton"></span><span class="skeleton skeleton--block"></span></div>
    }

    @if (ask(); as a) {
      <app-dialog [heading]="a === 'delete' ? 'Delete this document?' : 'Convert again from the start?'" (dismiss)="ask.set(null)">
        <div class="dlg-section">
          <p>{{ a === 'delete'
            ? 'The PDF, its text and its history are deleted for everyone. This can’t be undone.'
            : 'The text of every page is replaced, including corrections people made, and the document goes back to Draft.' }}</p>
        </div>
        @if (askError()) { <p class="field-error" role="alert">{{ askError() }}</p> }
        <div class="dlg-actions">
          <button type="button" class="btn btn--danger" [disabled]="busy()" (click)="confirm(a)">{{ a === 'delete' ? 'Delete' : 'Convert again' }}</button>
          <button type="button" class="btn" (click)="ask.set(null)">Cancel</button>
        </div>
      </app-dialog>
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 14px; }
    .rv__back { font-size: 12px; align-self: flex-start; }
    .rv__progress { display: block; width: 100%; height: 8px; margin-top: 8px; accent-color: var(--violet); }
    .rv__gap { margin-top: 10px; }
    .rv__pager { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
    .rv__number { display: inline-block; width: 72px; }
    .rv__panes { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 14px; align-items: start; }
    .rv__texthead { display: flex; justify-content: space-between; align-items: center; margin-bottom: 8px; }
    .rv__editor { min-height: 60vh; resize: vertical; line-height: 1.5; }
    .rv__danger { display: flex; flex-wrap: wrap; gap: 8px; justify-content: flex-end; }
    @media (max-width: 900px) { .rv__panes { grid-template-columns: minmax(0, 1fr); } }
  `],
})
export class DocumentReviewComponent implements OnDestroy {
  private library = inject(LibraryService);
  private router = inject(Router);
  private toast = inject(ToastService);
  readonly ctx = libraryContext();
  readonly id = computed(() => this.ctx.params().get('documentId')!);

  readonly status = statusLabel;
  readonly tone = statusTone;
  readonly date = (iso: string) => formatPlainDate(iso.slice(0, 10));
  readonly detail = signal<LibraryDetail | null>(null);
  readonly error = signal<string | null>(null);
  readonly file = signal<ArrayBuffer | null>(null);
  readonly fileError = signal<string | null>(null);
  readonly page = signal(Math.max(1, Number(inject(ActivatedRoute).snapshot.queryParamMap.get('page')) || 1));
  readonly text = signal<LibraryPage | null>(null);
  readonly textLoading = signal(false);
  readonly textError = signal<string | null>(null);
  readonly editing = signal(false);
  readonly draft = signal('');
  readonly saveError = signal<string | null>(null);
  readonly theirs = signal<LibraryPage | null>(null);
  readonly busy = signal(false);
  readonly ask = signal<Ask>(null);
  readonly askError = signal<string | null>(null);
  readonly reviewed = computed(() => this.detail()?.document.reviewStatus === 'Reviewed');
  readonly waiting = computed(() => !!this.detail() && inQueue(this.detail()!.document));
  /** Documents from before 033 have no page count until they're converted, so the PDF's own count fills in. */
  readonly pdfPages = signal<number | null>(null);
  readonly pageCount = computed(() => this.detail()?.document.pageCount ?? this.pdfPages() ?? 1);
  /** Changes when the page on screen may have become available. */
  private readonly available = computed(() => !this.waiting() || (this.detail()?.document.pagesConverted ?? 0) >= this.page());
  private readonly editButton = viewChild<ElementRef<HTMLButtonElement>>('edit');
  private readonly editor = viewChild<ElementRef<HTMLTextAreaElement>>('editor');
  private destroyed = false;
  private converting = false;
  private latestText = 0;

  constructor() {
    effect(() => {
      const community = this.ctx.communityId();
      const id = this.id();
      untracked(() => { if (community) void this.load(community, id); });
    });
    effect(() => {
      const page = this.page();
      const available = this.available();
      if (!this.detail()) return;
      untracked(() => void this.loadText(page, available));
    });
  }

  ngOnDestroy(): void {
    this.destroyed = true;
  }

  private async load(community: string, id: string): Promise<void> {
    try {
      const detail = await this.library.get(community, id);
      this.detail.set(detail);
      if (this.page() > this.pageCount()) this.page.set(this.pageCount());
      this.library.file(community, id).then(f => this.file.set(f), () => this.fileError.set("The PDF couldn't be loaded."));
      void this.drive();
    } catch (e) {
      this.error.set(errorMessage(e, "Couldn't load the document."));
    }
  }

  private async loadText(page: number, available: boolean): Promise<void> {
    const request = ++this.latestText;
    this.textError.set(null);
    if (!available) {
      this.text.set(null);
      this.textLoading.set(false);
      return;
    }
    if (this.text()?.pageNumber === page) {
      this.textLoading.set(false);
      return;
    }
    this.textLoading.set(true);
    try {
      const text = await this.library.page(this.ctx.communityId()!, this.id(), page);
      if (request === this.latestText) this.text.set(text);
    } catch (e) {
      if (request !== this.latestText) return;
      this.text.set(null);
      this.textError.set(errorMessage(e, "Couldn't load this page's text."));
    } finally {
      if (request === this.latestText) this.textLoading.set(false);
    }
  }

  /** Converts the rest while this page is open, then fetches the drafted details. */
  private async drive(): Promise<void> {
    if (this.converting || !this.waiting()) return;
    this.converting = true;
    const community = this.ctx.communityId()!;
    const id = this.id();
    const alive = () => !this.destroyed;
    await runConversion({
      step: () => this.library.step(community, id), alive,
      onUpdate: document => this.detail.update(d => d && { ...d, document }),
    });
    this.converting = false;
    if (alive()) this.detail.set(await this.library.get(community, id).catch(() => this.detail()));
  }

  /** "page 3", "pages 3 and 7", "pages 1, 2, 3 and 40 more". */
  pageList(pages: number[]): string {
    if (pages.length === 1) return `page ${pages[0]}`;
    const shown = pages.slice(0, 10);
    const last = pages.length > shown.length ? `${pages.length - shown.length} more` : `${shown.pop()}`;
    return `pages ${shown.join(', ')} and ${last}`;
  }

  go(page: number): void {
    if (this.editing() || !Number.isInteger(page)) return;
    this.page.set(Math.min(Math.max(1, page), this.pageCount()));
  }

  async openPdf(): Promise<void> {
    // Opened first, so the browser ties it to the click; the opener is severed before it navigates.
    const tab = window.open('about:blank', '_blank');
    try {
      const url = await this.library.link(this.id(), this.page());
      if (tab) {
        tab.opener = null;
        tab.location.href = url;
      } else window.open(url, '_blank', 'noopener,noreferrer');
    } catch (e) {
      tab?.close();
      this.toast.show(errorMessage(e, "Couldn't open the PDF. Try again."));
    }
  }

  setReviewed(reviewed: boolean): Promise<void> {
    return this.run(async () => {
      this.detail.set(await this.library.setReviewed(this.ctx.communityId()!, this.id(), reviewed));
      this.toast.show(reviewed ? 'Marked reviewed.' : 'Reopened as a draft.');
    }, m => this.toast.show(m));
  }

  startEdit(): void {
    this.draft.set(this.text()!.markdown);
    this.saveError.set(null);
    this.theirs.set(null);
    this.editing.set(true);
    setTimeout(() => this.editor()?.nativeElement.focus());
  }

  stopEdit(): void {
    this.editing.set(false);
    this.theirs.set(null);
    setTimeout(() => this.editButton()?.nativeElement.focus());
  }

  async saveText(): Promise<void> {
    if (this.busy()) return;
    const { pageNumber, version } = this.text()!;
    this.busy.set(true);
    this.saveError.set(null);
    try {
      this.text.set(await this.library.savePage(this.ctx.communityId()!, this.id(), { pageNumber, version, markdown: this.draft() }));
      this.stopEdit();
    } catch (e) {
      const current = refusalCodeOf(e) === 'PAGE_CHANGED'
        ? await this.library.page(this.ctx.communityId()!, this.id(), pageNumber).catch(() => null) : null;
      if (current) this.theirs.set(current);
      else this.saveError.set(errorMessage(e, "Couldn't save the page. Try again."));
    } finally {
      this.busy.set(false);
    }
  }

  useTheirs(theirs: LibraryPage): void {
    this.text.set(theirs);
    this.draft.set(theirs.markdown);
    this.theirs.set(null);
  }

  /** The next save replaces their version, which stays in the page's history. */
  keepMine(theirs: LibraryPage): void {
    this.text.set(theirs);
    this.theirs.set(null);
  }

  convert(startOver: boolean): Promise<void> {
    return this.run(async () => {
      const detail = await this.library.requestConversion(this.ctx.communityId()!, this.id(), startOver);
      if (startOver) this.text.set(null);
      this.detail.set(detail);
      this.ask.set(null);
      void this.drive();
    }, m => (startOver ? this.askError.set(m) : this.toast.show(m)));
  }

  confirm(ask: 'delete' | 'startOver'): Promise<void> {
    this.askError.set(null);
    if (ask === 'startOver') return this.convert(true);
    return this.run(async () => {
      await this.library.remove(this.ctx.communityId()!, this.id());
      this.destroyed = true;
      this.toast.show('Document deleted.');
      await this.router.navigate(this.ctx.link());
    }, m => this.askError.set(m));
  }

  private async run(action: () => Promise<void>, refused: (message: string) => void): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await action();
    } catch (e) {
      refused(errorMessage(e, "That didn't work. Try again."));
    } finally {
      this.busy.set(false);
    }
  }
}
