import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { fireEvent, render, screen } from '@testing-library/angular';
import { AuthService } from '../../../core/services/auth.service';
import { PostKind, PostsService } from '../../../core/services/posts.service';
import { ToastService } from '../../../core/services/toast.service';
import { authServiceStub, refused } from '../../../../storybook/company-fixtures';
import { GOERS, MORGAN, announcementDetail, eventDetail, postRoute } from '../../../../storybook/posts-fixtures';
import { PostPageComponent } from './post-page.component';

describe('PostPageComponent (040 US1, US2)', () => {
  let svc: jasmine.SpyObj<PostsService>;
  let navigate: jasmine.Spy;

  async function open(kind: PostKind = 'announcement', existing?: ReturnType<typeof announcementDetail | typeof eventDetail> | object) {
    svc = jasmine.createSpyObj<PostsService>('PostsService', ['get', 'options', 'add', 'save', 'remove', 'sendEmails', 'going']);
    svc.options.and.resolveTo({ timeZoneId: 'America/New_York', announcementRecipients: 131, eventRecipients: 90 });
    svc.sendEmails.and.resolveTo({ total: 131, sent: 131, failed: 0, remaining: 0 });
    if (existing) { if ('version' in existing) svc.get.and.resolveTo(existing as never); else svc.get.and.rejectWith(existing); }
    svc.add.and.resolveTo(kind === 'event' ? eventDetail() : announcementDetail());
    svc.save.and.resolveTo(kind === 'event' ? eventDetail() : announcementDetail());
    svc.remove.and.resolveTo({ notified: 0 });
    svc.going.and.resolveTo({ items: GOERS, total: 32, limit: 25, offset: 0 });
    const r = await render(PostPageComponent, {
      providers: [provideRouter([]), postRoute(kind, existing ? 'p1' : undefined), { provide: PostsService, useValue: svc }, { provide: AuthService, useValue: authServiceStub(MORGAN) }],
      configureTestBed: bed => { navigate = spyOn(bed.inject(Router), 'navigate').and.resolveTo(true); },
    });
    await settle(r);
    return r;
  }
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    await new Promise(done => setTimeout(done));
    r.fixture.detectChanges();
  }
  const type = (label: RegExp, value: string) => fireEvent.input(screen.getByLabelText(label), { target: { value } });
  const value = (label: RegExp) => screen.getByLabelText<HTMLInputElement>(label).value;
  const press = async (r: Parameters<typeof settle>[0], name: string) => { fireEvent.click(screen.getByRole('button', { name })); await settle(r); };
  const toasts = () => TestBed.inject(ToastService).toasts().map(t => t.message);
  const LIST = ['/app/board/posts'];
  afterEach(() => TestBed.inject(ToastService).clear());

  it('US1-AS1: publishes an announcement with what was typed, then goes back to the list', async () => {
    const r = await open();
    expect(screen.getByRole('heading', { level: 1, name: 'Write an announcement' })).toBeTruthy();
    type(/^Title/, 'Pool opens Saturday');
    type(/^Message/, 'At 9:00 AM.');
    fireEvent.change(screen.getByLabelText(/^Category/), { target: { value: 'Events' } });
    fireEvent.click(screen.getByRole('checkbox', { name: /Pin it to the top/ }));

    await press(r, 'Publish');

    const [community, kind, input] = svc.add.calls.mostRecent().args;
    expect([community, kind]).toEqual(['c-sh', 'announcement']);
    expect(input.id).toMatch(/^[0-9a-f-]{36}$/);
    expect({ ...input, id: undefined }).toEqual({
      id: undefined, title: 'Pool opens Saturday', body: 'At 9:00 AM.', category: 'Events', pinned: true, publish: 'now', publishAt: null, timeZoneId: 'America/New_York', emailResidents: false,
    });
    expect(toasts()).toEqual(['“Pool opens Saturday” is published.']);
    expect(navigate).toHaveBeenCalledWith(LIST);
  });

  it('US1-AS2: schedules for a time typed in the community zone', async () => {
    const r = await open();
    svc.add.and.resolveTo(announcementDetail({ status: 'scheduled', publishedAt: '2027-01-02T13:00:00Z' }));
    expect(screen.queryByLabelText(/Residents see it from/)).toBeNull();
    fireEvent.click(screen.getByRole('radio', { name: /At a date and time/ }));
    r.fixture.detectChanges();
    expect(screen.getByText('Eastern Time (New York).')).toBeTruthy();
    type(/Residents see it from/, '2027-01-02T08:00');

    await press(r, 'Schedule');

    expect(svc.add.calls.mostRecent().args[2]).toEqual(jasmine.objectContaining({ publish: 'at', publishAt: '2027-01-02T08:00' }));
    expect(toasts()).toEqual(['“Pool opens Saturday” is scheduled. Residents see it Jan 2, 2027, 8:00 AM EST.']);
  });

  it('US1-AS3: saves a draft, and publishes it later', async () => {
    const draft = announcementDetail({ status: 'draft', publishAt: null, publishedAt: null, version: 4 });
    const r = await open('announcement', draft);
    expect(screen.getByText("Residents can't see it.")).toBeTruthy();
    svc.save.and.resolveTo(draft);
    await press(r, 'Save as draft');
    expect(svc.save.calls.mostRecent().args).toEqual(['c-sh', 'announcement', 'p-pool', jasmine.objectContaining({ publish: 'draft', version: 4 })]);
    expect(toasts()).toEqual(["“Pool opens Saturday” is saved as a draft. Residents can't see it."]);

    svc.save.and.resolveTo(announcementDetail());
    await press(r, 'Publish');
    expect(svc.save.calls.mostRecent().args[3].publish).toBe('now');
    expect(toasts()[1]).toBe('“Pool opens Saturday” is published.');
  });

  it('opens a scheduled one with its time, ready to change', async () => {
    await open('announcement', announcementDetail({ status: 'scheduled', publishAt: '2027-01-02T08:00', publishedAt: '2027-01-02T13:00:00Z' }));
    expect(screen.getByText('Residents see it Jan 2, 2027, 8:00 AM EST.')).toBeTruthy();
    expect(value(/Residents see it from/)).toBe('2027-01-02T08:00');
    expect(screen.getByRole('button', { name: 'Schedule' })).toBeTruthy();
  });

  it('US1-AS5: a published one has no publishing choices', async () => {
    const r = await open('announcement', announcementDetail());
    expect(screen.getByText('Since Dec 28, 2026, 10:04 AM EST, by Rosa Valdez.')).toBeTruthy();
    expect(screen.queryByRole('radio')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Save as draft' })).toBeNull();
    type(/^Message/, 'At 10:00 AM.');
    await press(r, 'Save changes');
    expect(svc.save.calls.mostRecent().args[3]).toEqual(jasmine.objectContaining({ body: 'At 10:00 AM.', version: 3, pinned: true }));
    expect(toasts()).toEqual(['Your changes to “Pool opens Saturday” are saved.']);
  });

  it('US1-AS7: when someone else changed it, keeps what was typed and offers their version', async () => {
    const r = await open('announcement', announcementDetail());
    svc.save.and.rejectWith(refused(409, 'POST_CHANGED'));
    type(/^Title/, 'My title');
    await press(r, 'Save changes');
    expect(screen.getByText("Someone else changed this announcement while you were editing. Your changes aren't saved.")).toBeTruthy();
    expect(value(/^Title/)).toBe('My title');
    expect(screen.getByRole('link', { name: 'See their version in a new tab' }).getAttribute('target')).toBe('_blank');
    expect(navigate).not.toHaveBeenCalledWith(LIST);

    svc.get.and.resolveTo(announcementDetail({ title: 'Their title', version: 4 }));
    await press(r, 'Discard my changes and reload');
    expect(value(/^Title/)).toBe('Their title');
    expect(screen.queryByText(/Someone else changed/)).toBeNull();
  });

  it('a new one whose first copy arrived after all says where it is', async () => {
    const r = await open();
    svc.add.and.rejectWith(refused(409, 'POST_CHANGED'));
    await press(r, 'Publish');
    expect(screen.getByText('An earlier copy of this announcement was already saved. Open it from Announcements and events to change it.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Discard my changes and reload' })).toBeNull();
  });

  it('US1-AS8: removes it from its own page, after asking', async () => {
    const r = await open('event', eventDetail());
    await press(r, 'Remove event');
    expect(screen.getByRole('dialog', { name: 'Remove “Annual meeting”?' })).toBeTruthy();
    expect(svc.remove).not.toHaveBeenCalled();
    fireEvent.click(screen.getAllByRole('button', { name: 'Remove event' }).at(-1)!);
    await settle(r);
    expect(svc.remove).toHaveBeenCalledOnceWith('c-sh', 'event', 'p-meeting');
    expect(navigate).toHaveBeenCalledWith(LIST);
  });

  it('US1-AS9: names each problem at its field, and keeps what was typed', async () => {
    const r = await open();
    svc.add.and.rejectWith({ error: { code: 'VALIDATION_ERROR', message: '', errors: [{ field: 'title', message: 'Enter a title.' }, { field: 'body', message: 'Enter a message.' }] } });
    fireEvent.click(screen.getByRole('checkbox', { name: /Pin it/ }));
    await press(r, 'Publish');
    expect(screen.getByText('Fix 2 problems to continue')).toBeTruthy();
    expect(screen.getByLabelText(/^Title/).getAttribute('aria-invalid')).toBe('true');
    expect(screen.getByLabelText(/^Message/).getAttribute('aria-invalid')).toBe('true');
    expect(screen.getByRole<HTMLInputElement>('checkbox', { name: /Pin it/ }).checked).toBeTrue();
  });

  it('US2-AS1: publishes an event with its start as typed', async () => {
    const r = await open('event');
    type(/^Title/, 'Annual meeting');
    type(/^Starts/, '2027-01-14T19:00');
    type(/^Place/, 'Clubhouse');
    type(/^Details/, 'We vote.');
    fireEvent.click(screen.getByRole('checkbox', { name: /Ask residents/ }));
    await press(r, 'Publish');
    expect({ ...svc.add.calls.mostRecent().args[2], id: undefined }).toEqual({
      id: undefined, title: 'Annual meeting', category: 'Board', publish: 'now', publishAt: null, timeZoneId: 'America/New_York', emailResidents: false, startsAt: '2027-01-14T19:00', location: 'Clubhouse',
      description: 'We vote.', rsvpEnabled: true,
    });
  });

  it('US3-AS1: says how many would be emailed, and asks before it sends anything', async () => {
    const r = await open();
    expect(screen.getByText('Goes to 131 residents.')).toBeTruthy();
    fireEvent.click(screen.getByRole('checkbox', { name: /Also email it/ }));
    type(/^Title/, 'Pool opens Saturday');
    await press(r, 'Publish');
    expect(screen.getByRole('dialog', { name: 'Publish “Pool opens Saturday”?' })).toBeTruthy();
    expect(screen.getByText('131 residents get an email with the whole message.')).toBeTruthy();
    expect(svc.add).not.toHaveBeenCalled();
    fireEvent.click(screen.getAllByRole('button', { name: 'Cancel' }).at(-1)!);
    await settle(r);
    expect(svc.add).not.toHaveBeenCalled();

    svc.add.and.resolveTo(announcementDetail({ emailResidents: true, emailedCount: 131 }));
    await press(r, 'Publish');
    await press(r, 'Publish and email');

    expect(svc.add.calls.mostRecent().args[2]).toEqual(jasmine.objectContaining({ publish: 'now', emailResidents: true }));
    expect(svc.sendEmails).toHaveBeenCalledOnceWith('c-sh', 'p-pool');
    expect(toasts()).toEqual([]); // the list says it instead
  });

  it('US3-AS3: scheduling with the email asks too, and sends nothing yet', async () => {
    const r = await open('event');
    fireEvent.click(screen.getByRole('checkbox', { name: /Also email it/ }));
    fireEvent.click(screen.getByRole('radio', { name: /At a date and time/ }));
    r.fixture.detectChanges();
    expect(screen.getByText('Goes to everyone who is a resident then, 90 today, within half an hour of that time.')).toBeTruthy();
    await press(r, 'Schedule');
    expect(screen.getByText('Everyone who is a resident then gets an email, 90 today.')).toBeTruthy();
    svc.add.and.resolveTo(eventDetail({ status: 'scheduled', emailResidents: true }));
    await press(r, 'Schedule with email');
    expect(svc.add.calls.mostRecent().args[2]).toEqual(jasmine.objectContaining({ publish: 'at', emailResidents: true }));
    expect(svc.sendEmails).not.toHaveBeenCalled();
    expect(toasts().length).toBe(1);
  });

  it('asks nothing when no resident would get it, or for a draft', async () => {
    const r = await open();
    fireEvent.click(screen.getByRole('checkbox', { name: /Also email it/ }));
    await press(r, 'Save as draft');
    expect(svc.add.calls.mostRecent().args[2].publish).toBe('draft');
    r.fixture.componentInstance.recipients.set(0);
    r.fixture.detectChanges();
    expect(screen.getByText('No resident would get it yet.')).toBeTruthy();
    await press(r, 'Publish');
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(svc.add).toHaveBeenCalledTimes(2);
  });

  it('says when emails are still going out, or could not be delivered', async () => {
    const r = await open('announcement', announcementDetail({ emails: { total: 131, sent: 50, failed: 0, remaining: 81 } }));
    expect(screen.getByText(/Emails: 50 of 131 sent so far\./)).toBeTruthy();
    svc.get.and.resolveTo(announcementDetail({ emails: { total: 131, sent: 0, failed: 131, remaining: 0 } }));
    await r.fixture.componentInstance.load();
    r.fixture.detectChanges();
    expect(screen.getByText(/Emailed to 0 of 131 residents\. 131 couldn't be delivered\./)).toBeTruthy();
  });

  it('a published one says how many were emailed, and can not be emailed again', async () => {
    const r = await open('announcement', announcementDetail({ emailResidents: true, emailedCount: 131, emails: { total: 131, sent: 131, failed: 0, remaining: 0 } }));
    expect(screen.getByText('Since Dec 28, 2026, 10:04 AM EST, by Rosa Valdez. Emailed to 131 residents.')).toBeTruthy();
    expect(screen.queryByRole('checkbox', { name: /Also email it/ })).toBeNull();
    svc.save.and.resolveTo(announcementDetail({ emailResidents: true, emailedCount: 131 }));
    await press(r, 'Save changes');
    expect(svc.sendEmails).not.toHaveBeenCalled();
    expect(toasts()).toEqual(['Your changes to “Pool opens Saturday” are saved.']);
  });

  describe('an event people are going to (US4)', () => {
    const soon = new Date(Date.now() + 86_400_000).toISOString();

    it('US4-AS2: shows who is coming beside the form', async () => {
      await open('event', eventDetail({ eventDate: soon }));
      expect(screen.getByRole('region', { name: 'Who is coming' }).textContent).toContain('Maya Ortiz');
      expect(screen.getByText('The 32 people who are going get an email if you change the time or place.')).toBeTruthy();
    });

    it('US4-AS5: asks before a new time or place, and has the emails sent', async () => {
      const r = await open('event', eventDetail({ eventDate: soon }));
      type(/^Place/, 'Pool house');
      await press(r, 'Save changes');
      expect(screen.getByRole('dialog', { name: 'Change “Annual meeting”?' })).toBeTruthy();
      expect(screen.getByText('The 32 people who are going get an email with them.')).toBeTruthy();
      expect(svc.save).not.toHaveBeenCalled();

      svc.save.and.resolveTo(eventDetail({ notified: 32 }));
      await press(r, 'Save and email them');
      expect(svc.save.calls.mostRecent().args[3].location).toBe('Pool house');
      expect(svc.sendEmails).toHaveBeenCalledOnceWith('c-sh', 'p-meeting');
      expect(toasts()).toEqual(['Your changes to “Annual meeting” are saved. 32 people are being emailed.']);
    });

    it('US4-AS5: other changes ask nothing', async () => {
      const r = await open('event', eventDetail({ eventDate: soon, going: 1 }));
      type(/^Details/, 'New agenda.');
      fireEvent.click(screen.getByRole('checkbox', { name: /Ask residents/ }));
      r.fixture.detectChanges();
      expect(screen.getByText("Residents can't answer any more. The answers are kept, and the person who is going still hears if the event changes.")).toBeTruthy();
      await press(r, 'Save changes');
      expect(screen.queryByRole('dialog')).toBeNull();
      expect(svc.save.calls.mostRecent().args[3]).toEqual(jasmine.objectContaining({ description: 'New agenda.', rsvpEnabled: false }));
      expect(svc.sendEmails).not.toHaveBeenCalled();
    });

    it('one that is over tells nobody, and a draft shows no list', async () => {
      const r = await open('event', eventDetail({ eventDate: '2020-01-01T00:00:00Z' }));
      expect(screen.queryByText(/get an email if you change/)).toBeNull();
      svc.get.and.resolveTo(eventDetail({ status: 'draft', going: 0 }));
      await r.fixture.componentInstance.load();
      r.fixture.detectChanges();
      expect(screen.queryByRole('region', { name: 'Who is coming' })).toBeNull();
    });
  });

  for (const [what, err, words] of [
    ['a refusal in the server\'s words', { error: { code: 'COMMUNITY_ARCHIVED', message: "This community is archived, so it can't be changed." } }, "This community is archived, so it can't be changed."],
    ['too many emailed posts', { error: { code: 'POST_EMAIL_LIMIT', message: "This wasn't saved. Residents can be emailed about 10 posts a day." } }, "This wasn't saved. Residents can be emailed about 10 posts a day."],
    ['too many saves', refused(429, 'RATE_LIMITED'), 'Too many requests. Wait a few minutes, then try again.'],
    ['no connection', new Error('offline'), "Couldn't save. Check your connection and try again."],
    ['access lost', refused(403, 'FORBIDDEN'), "You don't have access to this."],
  ] as const) {
    it(`explains a save that failed: ${what}`, async () => {
      const r = await open();
      svc.add.and.rejectWith(err);
      await press(r, 'Publish');
      expect(screen.getByText(words)).toBeTruthy();
      expect(toasts()).toEqual([]);
    });
  }

  it('shows a failed load, and loads again', async () => {
    const r = await open('event', new Error('offline'));
    expect(screen.getByText("Couldn't load this event.")).toBeTruthy();
    svc.get.and.rejectWith(refused(403, 'FORBIDDEN'));
    await press(r, 'Try again');
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });

  it('does not pull back a person who left while it was saving', async () => {
    const r = await open();
    let done!: (v: never) => void;
    svc.add.and.returnValue(new Promise(ok => { done = ok; }));
    fireEvent.click(screen.getByRole('button', { name: 'Publish' }));
    const page = r.fixture.componentInstance;
    void page.save('now');
    r.fixture.destroy();
    done(announcementDetail() as never);
    await new Promise(ok => setTimeout(ok));
    expect(svc.add).toHaveBeenCalledTimes(1);
    expect(navigate).not.toHaveBeenCalledWith(LIST);
  });
});
