import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '../../../environments/environment';
import { duesSettings } from '../../../storybook/dues-fixtures';
import { DuesService } from './dues.service';

describe('DuesService (039)', () => {
  it('reads and saves the rule', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const svc = TestBed.inject(DuesService);
    const http = TestBed.inject(HttpTestingController);
    const url = `${environment.apiBaseUrl}/communities/c%2F1/dues`;

    const got = svc.get('c/1');
    http.expectOne(url).flush(duesSettings());
    expect((await got).homes).toBe(142);

    const saved = svc.save('c/1', { enabled: true, amount: 25, days: 15 });
    const put = http.expectOne(url);
    expect([put.request.method, put.request.body]).toEqual(['PUT', { enabled: true, amount: 25, days: 15 }]);
    put.flush(duesSettings());
    await saved;
    http.verify();
  });
});
