import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { Paged } from './board.service';
import { DocumentVisibility } from './library.service';

// 036: who maintains, pays for and insures what (HOAManagementCompany/Features/Board/Responsibilities).
// The server decides who may see, change and accept a row.

export type ResponsibilityStatus = 'Proposed' | 'Accepted' | 'Rejected';
export type Party = 'Community' | 'Owner' | 'City' | 'Utility' | 'Unknown';
export type Confidence = 'Confirmed' | 'Documented' | 'Operational' | 'Conflict';

export interface PartyValue {
  party: Party;
  /** Which association, with Community. Null when the documents don't say. */
  communityId: string | null;
}

export interface ResponsibilitySource {
  documentId: string;
  /** `D12` in citations. */
  number: number;
  title: string;
  pageNumber: number;
  section: string | null;
  excerpt: string | null;
}

export interface Responsibility {
  id: string;
  item: string;
  aliases: string[];
  maintains: PartyValue & { label: string };
  pays: PartyValue & { label: string };
  insures: PartyValue & { label: string };
  confidence: Confidence;
  notes: string | null;
  visibility: DocumentVisibility;
  status: ResponsibilityStatus;
  /** Proposed by the AI. */
  drafted: boolean;
  decidedBy: string | null;
  decidedAt: string | null;
  version: number;
  sources: ResponsibilitySource[];
}

export interface ResponsibilityList extends Paged<Responsibility> {
  counts: { proposed: number; accepted: number; rejected: number };
  /** The caller is a board member here. */
  canDecide: boolean;
  draftingAvailable: boolean;
  /** This association first, then its master and sub-associations. */
  associations: { id: string; name: string }[];
  allowedVisibilities: DocumentVisibility[];
}

export interface ResponsibilityInput {
  item: string;
  aliases: string[];
  maintains: PartyValue;
  pays: PartyValue;
  insures: PartyValue;
  confidence: Confidence;
  notes: string;
  visibility: DocumentVisibility;
  sources: { documentId: string; pageNumber: number; section: string | null }[];
}

/** A document a row may cite. `association` names the master when the document is its. */
export interface CitableDocument {
  id: string;
  number: number;
  title: string;
  association: string | null;
}

export interface DraftResult {
  added: number;
  alreadyListed: number;
  pagesRead: number;
  pagesLeft: number;
  /** Rows already on the list that the document adds to or contradicts. They aren't changed. */
  differing: { item: string; pages: number[] }[];
}

@Injectable({ providedIn: 'root' })
export class ResponsibilityService {
  private http = inject(HttpClient);

  list(communityId: string, opts: { status: ResponsibilityStatus; limit: number; offset: number }): Promise<ResponsibilityList> {
    const params = new HttpParams().set('status', opts.status).set('limit', opts.limit).set('offset', opts.offset);
    return firstValueFrom(this.http.get<ResponsibilityList>(this.url(communityId), { params }));
  }

  /** Every document a row may cite: this association's and its master's. */
  async documents(communityId: string): Promise<CitableDocument[]> {
    const items: CitableDocument[] = [];
    for (;;) {
      const params = new HttpParams().set('limit', 100).set('offset', items.length);
      const page = await firstValueFrom(this.http.get<Paged<CitableDocument>>(`${this.url(communityId)}/documents`, { params }));
      items.push(...page.items);
      if (!page.items.length || items.length >= page.total) return items;
    }
  }

  /** Adds a row, or replaces `existing`. */
  save(communityId: string, input: ResponsibilityInput, existing?: Responsibility | null): Promise<Responsibility> {
    return firstValueFrom(existing
      ? this.http.put<Responsibility>(`${this.url(communityId)}/${existing.id}`, { ...input, version: existing.version })
      : this.http.post<Responsibility>(this.url(communityId), input));
  }

  decide(communityId: string, row: Responsibility, accept: boolean): Promise<Responsibility> {
    return firstValueFrom(this.http.post<Responsibility>(`${this.url(communityId)}/${row.id}/decision`, { accept, version: row.version }));
  }

  /** Has the AI propose rows from one document. Takes up to a few minutes. */
  draft(communityId: string, documentId: string): Promise<DraftResult> {
    return firstValueFrom(this.http.post<DraftResult>(`${this.url(communityId)}/drafts`, { documentId }));
  }

  private url(communityId: string): string {
    return `${environment.apiBaseUrl}/communities/${communityId}/responsibilities`;
  }
}
