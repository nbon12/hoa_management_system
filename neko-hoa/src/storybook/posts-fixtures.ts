import { Provider } from '@angular/core';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { of } from 'rxjs';
import { Announcement, CalendarEvent, CurrentUser } from '../app/core/models';
import { AnnouncementDetail, EventDetail, GoingPerson, PostKind, PostRow, PostsPage, PostsService } from '../app/core/services/posts.service';

// 040: invented posts for the stories and the tests.

const TZ = 'America/New_York';

/** A Board Member of one community. */
export const MORGAN: CurrentUser = {
  id: 'u-morgan', firstName: 'Morgan', lastName: 'Reyes', email: 'morgan@example.com', initials: 'MR', lastActiveMode: 'Board',
  properties: [], isCompanyAdministrator: false, landing: 'Board',
  memberships: [{ communityId: 'c-sh', communityName: 'Sakura Heights', role: 'BoardMember', communityStatus: 'Active' }],
};

export function post(id: string, title: string, over: Partial<PostRow> = {}): PostRow {
  return { id, kind: 'announcement', title, status: 'published', date: '2026-12-28T15:04:00Z', publishAt: '2026-12-28T15:04:00Z', pinned: false, going: null, ...over };
}
export const POSTS: PostRow[] = [
  post('p-cleanup', 'Spring cleanup day', { kind: 'event', status: 'scheduled', date: '2027-03-20T13:00:00Z', publishAt: '2027-01-15T13:00:00Z', going: 0 }),
  post('p-meeting', 'Annual meeting', { kind: 'event', date: '2027-01-15T00:00:00Z', publishAt: '2026-12-20T14:00:00Z', going: 32 }),
  post('p-gate', 'Gate code change', { status: 'scheduled', date: '2027-01-02T13:00:00Z', publishAt: '2027-01-02T13:00:00Z' }),
  post('p-pool', 'Pool opens Saturday', { pinned: true }),
  post('p-lawn', 'Landscaping schedule', { status: 'draft', date: '2026-12-20T20:15:00Z', publishAt: null }),
];

export function postsPage(items: PostRow[] = POSTS, over: Partial<PostsPage> = {}): PostsPage {
  return { items, total: items.length, limit: 25, offset: 0, counts: { all: 5, published: 2, scheduled: 2, draft: 1 }, timeZoneId: TZ, ...over };
}
export const NO_POSTS = postsPage([], { counts: { all: 0, published: 0, scheduled: 0, draft: 0 } });

export function announcementDetail(over: Partial<AnnouncementDetail> = {}): AnnouncementDetail {
  return {
    id: 'p-pool', status: 'published', version: 3, title: 'Pool opens Saturday', body: 'The pool opens at 9:00 AM.\nBring your key card.', category: 'Events',
    pinned: true, publishAt: '2026-12-28T10:04', publishedAt: '2026-12-28T15:04:00Z', authorName: 'Rosa Valdez', timeZoneId: TZ, emailResidents: false, emailedCount: null, ...over,
  };
}
export function eventDetail(over: Partial<EventDetail> = {}): EventDetail {
  return {
    id: 'p-meeting', status: 'published', version: 2, title: 'Annual meeting', startsAt: '2027-01-14T19:00', eventDate: '2027-01-15T00:00:00Z', category: 'Board', location: 'Clubhouse',
    description: 'We vote on the 2027 budget.', rsvpEnabled: true, going: 32, publishAt: '2026-12-20T09:00', publishedAt: '2026-12-20T14:00:00Z',
    authorName: 'Rosa Valdez', timeZoneId: TZ, emailResidents: false, emailedCount: null, ...over,
  };
}

export const GOERS: GoingPerson[] = [{ name: 'Ana Lindqvist', address: '14 Lantern Way' }, { name: 'Maya Ortiz', address: '12 Lantern Way' }, { name: 'Theo Lindqvist', address: '14 Lantern Way' }];

export function postsServiceStub(over: Partial<Record<keyof PostsService, unknown>> = {}): Provider {
  const ok = <T>(value: T) => () => Promise.resolve(value);
  return {
    provide: PostsService,
    useValue: {
      list: ok(postsPage()), options: ok({ timeZoneId: TZ, announcementRecipients: 131, eventRecipients: 131 }), sendEmails: ok({ total: 131, sent: 131, failed: 0, remaining: 0 }), remove: ok({ notified: 0 }),
      going: ok({ items: GOERS, total: 32, limit: 25, offset: 0 }),
      get: (_: string, kind: PostKind) => Promise.resolve(kind === 'event' ? eventDetail() : announcementDetail()),
      add: ok(announcementDetail()), save: ok(announcementDetail()), ...over,
    },
  };
}

/** The address of a post's page, or of a new one when `postId` is left out. */
export function postRoute(kind: PostKind = 'announcement', postId?: string): Provider {
  const map = convertToParamMap(postId ? { postId } : {});
  const query = convertToParamMap({ community: 'c-sh' });
  return { provide: ActivatedRoute, useValue: { paramMap: of(map), queryParamMap: of(query), snapshot: { paramMap: map, queryParamMap: query, data: { kind } } } };
}

// ─── What residents read ─────────────────────────────────────────────────────

export function calendarEvent(id: string, title: string, startsAt: string, date: string, over: Partial<CalendarEvent> = {}): CalendarEvent {
  return { id, title, startsAt, date, timeZoneId: TZ, location: 'Clubhouse', description: '', category: 'Board', rsvpEnabled: false, going: 0, attending: null, ...over };
}

export const FEED: Announcement[] = [
  { id: 'a1', title: 'Pool opens Saturday', body: 'The pool opens at 9:00 AM.\nBring your key card.', publishedAt: '2026-12-28T15:04:00Z', timeZoneId: TZ, category: 'Events', pinned: true, authorInitials: 'RV', authorLabel: 'Rosa Valdez' },
  { id: 'a2', title: 'Water off on Monday', body: 'From 9:00 AM to noon.', publishedAt: '2026-12-29T01:30:00Z', timeZoneId: TZ, category: 'Emergencies', pinned: false, authorInitials: 'MR', authorLabel: 'Morgan Reyes' },
];
