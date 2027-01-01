import { fireEvent, render, screen, within } from '@testing-library/angular';
import { Home, HomeDetail, HomesService } from '../../../core/services/homes.service';
import { refused } from '../../../../storybook/company-fixtures';
import { HOMES, RETIRED, homeDetail } from '../../../../storybook/homes-fixtures';
import { HomeStatusDialogComponent } from './home-status-dialog.component';

describe('HomeStatusDialogComponent (038 US4)', () => {
  const [RESIDENT, , EMPTY] = HOMES;

  async function open(home: Home, detail: HomeDetail | null = null) {
    const svc = jasmine.createSpyObj<HomesService>('HomesService', ['retire', 'bringBack']);
    const [done, dismissed] = [jasmine.createSpy('done'), jasmine.createSpy('dismissed')];
    const r = await render(HomeStatusDialogComponent, { inputs: { communityId: 'c', home, detail }, on: { done, dismissed }, providers: [{ provide: HomesService, useValue: svc }] });
    const lines = (heading: string) => within(screen.getByRole('heading', { name: heading }).parentElement!).getAllByRole('listitem').map(li => li.textContent);
    const press = async (name: string) => { fireEvent.click(screen.getByRole('button', { name })); await r.fixture.whenStable(); r.fixture.detectChanges(); };
    return { svc, done, dismissed, lines, press };
  }

  it('US4-AS1: for an empty home, lists only what applies', async () => {
    const { lines } = await open(EMPTY, homeDetail(EMPTY));
    expect(lines('What happens')).toEqual(['No more dues are charged to it.']);
    expect(lines("What doesn't change")).toEqual(['It still owes $20.00.', 'Its history stays, and you can bring it back later.']);
  });

  it('US4-AS1: for a home in use, says what ends and who is emailed', async () => {
    const { lines } = await open(RESIDENT, homeDetail(RESIDENT, { autopay: true, openInvitations: 1, balance: 0 }));
    expect(lines('What happens')).toEqual(['No more dues are charged to it.', 'Its autopay ends, and its residents are emailed about it.', 'Its open invitation stops working.']);
    expect(lines("What doesn't change")).toEqual(['It owes nothing.', 'Its residents can still see its history and pay what it owes.', 'Its history stays, and you can bring it back later.']);
  });

  for (const [balance, text] of [[-12.5, 'It still has a credit of $12.50.'], [null, 'Anything it owes stays.']] as const) {
    it(`says "${text}"`, async () => {
      const { lines } = await open(EMPTY, homeDetail(EMPTY, { balance, autopay: true, openInvitations: 2 }));
      expect(lines("What doesn't change")[0]).toBe(text);
      expect(lines('What happens').slice(1)).toEqual(['Its autopay ends.', 'Its open invitations stop working.']);
    });
  }

  it('US4-AS5: says what bringing it back does', async () => {
    const { svc, done, lines, press } = await open(RETIRED);
    expect(lines('What happens')).toEqual(['Dues can be charged to it again.', 'Its owner can be invited.']);
    expect(lines("What doesn't change")[0]).toBe('Autopay stays off until a resident turns it on.');
    svc.bringBack.and.resolveTo(RETIRED);
    await press('Bring back');
    expect(svc.bringBack).toHaveBeenCalledOnceWith('c', 'h20');
    expect(done).toHaveBeenCalledOnceWith('20 Lantern Way is a current home again.');
  });

  it('shows a refusal, and only what can still help', async () => {
    const { svc, done, dismissed, press } = await open(EMPTY, homeDetail(EMPTY));
    svc.retire.and.rejectWith(new Error('offline'));
    await press('Retire home');
    expect(screen.getByRole('alert').textContent).toContain("Couldn't save.");
    svc.retire.and.rejectWith(refused(429, 'RATE_LIMITED'));
    await press('Retire home');
    expect(screen.getByRole('alert').textContent).toContain('Too many requests');
    svc.retire.and.rejectWith({ error: { code: 'COMMUNITY_ARCHIVED', message: 'This community is archived, so it can\'t be changed.' } });
    await press('Retire home');
    expect(screen.getByRole('alert').textContent).toContain('This community is archived');
    await press('Close');
    expect([done.calls.count(), dismissed.calls.count()]).toEqual([0, 1]);
  });
});
