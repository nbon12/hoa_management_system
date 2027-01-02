import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';

// specs/043-notification-settings/contracts/notification-settings.md

/** What a switch is about: a community, a home or the management company. */
export interface NotificationChoice {
  type: string;
  placeId: string;
  on: boolean;
}

export interface NotificationItem extends NotificationChoice {
  label: string;
  description: string;
}

/** The failed-payment alerts of one home, which everyone who lives there shares. */
export interface HomeAlerts {
  homeId: string;
  address: string;
  ownerEmail: string;
  emailOn: boolean;
  textOn: boolean;
  phone: string | null;
}

export interface NotificationGroup {
  audience: 'resident' | 'board' | 'manager' | 'company';
  placeId: string;
  place: string;
  items: NotificationItem[];
  homes: HomeAlerts[];
}

export interface NotificationSettings {
  email: string;
  groups: NotificationGroup[];
  alwaysOn: { label: string; reason: string }[];
}

/** 043: which emails the signed-in person gets. */
@Injectable({ providedIn: 'root' })
export class NotificationSettingsService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/account/notifications`;

  load(): Promise<NotificationSettings> {
    return firstValueFrom(this.http.get<NotificationSettings>(this.url));
  }

  set(choice: NotificationChoice): Promise<NotificationChoice> {
    return firstValueFrom(this.http.put<NotificationChoice>(this.url, { type: choice.type, placeId: choice.placeId, on: choice.on }));
  }

  /** Only what changes here: a STOP reply may have turned texts off since the page was opened (006 US3-AS9). */
  async setTexts(homeId: string, on: boolean, phone: string | null): Promise<{ on: boolean; phone: string | null }> {
    const saved = await firstValueFrom(this.http.put<{ smsOptIn: boolean; alertPhone: string | null }>(
      `${environment.apiBaseUrl}/payments/alert-preferences`, { smsOptIn: on, alertPhone: phone }, { params: new HttpParams().set('homeId', homeId) }));
    return { on: saved.smsOptIn, phone: saved.alertPhone };
  }
}
