import { Injectable } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { dayInZone } from '../../shared/date-format';
import {
  Announcement, AnnouncementCategory,
  Poll, Violation, ViolationStatus, ViolationCategory,
  CalendarEvent, EventCategory,
  HOADocument, DocumentCategory,
} from '../models';

// ── Paginated API response wrapper ──────────────────────────────────────────
/** Most pages fetched in one load (100 rows each). */
const PAGE_CAP = 20;

// 019-C FR-C2: lists take limit/offset (max 100); page/pageSize are deprecated aliases.
interface ApiPage<T> { items: T[]; totalCount: number; limit: number; offset: number; page: number; pageSize: number; }

interface ApiAnnouncement {
  id: string; title: string; body: string; category: string;
  publishedAt: string; pinned: boolean; authorName: string; timeZoneId: string;
}

interface ApiPoll {
  id: string;
  question: string;
  closingLabel: string;
  totalVotes: number;
  options: { optionIndex: number; optionText: string; voteCount: number; percentage: number }[];
}

interface ApiViolation {
  id: string; title: string; description: string | null;
  category: string; status: string;
  issuedDate: string; resolvedDate: string | null; dueDate: string | null;
  fineAmount: number | null;
}

interface ApiEvent {
  id: string; title: string; description: string | null;
  eventDate: string; location: string | null; category: string;
  rsvpEnabled: boolean; rsvpCount: number; timeZoneId: string; attending: boolean | null;
}

interface ApiDocument {
  id: string; name: string; category: string; effectiveDate: string;
  fileSizeLabel: string; pinned: boolean;
}

@Injectable({ providedIn: 'root' })
export class CommunityService {
  private readonly base = environment.apiBaseUrl;

  constructor(private http: HttpClient) {}

  // ── Announcements ─────────────────────────────────────────────────────────

  async getAnnouncements(category?: AnnouncementCategory): Promise<Announcement[]> {
    return (await this.all<ApiAnnouncement>('announcements', category)).map(a => this._mapAnnouncement(a));
  }

  async getPoll(): Promise<Poll | null> {
    try {
      const p = await firstValueFrom(
        this.http.get<ApiPoll>(`${this.base}/community/poll`)
      );
      return {
        question:    p.question,
        options:     p.options.map(o => ({ label: o.optionText, percent: Math.round(Number(o.percentage)) })),
        totalVotes:  p.totalVotes,
        closesLabel: p.closingLabel,
      };
    } catch { return null; }
  }

  // ── Violations ────────────────────────────────────────────────────────────

  async getViolations(status?: 'open' | 'closed'): Promise<Violation[]> {
    let params = new HttpParams().set('limit', '100');
    if (status) params = params.set('status', status);
    const res = await firstValueFrom(
      this.http.get<ApiPage<ApiViolation>>(`${this.base}/community/violations`, { params })
    );
    return res.items.map(v => ({
      id:       v.id,
      issue:    v.title,
      date:     v.issuedDate,
      category: v.category as ViolationCategory,
      status:   v.status.toLowerCase() as ViolationStatus,
    }));
  }

  // ── Calendar ──────────────────────────────────────────────────────────────

  async getCalendarEvents(category?: EventCategory): Promise<CalendarEvent[]> {
    return (await this.all<ApiEvent>('events', category)).map(e => ({
      id:          e.id,
      title:       e.title,
      startsAt:    e.eventDate,
      timeZoneId:  e.timeZoneId,
      date:        dayInZone(e.eventDate, e.timeZoneId),
      location:    e.location ?? '',
      description: e.description ?? '',
      category:    e.category as EventCategory,
      rsvpEnabled: e.rsvpEnabled,
      going:       e.rsvpCount,
      attending:   e.attending,
    }));
  }

  async answerEvent(eventId: string, attending: boolean): Promise<void> {
    await firstValueFrom(this.http.post(`${this.base}/community/events/${encodeURIComponent(eventId)}/rsvp`, { attending }));
  }

  // ── Documents ─────────────────────────────────────────────────────────────

  async getDocuments(category?: string): Promise<HOADocument[]> {
    let params = new HttpParams().set('limit', '100');
    if (category && category !== 'All') {
      if (category === 'Pinned') params = params.set('pinned', 'true');
      else params = params.set('category', category);
    }
    return (await this.pages<ApiDocument>('documents', params)).map(d => this._mapDocument(d));
  }

  async getDocumentDownloadUrl(documentId: string): Promise<{ url: string; expiresAt: string }> {
    return firstValueFrom(
      this.http.get<{ url: string; expiresAt: string }>(
        `${this.base}/community/documents/${documentId}/download`,
      ),
    );
  }

  async getCommunityDirectory(): Promise<{ neighbors: any[]; totalSharing: number; totalHouseholds: number }> {
    return firstValueFrom(
      this.http.get<{ neighbors: any[]; totalSharing: number; totalHouseholds: number }>(
        `${this.base}/community/directory`
      )
    );
  }

  private all<T>(path: string, category?: string): Promise<T[]> {
    const params = new HttpParams().set('limit', '100');
    return this.pages<T>(path, category ? params.set('category', category) : params);
  }

  /**
   * 019-C FR-C2: the API returns at most 100 per call, so follow offset until every row is loaded
   * (bounded, in case totalCount keeps moving).
   */
  private async pages<T>(path: string, params: HttpParams): Promise<T[]> {
    const items: T[] = [];
    for (let page = 0; page < PAGE_CAP; page++) {
      const res = await firstValueFrom(
        this.http.get<ApiPage<T>>(`${this.base}/community/${path}`, { params: params.set('offset', String(items.length)) }));
      items.push(...res.items);
      if (res.items.length === 0 || items.length >= res.totalCount) break;
    }
    return items;
  }

  // ── Mappers ───────────────────────────────────────────────────────────────

  private _mapAnnouncement(a: ApiAnnouncement): Announcement {
    const nameParts = a.authorName.split(' ');
    const initials = nameParts.map(w => w[0]).join('').toUpperCase().slice(0, 2);
    return {
      id:             a.id,
      title:          a.title,
      body:           a.body,
      publishedAt:    a.publishedAt,
      timeZoneId:     a.timeZoneId,
      category:       a.category as AnnouncementCategory,
      pinned:         a.pinned,
      authorInitials: initials,
      authorLabel:    a.authorName,
    };
  }

  private _mapDocument(d: ApiDocument): HOADocument {
    return {
      id:            d.id,
      name:          d.name,
      category:      d.category as DocumentCategory,
      effectiveDate: d.effectiveDate,
      fileSizeLabel: d.fileSizeLabel,
      pinned:        d.pinned,
      url:           null,
    };
  }
}
