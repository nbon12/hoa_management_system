import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';

/** An AI app this person connected. `host` is the site it connects through, or null for an app on their own computer. */
export interface AiConnection {
  id: string;
  name: string;
  host: string | null;
  connectedAt: string;
  lastUsedAt: string | null;
}

export interface AiConnections {
  enabled: boolean;
  /** The address to paste into the AI app; null when connections are switched off. */
  serverUrl: string | null;
  items: AiConnection[];
  total: number;
}

/** The sign-in request an AI app sent this person here with, as it came in the address. */
export interface AccessRequest {
  clientId: string | null;
  redirectUri: string | null;
  responseType: string | null;
  codeChallenge: string | null;
  codeChallengeMethod: string | null;
  scope: string | null;
  resource: string | null;
  state: string | null;
}

export interface AccessPreview {
  clientName: string;
  /** The site that will receive the access. */
  sentTo: string;
  isLocalApp: boolean;
  communities: { name: string; level: 'Owner' | 'Board' | 'Manager' }[];
}

/** 034: the AI apps connected to this account, and the requests to connect one. */
@Injectable({ providedIn: 'root' })
export class AiConnectionService {
  private http = inject(HttpClient);
  private base = `${environment.apiBaseUrl}/ai-connections`;

  list(): Promise<AiConnections> {
    return firstValueFrom(this.http.get<AiConnections>(this.base, { params: { limit: 100, offset: 0 } }));
  }

  disconnect(id: string): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${this.base}/${id}`));
  }

  check(request: AccessRequest): Promise<AccessPreview> {
    return firstValueFrom(this.http.post<AccessPreview>(`${this.base}/requests/check`, request));
  }

  /** Allows or refuses the request. Resolves to the address that takes the person back to the AI app. */
  async answer(request: AccessRequest, allow: boolean): Promise<string> {
    const res = await firstValueFrom(this.http.post<{ redirectUrl: string }>(`${this.base}/requests/answer`, { ...request, allow }));
    return res.redirectUrl;
  }
}
