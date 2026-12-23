import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { Paged } from './board.service';

// 033: data layer for a community's document library and for searching inside documents
// (HOAManagementCompany/Features/Board/Documents and Features/Documents). Authorization is server-side.

export type DocumentVisibility = 'Owner' | 'Board' | 'Manager';
export type ConversionStatus = 'NotRequested' | 'Pending' | 'Converting' | 'Converted' | 'Failed';
export type LibraryFilter = 'all' | 'needsReview' | 'failed';

export interface LibraryDocument {
  id: string;
  /** Citations use it: `D12`. */
  number: number;
  title: string;
  category: string;
  authority: string;
  visibility: DocumentVisibility;
  effectiveDate: string;
  fileSizeLabel: string;
  pageCount: number | null;
  pagesConverted: number;
  conversionStatus: ConversionStatus;
  conversionError: string | null;
  /** After a failed step, when the next one may run. */
  conversionRetryAt: string | null;
  reviewStatus: 'Draft' | 'Reviewed';
  createdAt: string;
}

export interface LibraryList extends Paged<LibraryDocument> {
  counts: { all: number; needsReview: number; failed: number };
  /** Levels the caller could read themselves; nothing else may be offered. */
  allowedVisibilities: DocumentVisibility[];
  /** False while the environment has no AI key: scanned documents wait. */
  aiConversion: boolean;
  maxFileBytes: number;
}

export interface LibraryReference {
  id: string;
  number: number;
  title: string;
}

export interface LibraryDetail {
  document: LibraryDocument;
  summary: string | null;
  suggestedCategory: string | null;
  suggestedVisibility: DocumentVisibility | null;
  supersedes: LibraryReference | null;
  supersededBy: LibraryReference | null;
  reviewedBy: string | null;
  reviewedAt: string | null;
  allowedVisibilities: DocumentVisibility[];
  aiConversion: boolean;
  /** Pages the conversion found no text on. */
  emptyPages: number[];
}

export interface LibraryPage {
  pageNumber: number;
  markdown: string;
  version: number;
  editedAt: string | null;
  editedBy: string | null;
}

export interface LibraryPatch {
  title?: string;
  category?: string;
  authority?: string;
  visibility?: DocumentVisibility;
  effectiveDate?: string;
  summary?: string | null;
  supersedesDocumentId?: string | null;
}

export type StepOutcome = 'Progress' | 'Done' | 'Failed' | 'Busy' | 'NotQueued';

export interface WordGroup {
  id: string;
  terms: string[];
}

export interface DocumentHit {
  documentId: string;
  number: number;
  pageNumber: number;
  communityId: string;
  communityName: string;
  title: string;
  reviewStatus: 'Draft' | 'Reviewed';
  snippet: { text: string; match: boolean }[];
}

@Injectable({ providedIn: 'root' })
export class LibraryService {
  private http = inject(HttpClient);
  private readonly base = environment.apiBaseUrl;

  list(communityId: string, opts: { filter?: LibraryFilter; limit?: number; offset?: number } = {}): Promise<LibraryList> {
    let params = new HttpParams().set('limit', opts.limit ?? 25).set('offset', opts.offset ?? 0);
    if (opts.filter && opts.filter !== 'all') params = params.set('filter', opts.filter);
    return firstValueFrom(this.http.get<LibraryList>(this.url(communityId), { params }));
  }

  add(communityId: string, file: File, fields: { title: string; category: string; visibility: DocumentVisibility }): Promise<LibraryDocument> {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('category', fields.category);
    form.append('visibility', fields.visibility);
    if (fields.title.trim()) form.append('title', fields.title.trim());
    return firstValueFrom(this.http.post<LibraryDocument>(this.url(communityId), form));
  }

  get(communityId: string, id: string): Promise<LibraryDetail> {
    return firstValueFrom(this.http.get<LibraryDetail>(this.url(communityId, id)));
  }

  update(communityId: string, id: string, patch: LibraryPatch): Promise<LibraryDetail> {
    return firstValueFrom(this.http.patch<LibraryDetail>(this.url(communityId, id), patch));
  }

