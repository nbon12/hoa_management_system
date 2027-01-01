import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';

/** Why a link doesn't work (specs/042-account-recovery/contracts/account-recovery.md). */
export type BrokenLink = 'used' | 'expired' | 'unknown';

const BROKEN: Record<string, BrokenLink> = {
  RESET_LINK_USED: 'used', RESET_LINK_EXPIRED: 'expired', RESET_LINK_INVALID: 'unknown',
};

/** The reason when a request was refused because of its link, and otherwise null. */
export function brokenLinkOf(err: unknown): BrokenLink | null {
  const body = (err as HttpErrorResponse | null)?.error as { code?: string } | null | undefined;
  return BROKEN[body?.code ?? ''] ?? null;
}

/** 042: ask for a link by email, and choose a new password with it. A link's token only travels in request bodies. */
@Injectable({ providedIn: 'root' })
export class AccountRecoveryService {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiBaseUrl}/account/password-reset`;

  /** Succeeds for every address, with or without an account. */
  async requestLink(email: string): Promise<void> {
    await firstValueFrom(this.http.post(`${this.base}/request`, { email }));
  }

  /** The address whose password a working link changes. */
  async checkLink(token: string): Promise<string> {
    return (await firstValueFrom(this.http.post<{ email: string }>(`${this.base}/check`, { token }))).email;
  }

  async reset(token: string, newPassword: string): Promise<void> {
    await firstValueFrom(this.http.post(this.base, { token, newPassword }, { withCredentials: true }));
  }
}
