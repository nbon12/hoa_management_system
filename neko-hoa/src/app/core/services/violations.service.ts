import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ViolationCategory, ViolationStatus } from '../models';
import { Paged } from './board.service';

// 041: data layer for violations, for the people who run a community and for the residents of a home
// (specs/041-violations-management/contracts/violations.md). Every route is authorized on the server.

export type ViolationEntryKind = 'recorded' | 'message' | 'fixByChanged' | 'closed' | 'reopened' | 'replied';
export type OwnerEmailState = 'sent' | 'waiting' | 'failed' | 'noAddress';

export interface ViolationRow {
  id: string;
  title: string;
  category: ViolationCategory;
  address: string;
  ownerName: string;
  status: ViolationStatus;
  overdue: boolean;
  ownerSaysFixed: boolean;
  /** Days in the community, `2027-01-15`. */
  fixBy: string | null;
  recordedOn: string;
  lastEntry: { kind: ViolationEntryKind; at: string } | null;
}

export interface ViolationsPage extends Paged<ViolationRow> {
  counts: Record<'open' | 'overdue' | 'saysFixed' | 'closed' | 'all', number>;
  canManage: boolean;
  timeZoneId: string;
}

export interface ViolationEntry {
  id: string;
  kind: ViolationEntryKind;
  authorName: string;
  at: string;
  text: string | null;
  previousFixBy: string | null;
  fixBy: string | null;
  saysFixed: boolean | null;
  /** What became of the email to the owner. Null on replies, and always for residents. */
  email: OwnerEmailState | null;
}

export interface ViolationPhoto {
  id: string;
  entryId: string;
  addedBy: string;
  at: string;
}

export interface ViolationDetail extends Omit<ViolationRow, 'lastEntry'> {
  version: number;
  ruleCited: string | null;
  description: string | null;
  closedOn: string | null;
  canManage: boolean;
  /** Newest first. */
  entries: ViolationEntry[];
  /** Oldest first. */
  photos: ViolationPhoto[];
  timeZoneId: string;
}

export interface ViolationsQuery {
  search?: string;
  filter?: string;
  sort?: string;
  dir?: string;
  offset?: number;
}

/** `id` is made when the form opens, so that a request sent twice records one violation. */
export type NewViolation = Record<'id' | 'homeId' | 'category' | 'title' | 'ruleCited' | 'description' | 'fixBy', string>;

/** One violation in a resident's own list. */
export interface MyViolation {
  id: string;
  title: string;
  category: ViolationCategory;
  status: 'Open' | 'Closed';
  overdue: boolean;
  dueDate: string | null;
}
export interface MyViolationsPage { items: MyViolation[]; totalCount: number; openCount: number; closedCount: number }

/** `id` is made when the form opens, so that a reply sent twice is added once. */
export interface ViolationReply { id: string; message: string; fixed: boolean }

export type ViolationAction = 'messages' | 'fix-by' | 'close' | 'reopen';

@Injectable({ providedIn: 'root' })
export class ViolationsService {
  private http = inject(HttpClient);

  private url(communityId: string, path = ''): string {
    return `${environment.apiBaseUrl}/communities/${encodeURIComponent(communityId)}/violations${path}`;
  }

  list(communityId: string, query: ViolationsQuery = {}): Promise<ViolationsPage> {
    let params = new HttpParams().set('limit', '25').set('offset', String(query.offset ?? 0));
    for (const key of ['search', 'filter', 'sort', 'dir'] as const) {
      const value = query[key]?.trim();
      if (value) params = params.set(key, value);
    }
    return firstValueFrom(this.http.get<ViolationsPage>(this.url(communityId), { params }));
  }

  get(communityId: string, id: string): Promise<ViolationDetail> {
    return firstValueFrom(this.http.get<ViolationDetail>(this.url(communityId, `/${encodeURIComponent(id)}`)));
  }

  record(communityId: string, violation: NewViolation, photos: readonly File[]): Promise<ViolationDetail> {
    return firstValueFrom(this.http.post<ViolationDetail>(this.url(communityId), formWith(violation, photos)));
  }

  act(communityId: string, id: string, action: ViolationAction, body: object): Promise<ViolationDetail> {
    return firstValueFrom(this.http.post<ViolationDetail>(this.url(communityId, `/${encodeURIComponent(id)}/${action}`), body));
  }

  /**
   * A photo as a `data:` address. The app's content policy takes images only from itself and from there, and
   * an `<img>` can't send the sign-in that the server asks for.
   */
  photo(communityId: string, id: string, photoId: string): Promise<string> {
    return this.picture(this.url(communityId, `/${encodeURIComponent(id)}/photos/${encodeURIComponent(photoId)}`));
  }

  // ── For residents, about their own homes ───────────────────────────────────

  private mineUrl(path = ''): string {
    return `${environment.apiBaseUrl}/community/violations${path}`;
  }

  mine(status: 'open' | 'closed' | 'all', offset = 0): Promise<MyViolationsPage> {
    let params = new HttpParams().set('limit', '25').set('offset', String(offset));
    if (status !== 'all') params = params.set('status', status);
    return firstValueFrom(this.http.get<MyViolationsPage>(this.mineUrl(), { params }));
  }

  getMine(id: string): Promise<ViolationDetail> {
    return firstValueFrom(this.http.get<ViolationDetail>(this.mineUrl(`/${encodeURIComponent(id)}`)));
  }

  reply(id: string, reply: ViolationReply, photos: readonly File[]): Promise<ViolationDetail> {
    return firstValueFrom(this.http.post<ViolationDetail>(this.mineUrl(`/${encodeURIComponent(id)}/replies`), formWith(reply, photos)));
  }

  myPhoto(id: string, photoId: string): Promise<string> {
    return this.picture(this.mineUrl(`/${encodeURIComponent(id)}/photos/${encodeURIComponent(photoId)}`));
  }

  private async picture(url: string): Promise<string> {
    return asDataUrl(await firstValueFrom(this.http.get(url, { responseType: 'blob' })));
  }
}

function formWith(fields: object, photos: readonly File[]): FormData {
  const form = new FormData();
  for (const [key, value] of Object.entries(fields)) form.append(key, String(value));
  for (const photo of photos) form.append('photos', photo, photo.name);
  return form;
}

function asDataUrl(blob: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result as string);
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(blob);
  });
}
