import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { AuthService } from '../../../core/services/auth.service';
import { ToastService } from '../../../core/services/toast.service';
import { ViolationDetail, ViolationsService } from '../../../core/services/violations.service';
import { authServiceStub, refused } from '../../../../storybook/company-fixtures';
import { CLOSED, PICTURE, RECORDED, ROSA, SAID_FIXED, entry, violationDetail, violationRoute } from '../../../../storybook/violations-fixtures';
import { ViolationPageComponent } from './violation-page.component';

describe('ViolationPageComponent (041 US1, US3)', () => {
  let svc: jasmine.SpyObj<ViolationsService>;

  async function open(v: ViolationDetail | object = violationDetail()) {
    svc = jasmine.createSpyObj<ViolationsService>('ViolationsService', ['get', 'act', 'photo']);
    if ('version' in v) svc.get.and.resolveTo(v as ViolationDetail); else svc.get.and.rejectWith(v);
    svc.act.and.resolveTo(violationDetail({ version: 4 }));
    svc.photo.and.resolveTo(PICTURE);
    const r = await render(ViolationPageComponent, {
      providers: [provideRouter([]), violationRoute('v-fence'), { provide: ViolationsService, useValue: svc }, { provide: AuthService, useValue: authServiceStub(ROSA) }],
    });
    await settle(r);
    return r;
  }
  type Rendered = Awaited<ReturnType<typeof open>>;
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    await new Promise(done => setTimeout(done));
    r.fixture.detectChanges();
  }
  const press = async (r: Rendered, name: string | RegExp) => { fireEvent.click(screen.getByRole('button', { name })); await settle(r); };
  const dialog = () => screen.getByRole('dialog');
  const sent = () => svc.act.calls.mostRecent().args;
  const toasts = () => TestBed.inject(ToastService).toasts().map(t => t.message);
  const entries = () => within(screen.getByRole('region', { name: 'History' })).getAllByRole('listitem').map(li => [...li.children].map(c => c.textContent));
  afterEach(() => TestBed.inject(ToastService).clear());

  it('shows the details, and who did what and when, newest first', async () => {
    await open();
    expect(screen.getByRole('heading', { level: 1, name: 'Fence needs repair' })).toBeTruthy();
    expect(screen.getByText('Community rules (CC&R) 7.3, Fences and walls')).toBeTruthy();
    expect(entries()).toEqual([
      ['Fix-by date changed from Jan 8, 2027 to Jan 15, 2027', 'Rosa Valdez · Dec 19, 2026, 9:20 AM EST · Email sent to the owner', 'That works. You have another week.'],
      ['June Hale replied', 'Dec 18, 2026, 4:12 PM EST', 'A contractor is booked for January 6.\nI will send a photo.', '1 photo added'],
      ['Violation recorded, to fix by Jan 8, 2027', 'Rosa Valdez · Dec 16, 2026, 10:01 AM EST · Email sent to the owner', '1 photo added'],
    ]);
  });

  it('US1-AS2: shows each photo, larger on request, and lets one that failed be tried again', async () => {
    const r = await open();
    expect(svc.photo.calls.allArgs()).toEqual([['c-sh', 'v-fence', 'ph-1'], ['c-sh', 'v-fence', 'ph-2']]);
    await press(r, 'Photo 2, from June Hale, Dec 18, 2026');
    expect(within(dialog()).getByRole('img', { name: 'Photo 2, from June Hale, Dec 18, 2026' }).getAttribute('src')).toBe(PICTURE);
    await press(r, 'Close');
    expect(screen.queryByRole('dialog')).toBeNull();
  });
  it('a photo that failed can be tried again', async () => {
    const r = await open(violationDetail({ photos: [] }));
    svc.photo.and.rejectWith(new Error('offline'));
    r.fixture.componentInstance.violation.set(violationDetail({ photos: violationDetail().photos.slice(0, 1) }));
    await settle(r);
    expect(screen.getByText("This photo couldn't be loaded")).toBeTruthy();
    svc.photo.and.resolveTo(PICTURE);
    await press(r, /^Try again: Photo 1/);
    expect(screen.getByRole('button', { name: /^Photo 1/ })).toBeTruthy();
  });

  it('US1-AS7: gives a board member nothing to change it with', async () => {
    await open(violationDetail({ canManage: false, photos: [] }));
    expect(screen.getByText('Only a Community Manager can change this.')).toBeTruthy();
    expect(screen.queryAllByRole('button')).toEqual([]);
  });

  it('US3-AS1: sends a message after saying who gets it', async () => {
    const r = await open();
    await press(r, 'Send a message');
    expect(within(dialog()).getByText('The owner gets it by email and can reply here.')).toBeTruthy();
    expect(svc.act).not.toHaveBeenCalled();
    fireEvent.input(screen.getByLabelText(/^Message/), { target: { value: 'Any news?' } });
    await press(r, 'Send message');
    const [community, id, action, body] = sent();
    expect([community, id, action, (body as { message: string }).message]).toEqual(['c-sh', 'v-fence', 'messages', 'Any news?']);
    expect((body as { id: string }).id).toMatch(/^[0-9a-f-]{36}$/);
    expect(toasts()).toEqual(['Your message is saved. The owner was emailed.']);
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('US3-AS2: changes the date, and names a wrong one at its field', async () => {
    const r = await open();
    await press(r, 'Change the date');
    expect(screen.getByText('The date is now Jan 15, 2027.')).toBeTruthy();
    fireEvent.input(screen.getByLabelText(/^New fix-by date/), { target: { value: '2026-01-01' } });
    fireEvent.input(screen.getByLabelText(/^Note to the owner/), { target: { value: 'Sorry' } });
    svc.act.and.rejectWith(new HttpErrorResponse({ status: 422, error: { code: 'VALIDATION_ERROR', errors: [{ field: 'fixBy', message: 'Fix by must be today or later.' }] } }));
    await press(r, 'Change date');
    expect(sent().slice(2)).toEqual(['fix-by', { version: 3, fixBy: '2026-01-01', note: 'Sorry' }]);
    expect(screen.getByText('Fix by must be today or later.')).toBeTruthy();
    expect(screen.getByLabelText<HTMLTextAreaElement>(/^Note to the owner/).value).toBe('Sorry');
    svc.act.and.resolveTo(violationDetail({ fixBy: '2027-01-22' }));
    await press(r, 'Change date');
    expect(toasts()).toEqual(['The fix-by date is now Jan 22, 2027. The owner was emailed.']);
  });

  it('US3-AS3, US3-AS4: closes it after saying what happens, then offers only to reopen it', async () => {
    const r = await open();
    await press(r, 'Close violation');
    for (const line of ['The owner gets an email that it is closed.', "The owner can't reply to it any more.", 'The history and photos stay.']) expect(screen.getByText(line)).toBeTruthy();
    expect(svc.act).not.toHaveBeenCalled();
    svc.act.and.resolveTo(CLOSED);
    fireEvent.click(within(dialog()).getByRole('button', { name: 'Close violation' }));
    await settle(r);
    expect(sent().slice(2)).toEqual(['close', { version: 3, note: '' }]);
    expect(screen.getByText('Jan 9, 2027')).toBeTruthy();
    expect(within(screen.getByRole('heading', { level: 1 }).parentElement!).getAllByRole('button').map(b => b.textContent)).toEqual(['Reopen']);

    await press(r, 'Reopen');
    fireEvent.input(screen.getByLabelText(/^Reason/), { target: { value: 'It fell down' } });
    fireEvent.input(screen.getByLabelText(/^New fix-by date/), { target: { value: '2027-02-01' } });
    svc.act.and.resolveTo(violationDetail());
    await press(r, 'Reopen violation');
    expect(sent().slice(2)).toEqual(['reopen', { version: 4, fixBy: '2027-02-01', reason: 'It fell down' }]);
    expect(toasts()[1]).toBe('“Fence needs repair” is open again. The owner was emailed.');
  });

  it('US3-AS3: closes it with a note, and says the owner was emailed', async () => {
    const r = await open();
    await press(r, 'Close violation');
    fireEvent.input(screen.getByLabelText(/^Note to the owner/), { target: { value: 'Thank you.' } });
    svc.act.and.resolveTo(CLOSED);
    fireEvent.click(within(dialog()).getByRole('button', { name: 'Close violation' }));
    await settle(r);
    expect(sent().slice(2)).toEqual(['close', { version: 3, note: 'Thank you.' }]);
    expect(toasts()).toEqual(['“Fence needs repair” is closed. The owner was emailed.']);
    expect(screen.getByText('Jan 9, 2027')).toBeTruthy();
  });

  it('US3-AS5: names the author and time of every status change, whoever made it', async () => {
    await open(violationDetail({
      photos: [],
      entries: [
        entry('reopened', '2027-01-12T16:30:00Z', { authorName: 'Ana Ruiz', fixBy: '2027-02-01', text: 'It fell down' }),
        entry('closed', '2027-01-09T15:00:00Z', { authorName: 'Sam Okafor', text: 'Thank you.' }),
        { ...RECORDED, authorName: 'Rosa Valdez' },
      ],
    }));
    expect(entries().map(e => e.slice(0, 2))).toEqual([
      ['Violation reopened, to fix by Feb 1, 2027', 'Ana Ruiz · Jan 12, 2027, 11:30 AM EST · Email sent to the owner'],
      ['Violation closed', 'Sam Okafor · Jan 9, 2027, 10:00 AM EST · Email sent to the owner'],
      ['Violation recorded, to fix by Jan 8, 2027', 'Rosa Valdez · Dec 16, 2026, 10:01 AM EST · Email sent to the owner'],
    ]);
  });

  it('US3-AS6: when it changed meanwhile, shows what is new and keeps what was typed', async () => {
    const r = await open();
    await press(r, 'Change the date');
    fireEvent.input(screen.getByLabelText(/^Note to the owner/), { target: { value: 'One more week' } });
    svc.act.and.rejectWith(refused(409, 'VIOLATION_CHANGED'));
    await press(r, 'Change date');
    expect(screen.getByText(/the owner replied, or someone changed the violation/)).toBeTruthy();
    svc.get.and.resolveTo(violationDetail({ version: 4, ownerSaysFixed: true, entries: [SAID_FIXED, RECORDED] }));
    await press(r, 'Show what is new');
    expect(screen.getByText(/The owner says this is fixed \(Dec 30, 2026\)/)).toBeTruthy();
    await press(r, 'Change the date');
    expect(screen.getByLabelText<HTMLTextAreaElement>(/^Note to the owner/).value).toBe('One more week');
  });

  for (const [what, err, words, retry] of [
    ['offline', new Error('offline'), "Couldn't save. Check your connection and try again.", true],
    ['no longer a manager', refused(403, 'FORBIDDEN'), 'FORBIDDEN', false],
    ['too many', refused(429, 'RATE_LIMITED'), 'Too many requests. Wait a few minutes, then try again.', true],
  ] as const) {
    it(`explains a change that failed: ${what}`, async () => {
      const r = await open();
      await press(r, 'Send a message');
      svc.act.and.rejectWith(err);
      await press(r, 'Send message');
      expect(screen.getByText(words)).toBeTruthy();
      expect(!!screen.queryByRole('button', { name: 'Send message' })).toBe(retry);
    });
  }

  it("US3-AS8: points to the owner's email when the last one didn't arrive, and not after one that did", async () => {
    const failed = entry('message', '2026-12-20T14:00:00Z', { email: 'failed' });
    const r = await open(violationDetail({ entries: [failed, RECORDED] }));
    expect(screen.getByText(/The owner didn't get your last email/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Check the owner email under Homes' }).getAttribute('href')).toBe('/app/board/settings/homes');
    expect(entries()[0][1]).toBe("Rosa Valdez · Dec 20, 2026, 9:00 AM EST · The email couldn't be delivered");
    r.fixture.componentInstance.violation.set(violationDetail({ entries: [RECORDED, failed] }));
    await settle(r);
    expect(screen.queryByText(/The owner didn't get your last email/)).toBeNull();
  });

  it('US1-AS5: says when the home has no owner email', async () => {
    await open(violationDetail({ entries: [{ ...RECORDED, email: 'noAddress' }] }));
    expect(screen.getByText(/The owner wasn't emailed, because this home has no owner email\./)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Add one under Homes' })).toBeTruthy();
  });

  it('says that an old violation has no history, and when a load failed or is refused', async () => {
    const r = await open(violationDetail({ entries: [], photos: [], ruleCited: null, fixBy: null }));
    expect(screen.getByText('No history was kept when this violation was recorded.')).toBeTruthy();
    expect(screen.getByText('No photos were added.')).toBeTruthy();
    svc.get.and.rejectWith(new Error('offline'));
    await r.fixture.componentInstance.load();
    await settle(r);
    expect(screen.getByText("Couldn't load this violation.")).toBeTruthy();
    svc.get.and.rejectWith(refused(403, 'FORBIDDEN'));
    await press(r, 'Try again');
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });
});
