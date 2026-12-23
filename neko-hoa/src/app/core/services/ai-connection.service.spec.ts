import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '../../../environments/environment';
import { AccessRequest, AiConnectionService } from './ai-connection.service';

const BASE = `${environment.apiBaseUrl}/ai-connections`;
const request: AccessRequest = {
  clientId: 'c', redirectUri: 'https://claude.example/cb', responseType: 'code', codeChallenge: 'x', codeChallengeMethod: 'S256',
  scope: null, resource: null, state: 's',
};

describe('AiConnectionService (034)', () => {
  let service: AiConnectionService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(AiConnectionService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const calls: [string, (s: AiConnectionService) => Promise<unknown>, string, string, unknown, unknown, unknown][] = [
    ['list', s => s.list(), 'GET', `${BASE}?limit=100&offset=0`, null, { items: [] }, { items: [] }],
    ['disconnect', s => s.disconnect('a1'), 'DELETE', `${BASE}/a1`, null, null, null],
    ['check', s => s.check(request), 'POST', `${BASE}/requests/check`, request, { clientName: 'Claude' }, { clientName: 'Claude' }],
    ['answer', s => s.answer(request, false), 'POST', `${BASE}/requests/answer`, { ...request, allow: false }, { redirectUrl: 'https://x' }, 'https://x'],
  ];
  for (const [name, call, method, url, body, response, result] of calls)
    it(`${name} calls ${method}`, async () => {
      const done = call(service);
      const req = http.expectOne(url);
      expect([req.request.method, req.request.body]).toEqual([method, body]);
      req.flush(response as object);
      expect(await done).toEqual(result);
    });
});
