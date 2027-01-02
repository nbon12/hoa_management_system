import { provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { BoardService, MyCommunity } from '../../../core/services/board.service';
import { CommunitiesComponent } from './communities.component';

const MINE: MyCommunity[] = [
  { id: 'c-cp', communityName: 'Cedar Point', role: 'CommunityManager', status: 'Onboarding' },
  { id: 'c-hr', communityName: 'Harbor Row', role: 'BoardMember/CommunityManager', status: 'Active' },
];

describe('CommunitiesComponent (044 US4)', () => {
  let board: jasmine.SpyObj<BoardService>;

  async function open(items: MyCommunity[] | Error = MINE, total = 2) {
    board = jasmine.createSpyObj<BoardService>('BoardService', ['getMyCommunities']);
    if (items instanceof Error) board.getMyCommunities.and.rejectWith(items);
    else board.getMyCommunities.and.callFake(async (limit, offset) => ({ items, total, limit: limit!, offset: offset! }));
    const r = await render(CommunitiesComponent, { providers: [provideRouter([]), { provide: BoardService, useValue: board }] });
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    return r;
  }

  it('US4-AS1, US4-AS2: lists each community once, with my roles in words, and leads to its Community Home', async () => {
    await open();
    const rows = screen.getAllByRole('row').slice(1).map(row => [
      within(row).getByRole('link').textContent, within(row).getByRole('link').getAttribute('href'),
      ...within(row).getAllByRole('cell').map(c => c.textContent!.replace(c.querySelector('.list__cell-label')!.textContent!, '').trim())]);
    expect(rows).toEqual([
      ['Cedar Point', '/app/board/home?community=c-cp', 'Community Manager', 'Onboarding'],
      ['Harbor Row', '/app/board/home?community=c-hr', 'Board Member, Community Manager', 'Active'],
    ]);
  });

  it('US4-AS3: pages through more than 25, to the last one', async () => {
    const all = Array.from({ length: 30 }, (_, i): MyCommunity => ({ id: `c-${i + 1}`, communityName: `Community ${i + 1}`, role: 'BoardMember', status: 'Active' }));
    const r = await open(all.slice(0, 25), 30);
    const names = () => screen.getAllByRole('row').slice(1).map(row => within(row).getByRole('link').textContent);
    expect(names()).toEqual(all.slice(0, 25).map(c => c.communityName));
    board.getMyCommunities.and.callFake(async (limit, offset) => ({ items: all.slice(offset, offset! + limit!), total: 30, limit: limit!, offset: offset! }));
    fireEvent.click(screen.getByRole('button', { name: /^Next/ }));
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    expect(board.getMyCommunities.calls.allArgs()).toEqual([[25, 0], [25, 25]]);
    expect(names()).toEqual(['Community 26', 'Community 27', 'Community 28', 'Community 29', 'Community 30']);
  });

  it("US4-AS4: says that the list couldn't be loaded, never that there is none, and tries again", async () => {
    const r = await open(new Error('offline'));
    expect(screen.getByRole('alert').textContent).toContain("Couldn't load communities.");
    expect(screen.queryByText(/don't serve/)).toBeNull();
    board.getMyCommunities.and.resolveTo({ items: MINE, total: 2, limit: 25, offset: 0 });
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    expect(screen.getByRole('link', { name: 'Cedar Point' })).toBeTruthy();
  });

  it('says so when I serve nowhere', async () => {
    await open([], 0);
    expect(screen.getByText("You don't serve in any community.")).toBeTruthy();
  });
});
