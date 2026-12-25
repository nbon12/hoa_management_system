import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '../../../environments/environment';
import { LibraryService } from './library.service';

const API = environment.apiBaseUrl;
const LIBRARY = `${API}/communities/c1/library`;

describe('LibraryService (033)', () => {
  let service: LibraryService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(LibraryService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  // One row per call: what is invoked, and the request it must make.
  const calls: [string, (s: LibraryService) => Promise<unknown>, string, string, unknown?][] = [
    ['list, everything', s => s.list('c1'), 'GET', `${LIBRARY}?limit=25&offset=0`],
    ['list, filtered', s => s.list('c1', { filter: 'needsReview', offset: 25 }), 'GET', `${LIBRARY}?limit=25&offset=25&filter=needsReview`],
    ['get', s => s.get('c1', 'd1'), 'GET', `${LIBRARY}/d1`],
    ['update', s => s.update('c1', 'd1', { summary: null }), 'PATCH', `${LIBRARY}/d1`, { summary: null }],
    ['remove', s => s.remove('c1', 'd1'), 'DELETE', `${LIBRARY}/d1`],
    ['mark reviewed', s => s.setReviewed('c1', 'd1', true), 'PUT', `${LIBRARY}/d1/review`, { reviewed: true }],
    ['save a page', s => s.savePage('c1', 'd1', { pageNumber: 4, markdown: 'x', version: 2 }), 'PUT', `${LIBRARY}/d1/pages/4`, { markdown: 'x', version: 2 }],
    ['start over', s => s.requestConversion('c1', 'd1', true), 'POST', `${LIBRARY}/d1/conversion`, { startOver: true }],
    ['a conversion step', s => s.step('c1', 'd1'), 'POST', `${LIBRARY}/d1/conversion/steps`, null],
    ['add a word group', s => s.addWordGroup('c1', ['a', 'b']), 'POST', `${API}/communities/c1/library-words`, { terms: ['a', 'b'] }],
    ['remove a word group', s => s.removeWordGroup('c1', 'g1'), 'DELETE', `${API}/communities/c1/library-words/g1`],
    ['search', s => s.search('fence & gate', { community: 'c1' }), 'POST', `${API}/documents/search`,
      { q: 'fence & gate', community: 'c1', limit: 8, offset: 0 }],
  ];
  for (const [name, call, method, url, body] of calls)
    it(`${name}: ${method}`, async () => {
      const result = call(service);
      const req = http.expectOne(r => r.method === method && r.urlWithParams === url);
      if (body !== undefined) expect(req.request.body).toEqual(body);
      req.flush({ ok: 1 });
      expect(await result).toEqual({ ok: 1 });
    });

  it('reads every word group and every document to choose from, not only the first hundred', async () => {
    const groups = Array.from({ length: 130 }, (_, i) => ({ id: `g${i}`, terms: ['a', `b${i}`] }));
    const all = service.wordGroups('c1');
    const words = `${API}/communities/c1/library-words`;
    http.expectOne(`${words}?limit=100&offset=0`).flush({ items: groups.slice(0, 100), total: 130, limit: 100, offset: 0 });
    await Promise.resolve();
    await Promise.resolve();
    http.expectOne(`${words}?limit=100&offset=100`).flush({ items: groups.slice(100), total: 130, limit: 100, offset: 100 });
    expect(await all).toEqual(groups);

    const references = service.references('c1');
    http.expectOne(`${LIBRARY}?limit=100&offset=0`).flush({ items: [{ id: 'd1', number: 7, title: 'Rules', category: 'Rules' }], total: 1, limit: 100, offset: 0 });
    expect(await references).toEqual([{ id: 'd1', number: 7, title: 'Rules' }]);
  });

  it('uploads the file with its fields, leaving out an empty title', async () => {
    const file = new File(['%PDF'], 'rules.pdf');
    const result = service.add('c1', file, { title: ' ', category: 'Rules', visibility: 'Board' });
    const form = http.expectOne(LIBRARY).request.body as FormData;
    expect([form.get('category'), form.get('visibility'), form.has('title'), (form.get('file') as File).name]).toEqual(['Rules', 'Board', false, 'rules.pdf']);
    http.match(() => true);
    void result;
  });

  it('reads one page, and null when that page is not converted yet', async () => {
    const page = { pageNumber: 3, markdown: 'x', version: 1, editedAt: null, editedBy: null };
    const found = service.page('c1', 'd1', 3);
    http.expectOne(`${LIBRARY}/d1/pages?limit=1&offset=2`).flush({ items: [page], total: 5, limit: 1, offset: 2 });
    expect(await found).toEqual(page);
    const missing = service.page('c1', 'd1', 6);
    http.expectOne(`${LIBRARY}/d1/pages?limit=1&offset=5`).flush({ items: [], total: 5, limit: 1, offset: 5 });
    expect(await missing).toBeNull();
  });

  it('links to a page of the PDF', async () => {
    const link = service.link('D12', 3);
    http.expectOne(`${API}/documents/D12/link`).flush({ url: 'https://files.test/a.pdf?sig=1' });
    expect(await link).toBe('https://files.test/a.pdf?sig=1#page=3');
  });

  it('fetches the PDF as bytes', async () => {
    const file = service.file('c1', 'd1');
    const req = http.expectOne(`${LIBRARY}/d1/file`);
    expect(req.request.responseType).toBe('arraybuffer');
    req.flush(new ArrayBuffer(4));
    expect((await file).byteLength).toBe(4);
  });
});
