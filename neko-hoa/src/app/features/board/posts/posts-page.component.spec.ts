import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { AuthService } from '../../../core/services/auth.service';
import { PostMailService, PostMailState } from '../../../core/services/post-mail.service';
import { PostsPage, PostsService } from '../../../core/services/posts.service';
import { ToastService } from '../../../core/services/toast.service';
import { authServiceStub, refused } from '../../../../storybook/company-fixtures';
import { SEARCH_PAUSE_MS } from '../../../shared/patterns/list-table.component';
import { MORGAN, NO_POSTS, post, postRoute, postsPage } from '../../../../storybook/posts-fixtures';
import { PostsPageComponent } from './posts-page.component';

describe('PostsPageComponent (040 US1)', () => {
  let svc: jasmine.SpyObj<PostsService>;
  let navigate: jasmine.Spy;

  async function open(page: PostsPage | object = postsPage(), user = MORGAN) {
    svc = jasmine.createSpyObj<PostsService>('PostsService', ['list', 'remove', 'sendEmails']);
    if ('items' in page) svc.list.and.resolveTo(page as PostsPage); else svc.list.and.rejectWith(page);
    svc.remove.and.resolveTo({ notified: 0 });
    svc.sendEmails.and.resolveTo({ total: 0, sent: 0, failed: 0, remaining: 0 });
    const r = await render(PostsPageComponent, {
      providers: [provideRouter([]), postRoute(), { provide: PostsService, useValue: svc }, { provide: AuthService, useValue: authServiceStub(user) }],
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
  const row = (title: string) => screen.getByRole('link', { name: title }).closest('tr')!;
  const cells = (title: string) => within(row(title)).getAllByRole('cell').map(c => c.textContent!.replace(c.querySelector('.list__cell-label')!.textContent!, '').replace(/\s+/g, ' ').trim());
  const toasts = () => TestBed.inject(ToastService).toasts().map(t => t.message);
  afterEach(() => TestBed.inject(ToastService).clear());

  it('US1-AS10: says what each post is, its status and what its date means, in community time', async () => {
    await open();
    expect(cells('Spring cleanup day')).toEqual(['Event', 'ScheduledResidents see it Jan 15, 2027, 8:00 AM EST', 'Starts Mar 20, 2027, 9:00 AM EDT', '0', 'Remove']);
    expect(cells('Annual meeting').slice(0, 4)).toEqual(['Event', 'Published', 'Starts Jan 14, 2027, 7:00 PM EST', '32']);
    expect(cells('Gate code change').slice(0, 4)).toEqual(['Announcement', 'ScheduledResidents see it Jan 2, 2027, 8:00 AM EST', '–', '–']);
    expect(cells('Pool opens Saturday')[2]).toBe('Published Dec 28, 2026, 10:04 AM EST');
    expect(within(row('Pool opens Saturday')).getByText('Pinned')).toBeTruthy();
    expect(cells('Landscaping schedule').slice(1, 3)).toEqual(['Draft', 'Edited Dec 20, 2026, 3:15 PM EST']);
    expect(screen.getByRole('link', { name: 'Annual meeting' }).getAttribute('href')).toBe('/app/board/posts/events/p-meeting');
    expect(screen.getByRole('link', { name: 'Gate code change' }).getAttribute('href')).toBe('/app/board/posts/announcements/p-gate');
    expect(screen.getByRole('link', { name: 'Write an announcement' }).getAttribute('href')).toBe('/app/board/posts/announcements/new');
    expect(screen.getByRole('link', { name: 'Add an event' }).getAttribute('href')).toBe('/app/board/posts/events/new');
    expect(screen.getAllByRole('button', { name: /· \d/ }).map(b => b.textContent)).toEqual(['All · 5', 'Published · 2', 'Scheduled · 2', 'Drafts · 1']);
  });

  it('US1-AS10: filtering, sorting and paging ask the server', async () => {
    const r = await open(postsPage(undefined, { total: 60 }));
    expect(svc.list.calls.mostRecent().args).toEqual(['c-sh', { filter: 'all', search: '', sort: 'date', dir: 'desc', offset: 0 }]);
    fireEvent.click(screen.getByRole('button', { name: /^Next/ }));
    expect(svc.list.calls.mostRecent().args[1]?.offset).toBe(25);
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Drafts · 1' }));
    expect(svc.list.calls.mostRecent().args[1]).toEqual({ filter: 'draft', search: '', sort: 'date', dir: 'desc', offset: 0 });
    fireEvent.click(screen.getByRole('button', { name: 'Title' }));
    expect(svc.list.calls.mostRecent().args[1]).toEqual({ filter: 'draft', search: '', sort: 'title', dir: 'asc', offset: 0 });
    r.fixture.componentInstance.ask({ search: 'pool' });
    expect(svc.list.calls.mostRecent().args[1]?.search).toBe('pool');
  });

  it('US1-AS10: searches by title from the search box, from the first page', async () => {
    const r = await open(postsPage(undefined, { total: 60 }));
    fireEvent.click(screen.getByRole('button', { name: /^Next/ }));
    await settle(r);
    const box = screen.getByRole('searchbox', { name: 'Search posts' }) as HTMLInputElement;
    expect(box.placeholder).toBe('Title');
    fireEvent.input(box, { target: { value: 'pool' } });
    await new Promise(done => setTimeout(done, SEARCH_PAUSE_MS + 50));
    expect(svc.list.calls.mostRecent().args).toEqual(['c-sh', { filter: 'all', search: 'pool', sort: 'date', dir: 'desc', offset: 0 }]);
  });

  it('offers both kinds when nothing has been posted', async () => {
    await open(NO_POSTS);
    expect(screen.getByText('Nothing has been posted yet.')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Write an announcement' }).getAttribute('href')).toBe('/app/board/posts/announcements/new');
    expect(screen.getByRole('link', { name: 'Add an event' }).getAttribute('href')).toBe('/app/board/posts/events/new');
    expect(screen.queryByRole('searchbox')).toBeNull();
  });

  it('US1-AS8: removes a post only after saying what happens', async () => {
    const r = await open();
    fireEvent.click(screen.getByRole('button', { name: 'Remove Pool opens Saturday' }));
    await settle(r);
    const dialog = screen.getByRole('dialog', { name: 'Remove “Pool opens Saturday”?' });
    expect(within(dialog).getByText('Residents can no longer see it.')).toBeTruthy();
    expect(within(dialog).getByText("You can't bring it back.")).toBeTruthy();
    expect(within(dialog).getByText("Emails already sent can't be called back.")).toBeTruthy();
    expect(svc.remove).not.toHaveBeenCalled();

    fireEvent.click(within(dialog).getByRole('button', { name: 'Remove announcement' }));
    await settle(r);

    expect(svc.remove).toHaveBeenCalledOnceWith('c-sh', 'announcement', 'p-pool');
    expect(toasts()).toEqual(['“Pool opens Saturday” is removed.']);
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(svc.list).toHaveBeenCalledTimes(2);
  });

  it('says what removing a scheduled post or an event means, and cancels', async () => {
    const r = await open();
    fireEvent.click(screen.getByRole('button', { name: 'Remove Gate code change' }));
    await settle(r);
    expect(screen.getByText('Residents will never see it.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Remove Annual meeting' }));
    await settle(r);
    expect(screen.getByText("It leaves the residents' calendar.")).toBeTruthy();
    expect(svc.remove).not.toHaveBeenCalled();
  });

  it('US4-AS6: says who is told that an event will not take place, and has the emails sent', async () => {
    const soon = new Date(Date.now() + 86_400_000).toISOString();
    const r = await open(postsPage([post('p1', 'Annual meeting', { kind: 'event', date: soon, going: 32 }), post('p2', 'Book club', { kind: 'event', date: soon, going: 1 })]));
    svc.remove.and.resolveTo({ notified: 32 });
    fireEvent.click(screen.getByRole('button', { name: 'Remove Book club' }));
    await settle(r);
    expect(screen.getByText("The person who is going gets an email that it won't take place.")).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    await settle(r);
    fireEvent.click(screen.getByRole('button', { name: 'Remove Annual meeting' }));
    await settle(r);
    expect(screen.getByText("The 32 people who are going get an email that it won't take place.")).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Remove event' }));
    await settle(r);
    expect(toasts()).toEqual(['“Annual meeting” is removed. 32 people are being emailed.']);
    expect(svc.sendEmails).toHaveBeenCalledOnceWith('c-sh', 'p1');
  });

  for (const [what, err, words, retry] of [
    ['gone already', refused(403, 'FORBIDDEN'), "You can't remove this any more. Someone may have removed it already.", false],
    ['offline', new Error('offline'), "Couldn't save. Check your connection and try again.", true],
    ['too many', refused(429, 'RATE_LIMITED'), 'Too many requests. Wait a few minutes, then try again.', true],
  ] as const) {
    it(`explains a removal that failed: ${what}`, async () => {
      const r = await open();
      svc.remove.and.rejectWith(err);
      fireEvent.click(screen.getByRole('button', { name: 'Remove Annual meeting' }));
      await settle(r);
      fireEvent.click(screen.getByRole('button', { name: 'Remove event' }));
      await settle(r);
      expect(screen.getByText(words)).toBeTruthy();
      expect(!!screen.queryByRole('button', { name: 'Remove event' })).toBe(retry);
    });
  }

  it('shows a failed load with a way to try again, and a refusal without one', async () => {
    const r = await open(new Error('offline'));
    expect(screen.getByText("Couldn't load posts.")).toBeTruthy();
    svc.list.and.rejectWith(refused(403, 'FORBIDDEN'));
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await settle(r);
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });

  it('US3-AS1: says how the emails are going, and how many could not be delivered', async () => {
    const r = await open();
    const mail = TestBed.inject(PostMailService);
    const says = (state: Partial<PostMailState>) => {
      mail.state.set({ title: 'Pool', total: 131, sent: 131, failed: 0, phase: 'done', ...state });
      r.fixture.detectChanges();
      return screen.getAllByRole('status')[0].textContent!.replace(/\s+/g, ' ').trim();
    };
    expect(says({ sent: 50, phase: 'sending' })).toBe('“Pool” is published. Emailing residents: 50 of 131 sent. You can keep working.');
    expect(says({})).toBe('“Pool” is published. 131 residents were emailed.');
    expect(says({ total: 1, sent: 1 })).toBe('“Pool” is published. 1 resident was emailed.');
    expect(says({ sent: 128, failed: 3 })).toBe("“Pool” is published. 128 of 131 emails were sent, and 3 couldn't be delivered.");
    expect(says({ sent: 50, phase: 'waiting' })).toBe('“Pool” is published. 50 of 131 emails were sent. The rest go out within half an hour.');
    r.fixture.destroy();
    expect(mail.state()).toBeNull();
  });

  it('asks for a community first when there is none', async () => {
    await open(postsPage(), { ...MORGAN, memberships: [] });
    expect(navigate).toHaveBeenCalledWith(['/app/board/communities']);
    expect(svc.list).not.toHaveBeenCalled();
  });
});
