import { fireEvent, render, screen } from '@testing-library/angular';
import { Poll } from '../../../core/models';
import { CommunityService } from '../../../core/services/community.service';
import { refused } from '../../../../storybook/company-fixtures';
import { FEED } from '../../../../storybook/posts-fixtures';
import { AnnouncementsComponent } from './announcements.component';

describe('AnnouncementsComponent (040)', () => {
  let getAnnouncements: jasmine.Spy;
  const POLL: Poll = { question: 'Which first?', options: [{ label: 'Playground', percent: 60 }], totalVotes: 5, closesLabel: 'Closes June 30' };

  async function open(feed: typeof FEED | object = FEED, poll: Poll | null = POLL) {
    getAnnouncements = jasmine.createSpy();
    if (Array.isArray(feed)) getAnnouncements.and.resolveTo(feed); else getAnnouncements.and.rejectWith(feed);
    const r = await render(AnnouncementsComponent, {
      providers: [{ provide: CommunityService, useValue: { getAnnouncements, getPoll: () => Promise.resolve(poll) } }],
    });
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    return r;
  }
  const titles = () => screen.queryAllByRole('article').map(a => a.querySelector('h2')!.textContent);

  it('US1-AS6: keeps the order of the server, pinned first, with who wrote each and when', async () => {
    const r = await open();
    expect(titles()).toEqual(['Pool opens Saturday', 'Water off on Monday']);
    expect(screen.getByText('pinned')).toBeTruthy();
    expect(screen.getByText('Morgan Reyes')).toBeTruthy();
    expect(screen.getByText('Dec 28, 2026, 8:30 PM EST')).toBeTruthy();
    expect(screen.getByText(/Bring your key card/).textContent).toBe('The pool opens at 9:00 AM.\nBring your key card.');
    expect(r.container.textContent).toContain('Which first?');
  });

  it('FR-015: shows no control that does nothing, and no empty poll', async () => {
    const r = await open(FEED, null);
    expect(r.container.textContent).not.toMatch(/subscribe|read more|poll|💬|❤/i);
  });

  it('filters by category', async () => {
    const r = await open();
    fireEvent.click(screen.getByRole('button', { name: 'Emergencies' }));
    r.fixture.detectChanges();
    expect(titles()).toEqual(['Water off on Monday']);
    fireEvent.click(screen.getByRole('button', { name: 'Board' }));
    r.fixture.detectChanges();
    expect(screen.getByText('No announcements in this category.')).toBeTruthy();
  });

  it('says when nothing was posted, could not load, or is refused', async () => {
    const r = await open([]);
    expect(screen.getByText('Nothing has been posted yet.')).toBeTruthy();
    for (const [err, words] of [[new Error('offline'), "Couldn't load announcements."], [refused(403, 'FORBIDDEN'), "You don't have access to this."]] as const) {
      getAnnouncements.and.rejectWith(err);
      await r.fixture.componentInstance.load();
      r.fixture.detectChanges();
      expect(screen.getByText(words)).toBeTruthy();
    }
  });
});
