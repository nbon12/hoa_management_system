import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '../../../environments/environment';
import { ViolationsService } from './violations.service';

describe('ViolationsService (041)', () => {
  let svc: ViolationsService;
  let http: HttpTestingController;
  const url = (path = '') => `${environment.apiBaseUrl}/communities/c-1/violations${path}`;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    svc = TestBed.inject(ViolationsService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('lists with only the options that are set', () => {
    void svc.list('c-1', { search: ' fence ', filter: 'overdue', sort: '', offset: 25 });
    expect(http.expectOne(r => r.url === url()).request.params.toString()).toBe('limit=25&offset=25&search=fence&filter=overdue');
    void svc.list('c-1');
    expect(http.expectOne(r => r.url === url()).request.params.toString()).toBe('limit=25&offset=0');
  });

  it('reads one and sends each action to its own address', () => {
    void svc.get('c-1', 'v 1');
    void svc.act('c-1', 'v1', 'close', { version: 2 });
    expect(http.match(() => true).map(r => [r.request.method, r.request.url, r.request.body])).toEqual([
      ['GET', url('/v%201'), null], ['POST', url('/v1/close'), { version: 2 }],
    ]);
  });

  it('US1-AS2: sends a new violation and its photos in one form', () => {
    const photo = new File(['x'], 'fence.jpg', { type: 'image/jpeg' });
    void svc.record('c-1', { id: 'v1', homeId: 'h1', category: 'Noise', title: 'T', ruleCited: 'R', description: 'D', fixBy: '2027-01-15' }, [photo, photo]);
    const form = http.expectOne(url()).request.body as FormData;
    expect(['id', 'homeId', 'category', 'title', 'ruleCited', 'description', 'fixBy'].map(k => form.get(k))).toEqual(['v1', 'h1', 'Noise', 'T', 'R', 'D', '2027-01-15']);
    expect((form.getAll('photos') as File[]).map(f => f.name)).toEqual(['fence.jpg', 'fence.jpg']);
  });

  it('FR-006: gets a photo through the API, as an address the page may show', async () => {
    const answer = svc.photo('c-1', 'v1', 'p1');
    const req = http.expectOne(url('/v1/photos/p1'));
    expect(req.request.responseType).toBe('blob');
    req.flush(new Blob(['abc'], { type: 'image/png' }));
    expect(await answer).toBe('data:image/png;base64,YWJj');
  });

  it("US2: lists, reads and answers a resident's own, and gets its photos", async () => {
    const mine = `${environment.apiBaseUrl}/community/violations`;
    void svc.mine('open');
    void svc.mine('all', 25);
    expect(http.match(r => r.url === mine).map(r => r.request.params.toString())).toEqual(['limit=25&offset=0&status=open', 'limit=25&offset=25']);
    void svc.getMine('v1');
    http.expectOne(`${mine}/v1`);
    void svc.reply('v1', { id: 'r1', message: 'Done', fixed: true }, [new File(['x'], 'a.jpg')]);
    const form = http.expectOne(`${mine}/v1/replies`).request.body as FormData;
    expect([form.get('id'), form.get('message'), form.get('fixed'), form.getAll('photos').length]).toEqual(['r1', 'Done', 'true', 1]);
    const photo = svc.myPhoto('v1', 'p1');
    http.expectOne(`${mine}/v1/photos/p1`).flush(new Blob(['abc'], { type: 'image/jpeg' }));
    expect(await photo).toBe('data:image/jpeg;base64,YWJj');
  });
});
