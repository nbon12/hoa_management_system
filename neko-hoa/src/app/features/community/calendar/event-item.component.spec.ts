import { fireEvent, render, screen } from '@testing-library/angular';
import { CalendarEvent } from '../../../core/models';
import { CommunityService } from '../../../core/services/community.service';
import { refused } from '../../../../storybook/company-fixtures';
import { calendarEvent } from '../../../../storybook/posts-fixtures';
import { EventItemComponent } from './event-item.component';

describe('EventItemComponent (040 US4)', () => {
  let answerEvent: jasmine.Spy;
  const soon = new Date(Date.now() + 86_400_000).toISOString();

  async function open(over: Partial<CalendarEvent> = {}) {
    answerEvent = jasmine.createSpy().and.resolveTo();
    // As the calendar does: the changed event comes back in.
    const r = await render(EventItemComponent, {
      inputs: { event: calendarEvent('e1', 'Annual meeting', soon, soon.slice(0, 10), { rsvpEnabled: true, going: 32, ...over }) },
      on: { changed: (e: CalendarEvent) => r.fixture.componentRef.setInput('event', e) },
      providers: [{ provide: CommunityService, useValue: { answerEvent } }],
    });
    return r;
  }
  const button = (name: string) => screen.getByRole('button', { name: `${name} to Annual meeting` });
  const press = async (r: Awaited<ReturnType<typeof open>>, name: string) => {
    fireEvent.click(button(name));
    await r.fixture.whenStable();
    r.fixture.detectChanges();
  };

  it('US4-AS1: saves an answer, shows it, and lets the person change it', async () => {
    const r = await open();
    expect(screen.getByText('32 going')).toBeTruthy();
    expect(button('Going').getAttribute('aria-pressed')).toBe('false');

    await press(r, 'Going');
    expect(answerEvent).toHaveBeenCalledOnceWith('e1', true);
    expect(button('Going').getAttribute('aria-pressed')).toBe('true');
    expect(screen.getByText('33 going, and you are one of them')).toBeTruthy();
    expect(screen.getByText('You can change your answer until the event starts.')).toBeTruthy();

    await press(r, 'Not going');
    expect(answerEvent.calls.mostRecent().args).toEqual(['e1', false]);
    expect(screen.getByText("32 going. You said you're not going.")).toBeTruthy();
  });

  it('the same answer again sends nothing', async () => {
    const r = await open({ attending: true });
    await press(r, 'Going');
    expect(answerEvent).not.toHaveBeenCalled();
  });

  it('counts from nobody', async () => {
    const r = await open({ going: 0 });
    expect(screen.getByText('Nobody is going yet')).toBeTruthy();
    await press(r, 'Going');
    expect(screen.getByText('You are the first one going')).toBeTruthy();
    await press(r, 'Not going');
    expect(screen.getByText("Nobody is going yet. You said you're not going.")).toBeTruthy();
  });

  it('US4-AS4: asks nothing when the event does not, or has started', async () => {
    const r = await open({ rsvpEnabled: false });
    expect(screen.queryByText('Are you going?')).toBeNull();
    r.fixture.componentRef.setInput('event', calendarEvent('e1', 'Annual meeting', '2020-01-01T00:00:00Z', '2019-12-31', { rsvpEnabled: true }));
    r.fixture.detectChanges();
    expect(screen.queryByText('Are you going?')).toBeNull();
  });

  for (const [what, err, words, asks] of [
    ['it was not saved', new Error('offline'), "Your answer for Annual meeting wasn't saved. Choose Going or Not going again.", true],
    ['it takes no answers any more', refused(409, 'RSVP_CLOSED'), 'Annual meeting no longer takes answers. Nothing was saved.', false],
    ['it was removed', refused(404, 'NOT_FOUND'), "Annual meeting isn't on the calendar any more. Nothing was saved.", false],
  ] as const) {
    it(`says beside the event that ${what}`, async () => {
      const r = await open();
      answerEvent.and.rejectWith(err);
      await press(r, 'Going');
      expect(screen.getByRole('alert').textContent).toBe(words);
      expect(!!screen.queryByText('Are you going?')).toBe(asks);
    });
  }
});
