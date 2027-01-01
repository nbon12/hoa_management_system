import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '../../../environments/environment';
import { PostInput, PostsService } from './posts.service';

describe('PostsService (040)', () => {
  let svc: PostsService;
  let http: HttpTestingController;
  const url = (path = '') => `${environment.apiBaseUrl}/communities/c-1/posts${path}`;
  const input: PostInput = { title: 'T', category: 'Board', publish: 'now', publishAt: null, timeZoneId: 'America/New_York', emailResidents: false };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    svc = TestBed.inject(PostsService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('lists with only the options that are set', () => {
    void svc.list('c-1', { search: ' pool ', filter: 'draft', sort: '', offset: 25 });
    const req = http.expectOne(r => r.url === url());
    expect(req.request.params.toString()).toBe('limit=25&offset=25&search=pool&filter=draft');
    void svc.list('c-1');
    expect(http.match(r => r.url === url())[0].request.params.toString()).toBe('limit=25&offset=0');
  });

  it('reads, adds, changes and removes each kind at its own address', () => {
    void svc.options('c-1');
    void svc.get('c-1', 'event', 'e 1');
    void svc.add('c-1', 'announcement', input);
    void svc.save('c-1', 'event', 'e1', input);
    void svc.remove('c-1', 'announcement', 'a1');
    void svc.sendEmails('c-1', 'a1');
    void svc.going('c-1', 'e1', 25);
    const sent = http.match(() => true).map(r => [r.request.method, r.request.url, r.request.body]);
    expect(sent).toEqual([
      ['GET', url('/options'), null], ['GET', url('/events/e%201'), null], ['POST', url('/announcements'), input],
      ['PUT', url('/events/e1'), input], ['DELETE', url('/announcements/a1'), null], ['POST', url('/a1/emails'), {}],
      ['GET', url('/events/e1/going'), null],
    ]);
  });
});
