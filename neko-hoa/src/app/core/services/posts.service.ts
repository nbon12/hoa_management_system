import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AnnouncementCategory, EventCategory } from '../models';
import { Paged } from './board.service';

// 040: data layer for a community's announcements and events, as their editors see them
// (specs/040-community-publishing/contracts/posts.md). Every route is authorized on the server.

export type PostKind = 'announcement' | 'event';
export type PostStatus = 'draft' | 'scheduled' | 'published';

export interface PostRow {
  id: string;
  kind: PostKind;
  title: string;
  status: PostStatus;
  /** An event's start, an announcement's publishing time, or a draft announcement's last change. */
  date: string;
  publishAt: string | null;
  pinned: boolean;
  /** Null unless the event asks for answers, or did and has some. */
  going: number | null;
}

export interface PostsPage extends Paged<PostRow> {
  counts: Record<'all' | PostStatus, number>;
  timeZoneId: string;
}

export interface PostsQuery {
  search?: string;
  filter?: string;
  sort?: string;
  dir?: string;
  offset?: number;
}

/** What both kinds have. Times without a zone are community-local, `2027-01-14T19:00`. */
interface PostDetail {
  id: string;
  status: PostStatus;
  version: number;
  title: string;
  publishAt: string | null;
  publishedAt: string | null;
  authorName: string;
  timeZoneId: string;
  /** Whether it is to be emailed when it comes out. */
  emailResidents: boolean;
  /** How many residents it was emailed to. Null if nobody asked for that, or its time hasn't come. */
  emailedCount: number | null;
  /** How those emails went. Only when the post is read. */
  emails?: PostEmails | null;
}

export interface PostEmails { total: number; sent: number; failed: number; remaining: number }

export interface PostOptions { timeZoneId: string; announcementRecipients: number; eventRecipients: number }
export interface AnnouncementDetail extends PostDetail { body: string; category: AnnouncementCategory; pinned: boolean }
export interface EventDetail extends PostDetail {
  startsAt: string;
  /** The moment of `startsAt`. */
  eventDate: string;
  category: EventCategory;
  location: string;
  description: string;
  rsvpEnabled: boolean;
  going: number;
  /** After a change: how many people who are going get an email about it. */
  notified?: number;
}

export interface GoingPerson { name: string; address: string }

export interface PostInput {
  /** For a new post: made when the form opens, so that a request sent twice adds one post. */
  id?: string;
  /** For a change: the version that was opened. */
  version?: number;
  title: string;
  category: string;
  publish: 'draft' | 'now' | 'at';
  publishAt: string | null;
  /** The zone the form showed, so that times typed in it aren't read in another. */
  timeZoneId: string;
  emailResidents: boolean;
  body?: string;
  pinned?: boolean;
  startsAt?: string;
  location?: string;
  description?: string;
  rsvpEnabled?: boolean;
}

@Injectable({ providedIn: 'root' })
export class PostsService {
  private http = inject(HttpClient);

  private url(communityId: string, path = ''): string {
    return `${environment.apiBaseUrl}/communities/${encodeURIComponent(communityId)}/posts${path}`;
  }

  list(communityId: string, query: PostsQuery = {}): Promise<PostsPage> {
    let params = new HttpParams().set('limit', '25').set('offset', String(query.offset ?? 0));
    for (const key of ['search', 'filter', 'sort', 'dir'] as const) {
      const value = query[key]?.trim();
      if (value) params = params.set(key, value);
    }
    return firstValueFrom(this.http.get<PostsPage>(this.url(communityId), { params }));
  }

  options(communityId: string): Promise<PostOptions> {
    return firstValueFrom(this.http.get<PostOptions>(this.url(communityId, '/options')));
  }

  get(communityId: string, kind: PostKind, id: string): Promise<AnnouncementDetail | EventDetail> {
    return firstValueFrom(this.http.get<AnnouncementDetail | EventDetail>(this.url(communityId, `/${kind}s/${encodeURIComponent(id)}`)));
  }

  add(communityId: string, kind: PostKind, input: PostInput): Promise<AnnouncementDetail | EventDetail> {
    return firstValueFrom(this.http.post<AnnouncementDetail | EventDetail>(this.url(communityId, `/${kind}s`), input));
  }

  save(communityId: string, kind: PostKind, id: string, input: PostInput): Promise<AnnouncementDetail | EventDetail> {
    return firstValueFrom(this.http.put<AnnouncementDetail | EventDetail>(this.url(communityId, `/${kind}s/${encodeURIComponent(id)}`), input));
  }

  /** Sends waiting emails for a few seconds. The numbers are for the whole post, not for this turn. */
  sendEmails(communityId: string, id: string): Promise<PostEmails> {
    return firstValueFrom(this.http.post<PostEmails>(
      this.url(communityId, `/${encodeURIComponent(id)}/emails`), {}));
  }

  /** The next 25 people who are going to an event. */
  going(communityId: string, id: string, offset: number): Promise<Paged<GoingPerson>> {
    const params = new HttpParams().set('limit', '25').set('offset', String(offset));
    return firstValueFrom(this.http.get<Paged<GoingPerson>>(this.url(communityId, `/events/${encodeURIComponent(id)}/going`), { params }));
  }

  /** `notified`: how many people who were going get an email that it won't take place. */
  remove(communityId: string, kind: PostKind, id: string): Promise<{ notified: number }> {
    return firstValueFrom(this.http.delete<{ notified: number }>(this.url(communityId, `/${kind}s/${encodeURIComponent(id)}`)));
  }
}
