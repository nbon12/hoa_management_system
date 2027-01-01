import { TestBed } from '@angular/core/testing';
import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { CommunityService } from './community.service';
import { environment } from '../../../environments/environment';

const BASE = environment.apiBaseUrl;

const ANNOUNCEMENTS_RESPONSE = {
  items: [
    { id: 'a1', title: 'Board Meeting',   body: 'Meeting on June 10', category: 'Board',  publishedAt: '2026-05-01T00:00:00Z', pinned: true,  likeCount: 5, commentCount: 2, authorName: 'Board President' },
    { id: 'a2', title: 'Pool Closing',    body: 'Pool closed June 1', category: 'Maintenance', publishedAt: '2026-04-20T00:00:00Z', pinned: false, likeCount: 0, commentCount: 0, authorName: 'Facilities' },
  ],
  totalCount: 2, page: 1, pageSize: 50,
};

describe('CommunityService', () => {
  let svc: CommunityService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [HttpClientTestingModule] });
    svc  = TestBed.inject(CommunityService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('should be created', () => expect(svc).toBeTruthy());

  describe('getAnnouncements()', () => {
    it('calls /community/announcements and returns mapped items', async () => {
      const promise = svc.getAnnouncements();
      http.expectOne(r => r.url.includes('/community/announcements'))
          .flush(ANNOUNCEMENTS_RESPONSE);
      const items = await promise;
      expect(items.length).toBe(2);
      expect(items[0].title).toBe('Board Meeting');
      expect(items[0].category).toBe('Board');
      expect(items[0].pinned).toBeTrue();
    });

    it('passes category as query param', async () => {
      const promise = svc.getAnnouncements('Board' as any);
      const req = http.expectOne(r => r.url.includes('/community/announcements'));
      expect(req.request.params.get('category')).toBe('Board');
      req.flush({ ...ANNOUNCEMENTS_RESPONSE, items: [ANNOUNCEMENTS_RESPONSE.items[0]], totalCount: 1 });
      await promise;
    });
  });

  describe('getPoll()', () => {
    it('calls /community/poll and maps to poll model', async () => {
      const promise = svc.getPoll();
      http.expectOne(`${BASE}/community/poll`).flush({
        id: 'p1', question: 'Which improvement?', closingLabel: 'Closes June 30',
        totalVotes: 42,
        options: [
          { optionIndex: 0, optionText: 'Playground', voteCount: 18, percentage: 42.86 },
          { optionIndex: 1, optionText: 'Tennis',     voteCount: 24, percentage: 57.14 },
        ],
      });
      const poll = await promise;
      expect(poll).toBeTruthy();
      expect(poll!.question).toBe('Which improvement?');
      expect(poll!.options.length).toBe(2);
      expect(poll!.totalVotes).toBe(42);
    });

    it('returns null on error', async () => {
      const promise = svc.getPoll();
      http.expectOne(`${BASE}/community/poll`).flush('Not Found', { status: 404, statusText: 'Not Found' });
      const poll = await promise;
      expect(poll).toBeNull();
    });
  });

  describe('getViolations()', () => {
    it('calls /community/violations and returns items', async () => {
      const promise = svc.getViolations();
      http.expectOne(r => r.url.includes('/community/violations')).flush({
        items: [
          { id: 'v1', title: 'Overgrown hedges', description: null, category: 'Landscape', status: 'Open',   issuedDate: '2026-05-01', resolvedDate: null, dueDate: '2026-06-01', fineAmount: null },
          { id: 'v2', title: 'Parking violation', description: null, category: 'Parking',  status: 'Closed', issuedDate: '2026-02-01', resolvedDate: '2026-02-10', dueDate: null, fineAmount: null },
        ],
        totalCount: 2, page: 1, pageSize: 100,
      });
      const items = await promise;
      expect(items.length).toBe(2);
      expect(items[0].issue).toBe('Overgrown hedges');
      expect(items[0].status).toBe('open');
      expect(items[1].status).toBe('closed');
    });

    it('passes status as query param', async () => {
      const promise = svc.getViolations('open');
      const req = http.expectOne(r => r.url.includes('/community/violations'));
      expect(req.request.params.get('status')).toBe('open');
      req.flush({ items: [], totalCount: 0, page: 1, pageSize: 100 });
      await promise;
    });
  });

  describe('getDocuments()', () => {
    it('calls /community/documents and returns items', async () => {
      const promise = svc.getDocuments();
      http.expectOne(r => r.url.includes('/community/documents')).flush({
        items: [
          { id: 'd1', name: '2026 Budget', category: 'Budgets', effectiveDate: '2026-01-01', fileSizeLabel: '1.2 MB', pinned: true },
          { id: 'd2', name: 'CC&R', category: 'Governing', effectiveDate: '2005-06-01', fileSizeLabel: '5.0 MB', pinned: false },
        ],
        totalCount: 2, page: 1, pageSize: 100,
      });
      const docs = await promise;
      expect(docs.length).toBe(2);
      expect(docs[0].name).toBe('2026 Budget');
      expect(docs[0].pinned).toBeTrue();
    });
  });

  describe('getDocumentDownloadUrl()', () => {
    it('calls /community/documents/{id}/download and returns presigned url', async () => {
      const promise = svc.getDocumentDownloadUrl('doc-123');
      const req = http.expectOne(`${BASE}/community/documents/doc-123/download`);
      expect(req.request.method).toBe('GET');
      req.flush({
        url: 'http://localhost:9000/hoa-documents/documents/governing/ccr.pdf?X-Amz-Signature=abc',
        expiresAt: '2026-05-25T12:00:00Z',
      });
      const result = await promise;
      expect(result.url).toContain('ccr.pdf');
      expect(result.expiresAt).toBeTruthy();
    });
  });

  // 019-C FR-C2: lists ask with the limit/offset contract, never above the 100 maximum.
  describe('list paging', () => {
    const lists: [string, (s: CommunityService) => Promise<unknown>, string][] = [
      ['/community/announcements', s => s.getAnnouncements(), '100'],
      ['/community/violations',    s => s.getViolations(),    '100'],
      ['/community/events',        s => s.getCalendarEvents(), '100'],
      ['/community/documents',     s => s.getDocuments(),     '100'],
    ];
    for (const [path, call, limit] of lists) {
      it(`sends limit=${limit} and no pageSize to ${path}`, async () => {
        const promise = call(svc);
        const req = http.expectOne(r => r.url.endsWith(path));
        expect(req.request.params.get('limit')).toBe(limit);
        expect(req.request.params.has('pageSize')).toBeFalse();
        req.flush({ items: [], totalCount: 0, limit: Number(limit), offset: 0, page: 1, pageSize: Number(limit) });
        await promise;
      });
    }
  });

  it('040 US2-AS4: puts an event on its community day, and announcements in community time', async () => {
    const events = svc.getCalendarEvents();
    http.expectOne(r => r.url.endsWith('/community/events')).flush({ totalCount: 1, items: [{
      id: 'e1', title: 'Night owls', description: null, eventDate: '2027-02-01T04:30:00Z', location: null, category: 'Social', rsvpEnabled: true, rsvpCount: 4, attending: true, timeZoneId: 'America/New_York',
    }] });
    expect(await events).toEqual([{
      id: 'e1', title: 'Night owls', description: '', startsAt: '2027-02-01T04:30:00Z', date: '2027-01-31', location: '', category: 'Social', rsvpEnabled: true, going: 4, attending: true, timeZoneId: 'America/New_York',
    }]);
  });

  it('040 US4-AS1: sends an answer to an event', async () => {
    const sent = svc.answerEvent('e1', false);
    const req = http.expectOne(`${BASE}/community/events/e1/rsvp`);
    expect([req.request.method, req.request.body]).toEqual(['POST', { attending: false }]);
    req.flush(null, { status: 204, statusText: 'No Content' });
    await sent;
  });

  // Review on #102: documents are capped at 100 per call, so the service follows offset to the end.
  it('getDocuments() pages through offset until totalCount is reached', async () => {
    const doc = (i: number) => ({ id: `d${i}`, name: `Doc ${i}`, category: 'Rules', effectiveDate: '2026-01-01', fileSizeLabel: '1 KB', pinned: false });
    const promise = svc.getDocuments();

    const first = http.expectOne(r => r.url.endsWith('/community/documents') && r.params.get('offset') === '0');
    expect(first.request.params.get('limit')).toBe('100');
    first.flush({ items: Array.from({ length: 100 }, (_, i) => doc(i)), totalCount: 150, limit: 100, offset: 0, page: 1, pageSize: 100 });
    await new Promise(r => setTimeout(r));

    const second = http.expectOne(r => r.url.endsWith('/community/documents') && r.params.get('offset') === '100');
    second.flush({ items: Array.from({ length: 50 }, (_, i) => doc(100 + i)), totalCount: 150, limit: 100, offset: 100, page: 2, pageSize: 100 });

    const docs = await promise;
    expect(docs.length).toBe(150);
    expect(docs[149].name).toBe('Doc 149');
    http.verify();
  });
});
