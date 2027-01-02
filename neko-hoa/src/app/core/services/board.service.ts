import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';

// 025: thin data layer for the board-side endpoints (contracts/board-access.md).
// Authorization is server-side; these calls carry no client-derived scope.

export interface Paged<T> {
  items: T[];
  total: number;
  limit: number;
  offset: number;
}

export interface MyCommunity {
  id: string;
  communityName: string;
  role: string;
  status: string;
}

/** The sections of Community Home that show numbers. The names are the API's. */
export type MetricSurface = 'CommunityHomeHero' | 'CommunityMetrics' | 'WorkProcessed';

/** One number of Community Home (025 FR-029, 044). The server decides everything it says. */
export interface MetricDescriptor {
  id: string;
  label: string;
  definitionText: string;
  value: string;
  detail: string | null;
  /** "Watch" isn't used yet. */
  status: 'Ok' | 'Watch' | 'Unavailable';
  emphasis: string;
  /** Where the records behind it are, inside the app. */
  link: { label: string; path: string } | null;
}

/** What a community is (044 US3). */
export interface CommunityOverview {
  id: string;
  communityName: string;
  legalName: string | null;
  county: string | null;
  formationDate: string | null;
  managementStartDate: string | null;
  description: string | null;
  status: string;
  homes: number;
  retiredHomes: number;
}

@Injectable({ providedIn: 'root' })
export class BoardService {
  private http = inject(HttpClient);
  private readonly base = environment.apiBaseUrl;

  async getMyCommunities(limit = 25, offset = 0): Promise<Paged<MyCommunity>> {
    const params = new HttpParams().set('limit', String(limit)).set('offset', String(offset));
    return firstValueFrom(
      this.http.get<Paged<MyCommunity>>(`${this.base}/me/communities`, { params }));
  }

  async getMetrics(communityId: string, surface: MetricSurface, limit = 25, offset = 0): Promise<Paged<MetricDescriptor>> {
    const params = new HttpParams()
      .set('communityId', communityId)
      .set('surface', surface)
      .set('limit', String(limit))
      .set('offset', String(offset));
    return firstValueFrom(
      this.http.get<Paged<MetricDescriptor>>(`${this.base}/board/metrics`, { params }));
  }

  getOverview(communityId: string): Promise<CommunityOverview> {
    return firstValueFrom(this.http.get<CommunityOverview>(`${this.base}/communities/${communityId}/overview`));
  }
}
