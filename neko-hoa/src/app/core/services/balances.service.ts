import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { Paged } from './board.service';

// 039: what homes owe, a home's ledger, and manual entries (specs/039-assessments-and-charges/contracts/dues.md).
// Every route is authorized and checked on the server. `canWrite` and `canUndo` drive the UI only.

export type BalancesFilter = 'owes' | 'paid' | 'credit' | 'all';

export interface BalanceRow {
  homeId: string;
  address: string;
  ownerName: string;
  retired: boolean;
  /** Below zero the home is in credit. */
  balance: number;
  lastPayment: string | null;
  oldestUnpaid: string | null;
}

export interface BalancesPage extends Paged<BalanceRow> {
  counts: Record<BalancesFilter, number>;
  totalOwed: number;
}

export interface BalancesQuery {
  search?: string;
  filter?: string;
  sort?: string;
  dir?: string;
  offset?: number;
}

export interface LedgerEntry {
  id: string;
  date: string;
  description: string;
  type: string;
  charge: number;
  payment: number;
  balance: number;
  source: 'automatic' | 'online' | 'person';
  enteredBy: string | null;
  reason: string | null;
  undoes: string | null;
  undoneBy: string | null;
  canUndo: boolean;
}

export interface HomeLedger extends Paged<LedgerEntry> {
  homeId: string;
  address: string;
  ownerName: string;
  retired: boolean;
  balance: number;
  nextDues: { date: string; amount: number } | null;
  canWrite: boolean;
}

/** `id` is made when the form opens: sending the same entry again adds it once. */
export type NewEntry =
  | { kind: 'charge' | 'credit'; id: string; amount: number; description: string; reason: string }
  | { kind: 'check'; id: string; amount: number; checkNumber: string; receivedOn: string };

export interface EntryResult {
  entryId: string;
  balance: number;
}

@Injectable({ providedIn: 'root' })
export class BalancesService {
  private http = inject(HttpClient);

  private url(communityId: string, ...rest: string[]): string {
    return [`${environment.apiBaseUrl}/communities`, encodeURIComponent(communityId), 'balances', ...rest.map(encodeURIComponent)].join('/');
  }

  list(communityId: string, query: BalancesQuery = {}): Promise<BalancesPage> {
    let params = new HttpParams().set('limit', '25').set('offset', String(query.offset ?? 0));
    for (const key of ['search', 'filter', 'sort', 'dir'] as const) {
      const value = query[key]?.trim();
      if (value) params = params.set(key, value);
    }
    return firstValueFrom(this.http.get<BalancesPage>(this.url(communityId), { params }));
  }

  ledger(communityId: string, homeId: string, offset = 0): Promise<HomeLedger> {
    return firstValueFrom(this.http.get<HomeLedger>(this.url(communityId, homeId), { params: { limit: 25, offset } }));
  }

  add(communityId: string, homeId: string, entry: NewEntry): Promise<EntryResult> {
    const { kind, ...body } = entry;
    return firstValueFrom(this.http.post<EntryResult>(this.url(communityId, homeId, `${kind}s`), body));
  }

  /** Adds the opposite of an entry. Nothing is changed or deleted. */
  undo(communityId: string, homeId: string, entryId: string, body: { id: string; reason: string }): Promise<EntryResult> {
    return firstValueFrom(this.http.post<EntryResult>(this.url(communityId, homeId, 'entries', entryId, 'undo'), body));
  }
}
