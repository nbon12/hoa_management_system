import { HttpEventType, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { ChatEvent, DocumentChatService } from './document-chat.service';

describe('DocumentChatService (035)', () => {
  const url = `${environment.apiBaseUrl}/communities/c1/document-chat`;
  let service: DocumentChatService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(DocumentChatService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  // US1-S1
  it('emits each event once, as soon as it is complete', () => {
    const got: ChatEvent[] = [];
    service.ask('c1', 'Roof?', [{ question: 'a', answer: 'b' }]).subscribe(e => got.push(e));
    const req = http.expectOne(url);
    expect(req.request.body).toEqual({ question: 'Roof?', history: [{ question: 'a', answer: 'b' }] });

    const first = 'event: text\ndata: {"text":"The "}\n\n';
    const second = 'event: text\ndata: {"text":"roof\\n"}\n\n';
    const last = 'event: done\ndata: {"leftToday":3,"cutShort":false,"historyShortened":false}\n\n';
    const progress = (partialText: string) => req.event({ type: HttpEventType.DownloadProgress, loaded: partialText.length, partialText } as never);
    progress(': waiting\n\n' + first + second.slice(0, 20));
    expect(got).toEqual([{ type: 'text', text: 'The ' }]);
    progress(': waiting\n\n' + first + second);
    req.flush(': waiting\n\n' + first + second + ': waiting\n\n' + last);

    expect(got).toEqual([{ type: 'text', text: 'The ' }, { type: 'text', text: 'roof\n' }, { type: 'done', leftToday: 3, cutShort: false, historyShortened: false }]);
  });

  it('gives a refusal back as an object', () => {
    let error: unknown;
    service.ask('c1', 'Roof?', []).subscribe({ error: e => (error = e.error) });
    http.expectOne(url).flush('{"code":"PERSON_LIMIT","message":"Enough."}', { status: 429, statusText: 'Too Many Requests' });
    expect(error).toEqual({ code: 'PERSON_LIMIT', message: 'Enough.' });
  });

  // US1-S6
  it('drops the request when nobody listens any more', () => {
    service.ask('c1', 'Roof?', []).subscribe().unsubscribe();
    expect(http.expectOne(url).cancelled).toBeTrue();
  });

  it('reads the state and saves the setting', async () => {
    const state = service.state('c1');
    http.expectOne({ method: 'GET', url }).flush({ available: true });
    expect((await state).available).toBeTrue();
    const saved = service.letOwnersAsk('c1', true);
    const put = http.expectOne({ method: 'PUT', url: `${url}/owners` });
    expect(put.request.body).toEqual({ enabled: true });
    put.flush({ ownersCanAsk: true });
    expect((await saved).ownersCanAsk).toBeTrue();
  });
});
