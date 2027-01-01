import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ImportCheck } from '../../shared/patterns/file-import.component';
import { Paged } from './board.service';

// 038: data layer for a community's homes (specs/038-properties-and-owners/contracts/homes.md).
// Every route is authorized on the server. `canWrite` drives the UI only.

export type HomeAccess = 'HasAccess' | 'Invited' | 'InvitationExpired' | 'NoResident';
export type HomesFilter = 'current' | 'noResident' | 'invited' | 'retired';

export interface Home {
  homeId: string;
  accountNumber: string;
  address: string;
  city: string;
  state: string;
  zip: string;
  ownerName: string;
  secondOwner: string | null;
  ownerEmail: string | null;
  monthlyDues: number;
  dueDay: number;
  retired: boolean;
  access: HomeAccess;
}

export interface HomesPage extends Paged<Home> {
  counts: Record<HomesFilter, number>;
  canWrite: boolean;
}

export interface HomesQuery {
  search?: string;
  filter?: string;
  sort?: string;
  dir?: string;
  offset?: number;
}

export interface HomeDetail {
  home: Home;
  canWrite: boolean;
  /** Null when this person may not see association financial data. */
  balance: number | null;
  autopay: boolean;
  openInvitations: number;
  /** False until the community is Active: an invitation then waits. */
  sendsNow: boolean;
}

/** Who "Invite owners" would reach. */
export interface OwnerInvitationsPreview {
  ready: number;
  noEmail: number;
  sendsNow: boolean;
}

export interface OwnerLeftOut {
  homeId: string;
  address: string;
  reason: string;
}

export interface OwnerInvitationsResult {
  invited: number;
  leftOut: OwnerLeftOut[];
  /** Send it as `after` for the next homes. Null at the end. */
  next: string | null;
}

/** In an edit, a field left out isn't changed, and "" clears an optional one. */
export type HomeFields = Partial<Record<'address' | 'city' | 'state' | 'zip' | 'ownerName' | 'secondOwner' | 'ownerEmail', string>
  & Record<'monthlyDues' | 'dueDay', number | null>>;

function formWith(file: File): FormData {
  const form = new FormData();
  form.append('file', file, file.name);
  return form;
}

@Injectable({ providedIn: 'root' })
export class HomesService {
  private http = inject(HttpClient);

  private url(communityId: string, path = ''): string {
    return `${environment.apiBaseUrl}/communities/${encodeURIComponent(communityId)}/homes${path}`;
  }

  list(communityId: string, query: HomesQuery = {}): Promise<HomesPage> {
    let params = new HttpParams().set('limit', '25').set('offset', String(query.offset ?? 0));
    for (const key of ['search', 'filter', 'sort', 'dir'] as const) {
      const value = query[key]?.trim();
      if (value) params = params.set(key, value);
    }
    return firstValueFrom(this.http.get<HomesPage>(this.url(communityId), { params }));
  }

  get(communityId: string, homeId: string): Promise<HomeDetail> {
    return firstValueFrom(this.http.get<HomeDetail>(this.url(communityId, `/${encodeURIComponent(homeId)}`)));
  }

  add(communityId: string, fields: HomeFields): Promise<Home> {
    return firstValueFrom(this.http.post<Home>(this.url(communityId), fields));
  }

  edit(communityId: string, homeId: string, fields: HomeFields): Promise<Home> {
    return firstValueFrom(this.http.patch<Home>(this.url(communityId, `/${encodeURIComponent(homeId)}`), fields));
  }

  /** Ends its dues, autopay and open invitations. Its history stays. */
  retire(communityId: string, homeId: string): Promise<Home> {
    return firstValueFrom(this.http.post<Home>(this.url(communityId, `/${encodeURIComponent(homeId)}/retire`), {}));
  }

  bringBack(communityId: string, homeId: string): Promise<Home> {
    return firstValueFrom(this.http.post<Home>(this.url(communityId, `/${encodeURIComponent(homeId)}/restore`), {}));
  }

  ownerInvitations(communityId: string): Promise<OwnerInvitationsPreview> {
    return firstValueFrom(this.http.get<OwnerInvitationsPreview>(this.url(communityId, '/owner-invitations')));
  }

  /** Invites the owners of up to 50 homes. */
  inviteOwners(communityId: string, after: string | null): Promise<OwnerInvitationsResult> {
    return firstValueFrom(this.http.post<OwnerInvitationsResult>(this.url(communityId, '/owner-invitations'), { after }));
  }

  /** What the file would add, or what is wrong with it. Saves nothing. */
  checkFile(communityId: string, file: File): Promise<ImportCheck> {
    return firstValueFrom(this.http.post<ImportCheck>(this.url(communityId, '/import/check'), formWith(file)));
  }

  /** Saves every home in the file. With any problem, a 422 `IMPORT_HAS_ERRORS` carries the new `check`, and nothing is saved. */
  importFile(communityId: string, file: File): Promise<{ added: number }> {
    return firstValueFrom(this.http.post<{ added: number }>(this.url(communityId, '/import'), formWith(file)));
  }
}
