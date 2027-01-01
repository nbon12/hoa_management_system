import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';

// 039: a community's late fee rule (specs/039-assessments-and-charges/contracts/dues.md). The server
// authorizes and checks everything; `canWrite` drives the UI only.

export interface LateFee {
  enabled: boolean;
  /** What was last set, also while it is off. Null when it was never set. */
  amount: number | null;
  days: number | null;
  /** The first charge date it covers. Null when it is off. */
  appliesFrom: string | null;
  /** The first day from now on that one can be charged. Null when it is off, or nobody is charged dues. */
  firstPossible: string | null;
}

export interface DuesSettings {
  lateFee: LateFee;
  /** Current homes with dues. */
  homes: number;
  monthlyTotal: number;
  canWrite: boolean;
}

@Injectable({ providedIn: 'root' })
export class DuesService {
  private http = inject(HttpClient);

  private url(communityId: string): string {
    return `${environment.apiBaseUrl}/communities/${encodeURIComponent(communityId)}/dues`;
  }

  get(communityId: string): Promise<DuesSettings> {
    return firstValueFrom(this.http.get<DuesSettings>(this.url(communityId)));
  }

  save(communityId: string, rule: { enabled: boolean; amount: number | null; days: number | null }): Promise<DuesSettings> {
    return firstValueFrom(this.http.put<DuesSettings>(this.url(communityId), rule));
  }
}
