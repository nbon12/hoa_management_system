import { fireEvent, render, screen } from '@testing-library/angular';
import { PostsService } from '../../../core/services/posts.service';
import { refused } from '../../../../storybook/company-fixtures';
import { GOERS } from '../../../../storybook/posts-fixtures';
import { EventGoingComponent } from './event-going.component';

describe('EventGoingComponent (040 US4-AS2)', () => {
  let going: jasmine.Spy;
  async function open(answer: Promise<unknown>) {
    going = jasmine.createSpy().and.returnValue(answer);
    const r = await render(EventGoingComponent, { inputs: { communityId: 'c-sh', eventId: 'e1' }, providers: [{ provide: PostsService, useValue: { going } }] });
    await settle(r);
    return r;
  }
  async function settle(r: { fixture: { whenStable(): Promise<unknown>; detectChanges(): void } }) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
  }
  const page = (items: unknown[], total: number) => Promise.resolve({ items, total, limit: 25, offset: 0 });
  const rows = () => screen.getAllByRole('row').slice(1).map(r => r.textContent);

  it('names each person and their home, and shows more when asked', async () => {
    const r = await open(page(GOERS.slice(0, 2), 3));
    expect(screen.getByText('3 going')).toBeTruthy();
    expect(rows()).toEqual(['Ana Lindqvist14 Lantern Way', 'Maya Ortiz12 Lantern Way']);

    going.and.rejectWith(new Error('offline'));
    fireEvent.click(screen.getByRole('button', { name: 'Show more' }));
    await settle(r);
    expect(screen.getByText("Couldn't load more. Try again.")).toBeTruthy();

    going.and.returnValue(page(GOERS.slice(2), 3));
    fireEvent.click(screen.getByRole('button', { name: 'Show more' }));
    await settle(r);
    expect(going.calls.mostRecent().args).toEqual(['c-sh', 'e1', 2]);
    expect(rows().length).toBe(3);
    expect(screen.queryByRole('button', { name: 'Show more' })).toBeNull();
  });

  it('says so when nobody is, or it could not load, or is refused', async () => {
    const r = await open(page([], 0));
    expect(screen.getByText('Nobody has answered “Going” yet.')).toBeTruthy();
    for (const [err, words] of [[new Error('offline'), "Couldn't load who is coming."], [refused(403, 'FORBIDDEN'), "You don't have access to this."]] as const) {
      going.and.rejectWith(err);
      await r.fixture.componentInstance.load();
      r.fixture.detectChanges();
      expect(screen.getByText(words)).toBeTruthy();
    }
  });
});
