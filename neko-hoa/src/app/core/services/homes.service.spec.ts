import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '../../../environments/environment';
import { HomesService } from './homes.service';
import { HOMES, homesPage } from '../../../storybook/homes-fixtures';

describe('HomesService (038)', () => {
  const url = `${environment.apiBaseUrl}/communities/c%2F1/homes`;
  let svc: HomesService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    svc = TestBed.inject(HomesService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('asks for a page with what was chosen, and leaves out what wasn\'t', async () => {
    const all = svc.list('c/1');
    http.expectOne(`${url}?limit=25&offset=0`).flush(homesPage());
    expect((await all).items.length).toBe(HOMES.length);

    const some = svc.list('c/1', { search: ' maya ', filter: 'invited', sort: 'owner', dir: 'desc', offset: 50 });
    http.expectOne(`${url}?limit=25&offset=50&search=maya&filter=invited&sort=owner&dir=desc`).flush(homesPage());
    await some;
  });

  it('reads, adds and edits one home', async () => {
    const got = svc.get('c/1', 'h/2');
    http.expectOne(`${url}/h%2F2`).flush({});
    await got;

    const added = svc.add('c/1', { address: '1 A St' });
    const post = http.expectOne(url);
    expect([post.request.method, post.request.body]).toEqual(['POST', { address: '1 A St' }]);
    post.flush(HOMES[0]);
    expect((await added).homeId).toBe('h12');

    const edited = svc.edit('c/1', 'h2', { dueDay: 5 });
    const patch = http.expectOne(`${url}/h2`);
    expect([patch.request.method, patch.request.body]).toEqual(['PATCH', { dueDay: 5 }]);
    patch.flush(HOMES[0]);
    await edited;
  });

  it('retires a home and brings it back', async () => {
    for (const [send, path] of [[() => svc.retire('c/1', 'h2'), 'retire'], [() => svc.bringBack('c/1', 'h2'), 'restore']] as const) {
      const sent = send();
      http.expectOne({ method: 'POST', url: `${url}/h2/${path}` }).flush(HOMES[0]);
      expect((await sent).homeId).toBe('h12');
    }
  });

  it('asks who would be invited, and invites the next batch', async () => {
    const preview = svc.ownerInvitations('c/1');
    http.expectOne({ method: 'GET', url: `${url}/owner-invitations` }).flush({ ready: 1, noEmail: 0, sendsNow: true });
    expect((await preview).ready).toBe(1);
    const batch = svc.inviteOwners('c/1', 'h50');
    const req = http.expectOne({ method: 'POST', url: `${url}/owner-invitations` });
    expect(req.request.body).toEqual({ after: 'h50' });
    req.flush({ invited: 1, leftOut: [], next: null });
    expect((await batch).invited).toBe(1);
  });

  it('sends a file to be checked, and to be saved', async () => {
    const file = new File(['Address'], 'homes.csv');
    for (const [send, path, answer] of [[() => svc.checkFile('c/1', file), '/import/check', {}], [() => svc.importFile('c/1', file), '/import', { added: 2 }]] as const) {
      const sent: Promise<unknown> = send();
      const req = http.expectOne(`${url}${path}`);
      expect((req.request.body as FormData).get('file')).toEqual(file);
      req.flush(answer);
      expect(await sent).toEqual(answer);
    }
  });
});
