import { Component, inject, signal, computed, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';
import { CommunityService } from '../../../core/services/community.service';
import { DocumentHit, LibraryService } from '../../../core/services/library.service';
import { DocumentSearchComponent } from '../../../shared/document-search.component';
import { HOADocument, DocumentCategory } from '../../../core/models';

const ALL_CATEGORIES: (DocumentCategory | 'All' | 'Pinned')[] = [
  'All', 'Pinned', 'Forms', 'Insurance', 'Budgets', 'Rules', 'Minutes', 'Governing', 'Financials', 'Contracts'
];

@Component({
  selector: 'app-documents',
  standalone: true,
  imports: [FormsModule, DatePipe, DocumentSearchComponent],
  template: `
    @if (error()) {
      <div class="alert alert--error"><span>⚠</span> {{ error() }}</div>
    }

    <div class="page-header">
      <h1 class="page-title">Documents <span class="hand">library</span></h1>
      <div class="page-header__actions">
        <input class="field field--dashed" style="width:200px;" placeholder="🔍 Filter by name…" aria-label="Filter documents by name"
               [(ngModel)]="searchTerm" (ngModelChange)="onSearch()">
      </div>
    </div>

    <!-- 033 US1: search the text of every document this person may read. -->
    <app-document-search (open)="openHit($event)" (activeChange)="searching.set($event)" />

    @if (!searching()) {
    <!-- Category chips -->
    <div class="tab-bar" style="flex-wrap:wrap;gap:6px;">
      @for (cat of categories; track cat) {
        <button class="tab" style="font-size:11px;"
                [class.tab--active]="activeCategory() === cat"
                (click)="activeCategory.set(cat)">
          {{ cat }} @if (cat !== 'All') { · {{ countFor(cat) }} }
          @else { · {{ totalCount }} }
        </button>
      }
    </div>

    <!-- Document table -->
    <div class="card" style="padding:0;overflow:hidden;">
      <table class="data-table">
        <thead>
          <tr>
            <th>Name</th><th>Type</th><th>Effective</th><th class="num">Size</th><th></th>
          </tr>
        </thead>
        <tbody>
          @for (doc of visibleDocs(); track doc.id) {
            <tr>
              <td>
                <div style="display:flex;align-items:center;gap:10px;">
                  <div class="ph" style="width:24px;height:30px;border-radius:4px;font-size:8px;flex-shrink:0;">PDF</div>
                  <button type="button" class="link doc-name-link"
                          style="background:none;border:none;padding:0;font:inherit;text-align:left;cursor:pointer;"
                          [disabled]="downloadingId() === doc.id"
                          (click)="openDocument(doc)">
                    {{ doc.name }}
                  </button>
                  @if (doc.pinned) { <span class="pill" style="font-size:10px;">📌</span> }
                </div>
              </td>
              <td>
                <span class="pill" style="background:var(--lav-2);">{{ doc.category }}</span>
              </td>
              <td>{{ doc.effectiveDate | date:'MM/dd/yy' }}</td>
              <td class="num">{{ doc.fileSizeLabel }}</td>
              <td>
                <button type="button" class="btn btn--ghost doc-download-btn" style="padding:4px 10px;font-size:11px;"
                        [disabled]="downloadingId() === doc.id"
                        (click)="openDocument(doc)">
                  @if (downloadingId() === doc.id) { … } @else { ⬇ }
                </button>
              </td>
            </tr>
          }
          @empty {
            <tr>
              <td colspan="5" style="text-align:center;padding:32px;color:var(--ink-mute);">
                No documents found.
              </td>
            </tr>
          }
        </tbody>
      </table>
    </div>

    <!-- Pinned / grouped cards (shown when in 'Pinned' category) -->
    @if (activeCategory() === 'Pinned') {
      <div class="grid-2">
        @for (group of pinnedGroups; track group.title) {
          <div class="card">
            <div style="display:flex;align-items:baseline;">
              <div class="section-title" style="margin:0;">{{ group.title }}</div>
              <span class="link" style="margin-left:auto;font-size:11px;">see all →</span>
            </div>
            <div style="display:flex;flex-direction:column;gap:8px;margin-top:10px;">
              @for (item of group.items; track item.id) {
                <div style="display:flex;gap:10px;padding:8px 10px;border:1.5px dashed var(--line);border-radius:10px;align-items:center;">
                  <div class="ph" style="width:28px;height:34px;border-radius:4px;font-size:8px;flex-shrink:0;">PDF</div>
                  <div style="flex:1;">
                    <div style="font-size:12px;font-weight:500;">{{ item.name }}</div>
                    <div class="muted" style="font-size:11px;">{{ item.effectiveDate | date:'MMM d' }}</div>
                  </div>
                  <button class="link" style="font-size:11px;background:none;border:none;cursor:pointer;"
                          [disabled]="downloadingId() === item.id"
                          (click)="openDocument(item)">⬇</button>
                </div>
              }
            </div>
          </div>
        }
      </div>
    }
    }
  `
})
export class DocumentsComponent implements OnInit {
  private svc = inject(CommunityService);
  private library = inject(LibraryService);
  searching = signal(false);

  categories = ALL_CATEGORIES;
  activeCategory = signal<string>('All');
  private _allDocs = signal<HOADocument[]>([]);
  private _searchTerm = signal('');
  downloadingId = signal<string | null>(null);
  error = signal('');
  get searchTerm()          { return this._searchTerm(); }
  set searchTerm(v: string) { this._searchTerm.set(v); }

  get totalCount() { return this._allDocs().length; }
  countFor(cat: string): number {
    if (cat === 'Pinned') return this._allDocs().filter(d => d.pinned).length;
    return this._allDocs().filter(d => d.category === cat).length;
  }

  visibleDocs = computed(() => {
    const cat  = this.activeCategory();
    const term = this._searchTerm().toLowerCase();
    let docs = this._allDocs();
    if (term) return docs.filter(d => d.name.toLowerCase().includes(term));
    if (cat === 'All') return docs;
    if (cat === 'Pinned') return docs.filter(d => d.pinned);
    return docs.filter(d => d.category === cat);
  });

  async ngOnInit() {
    this._allDocs.set(await this.svc.getDocuments());
  }

  onSearch() {
    if (this._searchTerm()) this.activeCategory.set('All');
  }

  openDocument(doc: HOADocument) {
    return this.openUrl(doc.id, async () => (await this.svc.getDocumentDownloadUrl(doc.id)).url);
  }

  /** 033: a search result opens the PDF at the page it was found on. */
  openHit(hit: DocumentHit) {
    return this.openUrl(hit.documentId, () => this.library.link(`D${hit.number}`, hit.pageNumber));
  }

  private async openUrl(id: string, getUrl: () => Promise<string>) {
    this.error.set('');
    this.downloadingId.set(id);
    const tab = window.open('about:blank', '_blank');
    try {
      const url = await getUrl();
      if (tab) {
        // 020-D FR-D6: sever the opener BEFORE navigating — after is a reverse-tabnabbing window.
        tab.opener = null;
        tab.location.href = url;
      } else {
        window.open(url, '_blank', 'noopener,noreferrer');
      }
    } catch (e: any) {
      tab?.close();
      this.error.set(e?.error?.message ?? 'Download failed. Please try again.');
    } finally {
      this.downloadingId.set(null);
    }
  }

  get pinnedGroups() {
    const all = this._allDocs();
    return [
      { title: '⭐ Pinned', items: all.filter(d => d.pinned).slice(0, 3) },
      { title: '📋 Forms',  items: all.filter(d => d.category === 'Forms').slice(0, 2) },
    ].filter(g => g.items.length > 0);
  }
}
