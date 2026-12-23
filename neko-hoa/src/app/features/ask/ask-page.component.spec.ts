import { HttpErrorResponse } from '@angular/common/http';
import { WritableSignal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { fireEvent, render, screen } from '@testing-library/angular';
import { Observable, Subject, throwError } from 'rxjs';
import { AuthService } from '../../core/services/auth.service';
import { ChatEvent, DocumentChatService } from '../../core/services/document-chat.service';
import { LibraryService } from '../../core/services/library.service';
import { ToastService } from '../../core/services/toast.service';
import { until } from '../board/architectural/arc-testing';
import { AskPageComponent } from './ask-page.component';
import { ANSWER, Area, askProviders, chatState, managing } from './ask-testing';

describe('AskPageComponent (035)', () => {
  let chat: jasmine.SpyObj<DocumentChatService>;
  let library: jasmine.SpyObj<LibraryService>;
  let answer: Subject<ChatEvent>;

  beforeEach(() => {
    chat = jasmine.createSpyObj<DocumentChatService>('DocumentChatService', ['state', 'letOwnersAsk', 'ask']);
    library = jasmine.createSpyObj<LibraryService>('LibraryService', ['link']);
    chat.state.and.resolveTo(chatState());
    chat.ask.and.callFake(() => (answer = new Subject<ChatEvent>()));
  });

  async function open(area: Area = 'resident', role?: string) {
    const view = await render(AskPageComponent, { providers: askProviders(chat, area, library, role) });
    await until(() => chat.state.calls.count() > 0);
    await view.fixture.whenStable();
    view.fixture.detectChanges();
    return view;
  }
  const box = () => screen.getByLabelText('Your question') as HTMLTextAreaElement;
  function send(text: string) {
    fireEvent.input(box(), { target: { value: text } });
    fireEvent.keyDown(box(), { key: 'Enter' });
  }
  const done = (over = {}): ChatEvent => ({ type: 'done', leftToday: 20, cutShort: false, historyShortened: false, ...over });
  async function say(...events: ChatEvent[]) {
    events.forEach(e => answer.next(e));
    if (events.some(e => e.type === 'done' || e.type === 'problem')) answer.complete();
    await Promise.resolve();
  }
  const status = () => screen.getAllByRole('status').map(s => s.textContent!.trim()).join('');

  // US1-S1
  it('shows what the AI is doing, then the answer as it is written, with its citations as links', async () => {
    const { detectChanges } = await open();
    send('Who repairs the roof?');
    detectChanges();
    expect(chat.ask).toHaveBeenCalledOnceWith('c1', 'Who repairs the roof?', []);
    expect(screen.getByText('Who repairs the roof?')).toBeTruthy();
    expect(box().value).toBe('');

    await say({ type: 'lookup', tool: 'search', detail: 'roof repair' }); detectChanges();
    expect(status()).toBe('Searching for “roof repair”');
    await say({ type: 'lookup', tool: 'read_document', detail: 'D14' }); detectChanges();
    expect(status()).toBe('Reading D14');

    const log = screen.getByRole('log');
    await say({ type: 'text', text: 'The associ' }); detectChanges();
    expect(log.textContent).toContain('The associ');
    expect(log.getAttribute('aria-busy')).toBe('true');
    expect(status()).toBe('');
    await say({ type: 'text', text: 'ation does [D14 p.2].' }, done()); detectChanges();
    expect(log.textContent).toContain('The association does');
    expect(log.getAttribute('aria-busy')).toBe('false');
    expect(screen.getByRole('link', { name: 'Open document D14 at page 2' })).toBeTruthy();
  });

  it('drops a remark made before a lookup, so only the answer stays', async () => {
    const { detectChanges } = await open();
    send('Roof?');
    await say({ type: 'text', text: 'Let me check.' }, { type: 'lookup', tool: 'catalog', detail: null });
    detectChanges();
    expect(screen.queryByText('Let me check.')).toBeNull();
    expect(status()).toBe('Looking through the documents');
  });

  // US1-S2
  it('opens the PDF at the cited page', async () => {
    const tab = { location: { href: '' }, opener: {} as unknown, close: jasmine.createSpy() };
    spyOn(window, 'open').and.returnValue(tab as unknown as Window);
    library.link.and.resolveTo('https://files.example/rules.pdf#page=2');
    const { detectChanges } = await open();
    send('Roof?');
    await say({ type: 'text', text: ANSWER }, done()); detectChanges();

    fireEvent.click(screen.getAllByRole('link', { name: 'Open document D14 at page 2' })[0]);

    await until(() => !!tab.location.href);
    expect(tab.location.href).toBe('https://files.example/rules.pdf#page=2');
    expect(library.link).toHaveBeenCalledOnceWith('D14', 2);
    expect(tab.opener).toBeNull();
  });

  // Edge case: a citation that leads nowhere
  it('says so when the cited document cannot be opened', async () => {
    const tab = { location: { href: '' }, close: jasmine.createSpy() };
    spyOn(window, 'open').and.returnValue(tab as unknown as Window);
    library.link.and.rejectWith(new HttpErrorResponse({ status: 404, error: { code: 'DOCUMENT_NOT_FOUND' } }));
    const { detectChanges } = await open();
    const toast = spyOn(TestBed.inject(ToastService), 'show');
    send('Roof?');
    await say({ type: 'text', text: 'It does [D99 p.1].' }, done()); detectChanges();
    fireEvent.click(screen.getByRole('link', { name: 'Open document D99 at page 1' }));
    await until(() => toast.calls.count() > 0);
    expect(toast).toHaveBeenCalledOnceWith("There is no D99 that you can open. Don't rely on that part of the answer.");
    expect(tab.close).toHaveBeenCalled();
  });

  // US1-S4
  it('sends the conversation with a follow-up, and none of it after New conversation', async () => {
    const { detectChanges } = await open();
    send('Pool hours?');
    await say({ type: 'text', text: 'Until 9.' }, done()); detectChanges();
    send('And guests?');
    expect(chat.ask.calls.mostRecent().args).toEqual(['c1', 'And guests?', [{ question: 'Pool hours?', answer: 'Until 9.' }]]);
    await say({ type: 'text', text: 'Four.' }, done({ historyShortened: true })); detectChanges();
    expect(screen.getByText(/no longer sees its beginning/)).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'New conversation' })); detectChanges();
    expect(screen.queryByText('Until 9.')).toBeNull();
    send('Trash day?');
    expect(chat.ask.calls.mostRecent().args[2]).toEqual([]);
  });

  // US1-S5
  const failures: [string, () => void, string][] = [
    ['the AI fails', () => void say({ type: 'text', text: 'Half' }, { type: 'problem', code: 'CHAT_FAILED', message: "The answer didn't come through. Try again." }), "The answer didn't come through. Try again."],
    ['the connection drops', () => answer.complete(), "The answer didn't come through. Try again."],
    ['the server refuses', () => answer.error(new HttpErrorResponse({ status: 422, error: { code: 'QUESTION_TOO_LONG', message: 'Keep the question under 2,000 characters.' } })), 'Keep the question under 2,000 characters.'],
  ];
  for (const [when, fail, message] of failures) {
    it(`keeps the question and says what happened when ${when}`, async () => {
      const { detectChanges, fixture } = await open();
      send('Roof?');
      fail();
      await fixture.whenStable(); detectChanges();
      expect(screen.getByRole('alert').textContent).toContain(message);
      expect(box().value).toBe('Roof?');
      expect(screen.queryByText('Half')).toBeNull();
      fireEvent.click(screen.getByRole('button', { name: 'Send' }));
      expect(chat.ask).toHaveBeenCalledTimes(2);
      expect(chat.ask.calls.mostRecent().args[2]).toEqual([]);
    });
  }

  // US1-S6
  it('stops the request on Stop and when the page is left', async () => {
    let stopped = 0;
    chat.ask.and.callFake(() => new Observable<ChatEvent>(() => () => stopped++));
    const { detectChanges, fixture } = await open();
    send('Roof?'); detectChanges();
    fireEvent.click(screen.getByRole('button', { name: 'Stop' })); detectChanges();
    expect(stopped).toBe(1);
    expect(box().value).toBe('Roof?');
    fireEvent.click(screen.getByRole('button', { name: 'Send' }));
    fixture.destroy();
    expect(stopped).toBe(2);
  });

  // US2-S1, S2
  for (const [blocked, words] of [['PersonLimit', "You've used your questions for today."], ['CommunityLimit', 'Your community has used its questions for this month.']] as const) {
    it(`says when asking resumes after ${blocked}, and keeps the question`, async () => {
      const { detectChanges, fixture } = await open();
      chat.ask.and.returnValue(throwError(() => new HttpErrorResponse({ status: 429, error: { code: 'X', message: 'full' } })));
      chat.state.and.resolveTo(chatState({ available: false, blocked, leftToday: 0, resetsAt: new Date(2026, 11, 24, 17, 0).toISOString() }));
      send('Roof?');
      await fixture.whenStable(); detectChanges();
      expect(screen.getByRole('alert').textContent!.trim()).toBe(`${words} You can ask again Dec 24, 5:00 PM.`);
      expect(box().value).toBe('Roof?');
      expect((screen.getByRole('button', { name: 'Send' }) as HTMLButtonElement).disabled).toBeTrue();
    });
  }

  it('unblocks a page left open when the limit resets', async () => {
    jasmine.clock().install();
    try {
      jasmine.clock().mockDate(new Date('2026-12-23T22:30:00Z'));
      chat.state.and.resolveTo(chatState({ available: false, blocked: 'PersonLimit', leftToday: 0 }));
      const { fixture } = await render(AskPageComponent, { providers: askProviders(chat, 'resident', library) });
      const settle = async () => { for (let i = 0; i < 5; i++) { await Promise.resolve(); fixture.detectChanges(); } };
      await settle();
      expect(screen.getByRole('alert').textContent).toContain("You've used your questions for today.");
      chat.state.calls.reset();

      jasmine.clock().tick(3_600_000); await settle(); // checked once an hour until then
      expect(chat.state).toHaveBeenCalledTimes(1);
      expect(screen.getByRole('alert')).toBeTruthy();
      chat.state.and.resolveTo(chatState());
      jasmine.clock().tick(1_802_000); await settle();

      expect(chat.state).toHaveBeenCalledTimes(2);
      expect(screen.queryByRole('alert')).toBeNull();
      expect((screen.getByRole('button', { name: 'Send' }) as HTMLButtonElement).disabled).toBeFalse();
      jasmine.clock().tick(7_200_000);
      expect(chat.state).toHaveBeenCalledTimes(2);
    } finally {
      jasmine.clock().uninstall();
    }
  });

  it('asks the server when the limit resets after the last question', async () => {
    const { fixture, detectChanges } = await open();
    chat.state.and.resolveTo(chatState({ available: false, blocked: 'CommunityLimit', leftToday: 0, resetsAt: new Date(2027, 0, 1, 0, 0).toISOString() }));
    send('Roof?');
    await say({ type: 'text', text: 'Yes.' }, done({ leftToday: 0 }));
    await fixture.whenStable(); detectChanges();
    expect(screen.getByRole('alert').textContent).toContain('You can ask again Jan 1, 12:00 AM.');
  });

  it('mentions what is left today only when it is nearly gone', async () => {
    const { detectChanges } = await open();
    expect(screen.queryByText(/left today/)).toBeNull();
    send('Roof?');
    await say({ type: 'text', text: 'Yes.' }, done({ leftToday: 1 })); detectChanges();
    expect(screen.getByText('1 question left today.')).toBeTruthy();
  });

  // US2-S7
  it('points to search and Connect your AI when the chat is off', async () => {
    chat.state.and.resolveTo(chatState({ available: false, blocked: 'Unavailable' }));
    await open();
    expect(screen.getByText("Asking questions isn't available right now.")).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Search the documents' }).getAttribute('href')).toBe('/app/community/documents');
    expect(screen.queryByLabelText('Your question')).toBeNull();
  });

  it('offers no search page to an accountant, who has none', async () => {
    chat.state.and.resolveTo(chatState({ available: false, blocked: 'Unavailable' }));
    await open('board', 'Accountant');
    expect(screen.queryByRole('link', { name: 'Search the documents' })).toBeNull();
    expect(screen.getByRole('link', { name: 'Connect your AI' })).toBeTruthy();
  });

  it('says so in an archived community, without offering to try again', async () => {
    chat.state.and.rejectWith(new HttpErrorResponse({ status: 409, error: { code: 'COMMUNITY_ARCHIVED', message: 'This community is archived.' } }));
    await open('board');
    expect(screen.getByRole('alert').textContent).toContain('This community is archived.');
    expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull();
  });

  // US3-S1
  it('tells an owner the board has not opened it, and offers Connect your AI', async () => {
    chat.state.and.resolveTo(chatState({ available: false, blocked: 'OwnersNotIncluded' }));
    await open();
    expect(screen.getByText(/Your board hasn't opened this to owners/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Connect your AI' }).getAttribute('href')).toBe('/app/connect-ai');
    expect(screen.queryByLabelText('Your question')).toBeNull();
    expect(screen.queryByRole('checkbox')).toBeNull();
  });

  // US3-S2, S3
  it('lets a board member open it to owners and see the month', async () => {
    chat.state.and.resolveTo(managing());
    chat.letOwnersAsk.and.resolveTo(managing({ ownersCanAsk: true }));
    const { fixture, detectChanges } = await open('board');
    expect(chat.state).toHaveBeenCalledWith('c2');
    expect(screen.getByText('42 of 500 questions used this month')).toBeTruthy();
    const toggle = screen.getByRole('checkbox', { name: 'Owners can ask too' }) as HTMLInputElement;
    fireEvent.click(toggle);
    await fixture.whenStable(); detectChanges();
    expect(chat.letOwnersAsk).toHaveBeenCalledOnceWith('c2', true);
    expect(toggle.checked).toBeTrue();
  });

  it("doesn't show one community's setting in another, when the person moves on before it is saved", async () => {
    chat.state.and.resolveTo(managing());
    let saved!: (state: ReturnType<typeof managing>) => void;
    chat.letOwnersAsk.and.returnValue(new Promise(resolve => { saved = resolve; }));
    const { fixture, detectChanges } = await open('board');
    fireEvent.click(screen.getByRole('checkbox'));
    chat.state.and.resolveTo(managing({ usedThisMonth: 7 }));
    (TestBed.inject(AuthService).user as unknown as WritableSignal<unknown>).set({ memberships: [{ communityId: 'c5', role: 'BoardMember', communityStatus: 'Active' }] });
    detectChanges();
    await until(() => !!screen.queryByText('7 of 500 questions used this month'));
    saved(managing({ ownersCanAsk: true }));
    await fixture.whenStable(); detectChanges();
    expect(chat.state.calls.mostRecent().args[0]).toBe('c5');
    expect((screen.getByRole('checkbox') as HTMLInputElement).checked).toBeFalse();
    expect(screen.getByText('7 of 500 questions used this month')).toBeTruthy();
  });

  it('puts the checkbox back when saving fails', async () => {
    chat.state.and.resolveTo(managing());
    chat.letOwnersAsk.and.rejectWith(new HttpErrorResponse({ status: 500 }));
    const { fixture, detectChanges } = await open('board');
    const toggle = screen.getByRole('checkbox') as HTMLInputElement;
    fireEvent.click(toggle);
    await fixture.whenStable(); detectChanges();
    expect(toggle.checked).toBeFalse();
  });

  it('asks in the community the company area names', async () => {
    await open('company');
    send('Roof?');
    expect(chat.ask.calls.mostRecent().args[0]).toBe('c3');
  });

  it('sends an example, makes a new line on Shift+Enter, and warns about relying on answers', async () => {
    await open();
    fireEvent.keyDown(box(), { key: 'Enter', shiftKey: true });
    expect(chat.ask).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: /pool hours/ }));
    expect(chat.ask).toHaveBeenCalledTimes(1);
    expect(screen.getByText(/aren't legal advice/)).toBeTruthy();
  });

  it('copies an answer', async () => {
    const write = spyOn(navigator.clipboard, 'writeText').and.resolveTo();
    const { detectChanges } = await open();
    send('Roof?');
    await say({ type: 'text', text: 'Yes [D1 p.1].' }, done()); detectChanges();
    fireEvent.click(screen.getByRole('button', { name: 'Copy' }));
    expect(write).toHaveBeenCalledOnceWith('Yes [D1 p.1].');
  });

  it('offers to try again when the page cannot load', async () => {
    chat.state.and.rejectWith(new HttpErrorResponse({ status: 500 }));
    const { fixture, detectChanges } = await open();
    chat.state.and.resolveTo(chatState());
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await fixture.whenStable(); detectChanges();
    expect(box()).toBeTruthy();
  });
});
