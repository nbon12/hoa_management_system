import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { rowOf } from '../../features/responsibilities/responsibility-testing';
import { ResponsibilityInput, ResponsibilityService } from './responsibility.service';

describe('ResponsibilityService (036)', () => {
  const url = `${environment.apiBaseUrl}/communities/c1/responsibilities`;
  let service: ResponsibilityService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(ResponsibilityService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const sent = (method: string, path: string, body: unknown) => {
    const req = http.expectOne(r => r.urlWithParams === path && r.method === method);
    expect(req.request.body).toEqual(body);
    req.flush({});
  };

  it('asks for one status, a page at a time', () => {
    void service.list('c1', { status: 'Accepted', limit: 25, offset: 50 });
    sent('GET', `${url}?status=Accepted&limit=25&offset=50`, null);
  });

  it('collects every document a row may cite, a page at a time', async () => {
    const docs = Array.from({ length: 101 }, (_, i) => ({ id: `d${i}`, number: i, title: 'Rules', association: null }));
    const all = service.documents('c1');
    http.expectOne(`${url}/documents?limit=100&offset=0`).flush({ items: docs.slice(0, 100), total: 101, limit: 100, offset: 0 });
    await Promise.resolve();
    await Promise.resolve();
    http.expectOne(`${url}/documents?limit=100&offset=100`).flush({ items: docs.slice(100), total: 101, limit: 100, offset: 100 });
    expect(await all).toEqual(docs);
  });

  it('adds a row with POST, and changes one with PUT and the version it was read at', () => {
    const input = { item: 'Pool' } as ResponsibilityInput;
    void service.save('c1', input);
    sent('POST', url, { item: 'Pool' });
    void service.save('c1', input, rowOf());
    sent('PUT', `${url}/r1`, { item: 'Pool', version: 3 });
  });

  it('sends a decision with the version, and a document to draft from', () => {
    void service.decide('c1', rowOf(), false);
    sent('POST', `${url}/r1/decision`, { accept: false, version: 3 });
    void service.draft('c1', 'd1');
    sent('POST', `${url}/drafts`, { documentId: 'd1' });
  });
});