  remove(communityId: string, id: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(this.url(communityId, id)));
  }

  setReviewed(communityId: string, id: string, reviewed: boolean): Promise<LibraryDetail> {
    return firstValueFrom(this.http.put<LibraryDetail>(`${this.url(communityId, id)}/review`, { reviewed }));
  }

  /** The PDF through the API: the browser may not fetch the storage origin (CSP). */
  file(communityId: string, id: string): Promise<ArrayBuffer> {
    return firstValueFrom(this.http.get(`${this.url(communityId, id)}/file`, { responseType: 'arraybuffer' }));
  }

  /** One page's text, or null while it isn't converted. */
  async page(communityId: string, id: string, pageNumber: number): Promise<LibraryPage | null> {
    const params = new HttpParams().set('limit', 1).set('offset', pageNumber - 1);
    const res = await firstValueFrom(this.http.get<Paged<LibraryPage>>(`${this.url(communityId, id)}/pages`, { params }));
    return res.items.find(p => p.pageNumber === pageNumber) ?? null;
  }

  savePage(communityId: string, id: string, page: { pageNumber: number; markdown: string; version: number }): Promise<LibraryPage> {
    return firstValueFrom(this.http.put<LibraryPage>(
      `${this.url(communityId, id)}/pages/${page.pageNumber}`, { markdown: page.markdown, version: page.version }));
  }

  requestConversion(communityId: string, id: string, startOver = false): Promise<LibraryDetail> {
    return firstValueFrom(this.http.post<LibraryDetail>(`${this.url(communityId, id)}/conversion`, { startOver }));
  }

  /** Converts the next few pages. The open page calls it until the document is done. */
  step(communityId: string, id: string): Promise<{ outcome: StepOutcome; document: LibraryDocument }> {
    return firstValueFrom(this.http.post<{ outcome: StepOutcome; document: LibraryDocument }>(
      `${this.url(communityId, id)}/conversion/steps`, null));
  }

  /** Every document of the community, for choosing one. */
  references(communityId: string): Promise<LibraryReference[]> {
    return this.all<LibraryDocument>(this.url(communityId))
      .then(items => items.map(({ id, number, title }) => ({ id, number, title })));
  }

  wordGroups(communityId: string): Promise<WordGroup[]> {
    return this.all<WordGroup>(this.wordsUrl(communityId));
  }

  addWordGroup(communityId: string, terms: string[]): Promise<WordGroup> {
    return firstValueFrom(this.http.post<WordGroup>(this.wordsUrl(communityId), { terms }));
  }

  removeWordGroup(communityId: string, groupId: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(`${this.wordsUrl(communityId)}/${groupId}`));
  }

  /** Searches inside every document the signed-in person may read. A POST, because traces and proxies record addresses. */
  search(q: string, opts: { community?: string; limit?: number; offset?: number } = {}): Promise<Paged<DocumentHit>> {
    return firstValueFrom(this.http.post<Paged<DocumentHit>>(`${this.base}/documents/search`,
      { q, community: opts.community, limit: opts.limit ?? 8, offset: opts.offset ?? 0 }));
  }

  /** A short-lived link to the PDF; `reference` is a citation id such as `D12` or a document id. */
  async link(reference: string, pageNumber?: number): Promise<string> {
    const res = await firstValueFrom(this.http.get<{ url: string }>(`${this.base}/documents/${encodeURIComponent(reference)}/link`));
    return pageNumber ? `${res.url}#page=${pageNumber}` : res.url;
  }

  private async all<T>(url: string): Promise<T[]> {
    const items: T[] = [];
    for (;;) {
      const params = new HttpParams().set('limit', 100).set('offset', items.length);
      const page = await firstValueFrom(this.http.get<Paged<T>>(url, { params }));
      items.push(...page.items);
      if (!page.items.length || items.length >= page.total) return items;
    }
  }

  private url(communityId: string, documentId?: string): string {
    const base = `${this.base}/communities/${communityId}/library`;
    return documentId ? `${base}/${documentId}` : base;
  }

  private wordsUrl(communityId: string): string {
    return `${this.base}/communities/${communityId}/library-words`;
  }
}
