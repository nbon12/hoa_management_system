import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpEventType } from '@angular/common/http';
import { Observable, catchError, concatMap, firstValueFrom, from, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';

// 035: the portal's document chat (HOAManagementCompany/Features/DocumentChat). The browser keeps the
// conversation and sends it with each question; the server stores none of it.

export type ChatBlock = 'Unavailable' | 'OwnersNotIncluded' | 'PersonLimit' | 'CommunityLimit';

export interface ChatState {
  available: boolean;
  blocked: ChatBlock | null;
  leftToday: number;
  resetsAt: string;
  canManage: boolean;
  /** The last three are only for people who may change the setting. */
  ownersCanAsk: boolean | null;
  usedThisMonth: number | null;
  monthlyLimit: number | null;
}

export interface ChatTurn {
  question: string;
  answer: string;
}

export type ChatEvent =
  /** The AI is looking something up. Text before it was a remark, not the answer. */
  | { type: 'lookup'; tool: string; detail: string | null }
  | { type: 'text'; text: string }
  | { type: 'done'; leftToday: number; cutShort: boolean; historyShortened: boolean }
  | { type: 'problem'; code: string; message: string };

/** The complete events in `text` from `start`, and where the next one begins. */
export function readEvents(text: string, start: number): { events: ChatEvent[]; next: number } {
  const events: ChatEvent[] = [];
  let next = start;
  for (let end = text.indexOf('\n\n', next); end >= 0; end = text.indexOf('\n\n', next)) {
    const [name, data] = text.slice(next, end).split('\n');
    // A comment (": waiting") only keeps the connection open.
    if (data) events.push({ type: name.replace(/^event: /, ''), ...JSON.parse(data.replace(/^data: /, '')) });
    next = end + 2;
  }
  return { events, next };
}

@Injectable({ providedIn: 'root' })
export class DocumentChatService {
  private http = inject(HttpClient);

  state(communityId: string): Promise<ChatState> {
    return firstValueFrom(this.http.get<ChatState>(this.url(communityId)));
  }

  letOwnersAsk(communityId: string, enabled: boolean): Promise<ChatState> {
    return firstValueFrom(this.http.put<ChatState>(`${this.url(communityId)}/owners`, { enabled }));
  }

  /** Emits as the answer arrives. Unsubscribing stops it, on the server too. */
  ask(communityId: string, question: string, history: ChatTurn[]): Observable<ChatEvent> {
    let next = 0;
    return this.http.post(this.url(communityId), { question, history }, { observe: 'events', reportProgress: true, responseType: 'text' }).pipe(
      concatMap(event => {
        const text = event.type === HttpEventType.DownloadProgress ? (event as { partialText?: string }).partialText
          : event.type === HttpEventType.Response ? event.body : null;
        const read = readEvents(text ?? '', next);
        if (text) next = read.next;
        return from(read.events);
      }),
      // The answer is read as text, so a refusal's JSON body arrives as text too.
      catchError((e: HttpErrorResponse) => throwError(() => new HttpErrorResponse({ status: e.status, statusText: e.statusText, url: e.url ?? undefined, error: parsed(e.error) }))),
    );
  }

  private url(communityId: string): string {
    return `${environment.apiBaseUrl}/communities/${communityId}/document-chat`;
  }
}

function parsed(body: unknown): unknown {
  if (typeof body !== 'string') return body;
  try { return JSON.parse(body); } catch { return null; }
}
