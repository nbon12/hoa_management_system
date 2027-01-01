import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '../../../environments/environment';
import { balancesPage, homeLedger } from '../../../storybook/balances-fixtures';
import { BalancesService } from './balances.service';

describe('BalancesService (039)', () => {
  const url = `${environment.apiBaseUrl}/communities/c%2F1/balances`;
  let svc: BalancesService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    svc = TestBed.inject(BalancesService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('asks for a page with what was chosen, and leaves out what wasn\'t', async () => {
    const all = svc.list('c/1');
    http.expectOne(`${url}?limit=25&offset=0`).flush(balancesPage());
    expect((await all).totalOwed).toBe(1025);
    const some = svc.list('c/1', { search: ' theo ', filter: 'owes', sort: 'home', dir: 'asc', offset: 25 });
    http.expectOne(`${url}?limit=25&offset=25&search=theo&filter=owes&sort=home&dir=asc`).flush(balancesPage());
    await some;
  });

  it('reads a ledger, adds each kind of entry and undoes one', async () => {
    const ledger = svc.ledger('c/1', 'h/2', 25);
    http.expectOne(`${url}/h%2F2?limit=25&offset=25`).flush(homeLedger());
    await ledger;

    const posted = async (call: Promise<unknown>, path: string, body: object) => {
      const req = http.expectOne(`${url}/h%2F2/${path}`);
      expect([req.request.method, req.request.body]).toEqual(['POST', body]);
      req.flush({ entryId: 'i', balance: 0 });
      await call;
    };
    const words = { id: 'i', amount: 75, description: 'Key', reason: 'Lost' };
    await posted(svc.add('c/1', 'h/2', { kind: 'charge', ...words }), 'charges', words);
    await posted(svc.add('c/1', 'h/2', { kind: 'credit', ...words }), 'credits', words);
    const check = { id: 'i', amount: 75, checkNumber: '1043', receivedOn: '2026-12-30' };
    await posted(svc.add('c/1', 'h/2', { kind: 'check', ...check }), 'checks', check);
    await posted(svc.undo('c/1', 'h/2', 'e/1', { id: 'i', reason: 'Wrong home' }), 'entries/e%2F1/undo', { id: 'i', reason: 'Wrong home' });
  });
});
