import { fireEvent, render, screen, within } from '@testing-library/angular';
import { CalendarEvent } from '../../../core/models';
import { CommunityService } from '../../../core/services/community.service';
import { refused } from '../../../../storybook/company-fixtures';
import { calendarEvent } from '../../../../storybook/posts-fixtures';
import { CalendarComponent } from './calendar.component';

const NOW = new Date('2027-01-10T15:00:00Z');
const EVENTS: CalendarEvent[] = [
  calendarEvent('e0', 'New year brunch', '2027-01-02T16:00:00Z', '2027-01-02', { category: 'Social' }),
  calendarEvent('e1', 'Annual meeting', '2027-01-15T00:00:00Z', '2027-01-14', { description: 'We vote on the budget.' }),
  // 11:30 PM on January 31 in New York, already February in UTC.
  calendarEvent('e2', 'Night owls', '2027-02-01T04:30:00Z', '2027-01-31', { category: 'Social', location: 'Park' }),
  calendarEvent('e3', 'Spring cleanup day', '2027-03-20T13:00:00Z', '2027-03-20', { category: 'Maintenance', location: '' }),
  calendarEvent('e4', 'Next annual meeting', '2028-01-13T00:00:00Z', '2028-01-12'),
];

describe('CalendarComponent (040 US2)', () => {
  let getCalendarEvents: jasmine.Spy;
  let answerEvent: jasmine.Spy;

  async function open(events: CalendarEvent[] | object = EVENTS) {
    jasmine.clock().install().mockDate(NOW);
    getCalendarEvents = jasmine.createSpy();
    answerEvent = jasmine.createSpy().and.resolveTo();
    if (Array.isArray(events)) getCalendarEvents.and.resolveTo(events); else getCalendarEvents.and.rejectWith(events);
    const r = await render(CalendarComponent, { providers: [{ provide: CommunityService, useValue: { getCalendarEvents, answerEvent } }] });
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    return r;
  }
  afterEach(() => jasmine.clock().uninstall());

  const press = (name: string | RegExp) => fireEvent.click(screen.getByRole('button', { name }));
  const listed = (name: string) => within(screen.getByRole('region', { name })).getAllByRole('heading', { level: 3 }).map(h => h.firstChild!.textContent!.trim());
  const inGrid = (r: { container: Element }, day: string) => {
    const cells = Array.from(r.container.querySelectorAll('.cal__day:not(.cal__day--other)'));
    return Array.from(cells.find(c => c.firstElementChild!.textContent === day)!.querySelectorAll('.cal__event')).map(e => e.textContent);
  };

  it('US2-AS4: shows an event on its community day, at its community time', async () => {
    const r = await open();
    expect(screen.getByRole('heading', { name: 'January 2027' })).toBeTruthy();
    expect(listed('In January 2027')).toEqual(['New year brunch', 'Annual meeting', 'Night owls']);
    expect(inGrid(r, '31')).toEqual(['Night owls']);
    expect(inGrid(r, '14')).toEqual(['Annual meeting']);
    expect(screen.getByText('Sun, Jan 31, 11:30 PM EST · Park')).toBeTruthy();
    expect(screen.getByText('We vote on the budget.')).toBeTruthy();
    expect(screen.getByText('Times are Eastern Time (New York).')).toBeTruthy();
    expect(r.container.querySelectorAll('.cal__day').length).toBe(42);
    expect(r.container.querySelector('.cal__day--today')!.textContent).toBe('10');
  });

  it('moves through the months, over the end of a year', async () => {
    await open();
    press('Previous month');
    expect(await screen.findByRole('heading', { name: 'December 2026' })).toBeTruthy();
    expect(screen.getByText('No events this month.')).toBeTruthy();
    for (let i = 0; i < 13; i++) press('Next month');
    expect(await screen.findByRole('heading', { name: 'January 2028' })).toBeTruthy();
    expect(listed('In January 2028')).toEqual(['Next annual meeting']);
  });

  it('US2-AS5: the timeline lists every coming event under its own month and year', async () => {
    await open();
    press('Timeline');
    await screen.findByRole('region', { name: 'January 2027' });
    expect(screen.getAllByRole('region').map(s => within(s).getByRole('heading', { level: 2 }).textContent)).toEqual(['January 2027', 'March 2027', 'January 2028']);
    expect(listed('January 2027')).toEqual(['Annual meeting', 'Night owls']);
    expect(listed('January 2028')).toEqual(['Next annual meeting']);
    expect(screen.getByRole('button', { name: 'Timeline' }).getAttribute('aria-pressed')).toBe('true');
  });

  it('hides and shows a category', async () => {
    await open();
    press('Social');
    expect(await screen.findByRole('button', { name: 'Social', pressed: false })).toBeTruthy();
    expect(listed('In January 2027')).toEqual(['Annual meeting']);
    press('Social');
    expect(await screen.findByRole('button', { name: 'Social', pressed: true })).toBeTruthy();
    expect(listed('In January 2027').length).toBe(3);
  });

  it('US4-AS1: keeps an answer in both views', async () => {
    const r = await open([calendarEvent('e1', 'Annual meeting', new Date(Date.now() + 864e5 * 400).toISOString(), '2027-01-14', { rsvpEnabled: true, going: 2 })]);
    press('Going to Annual meeting');
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    expect(answerEvent).toHaveBeenCalledOnceWith('e1', true);
    press('Timeline');
    expect(await screen.findByText('3 going, and you are one of them')).toBeTruthy();
  });

  it('says so when nothing is coming up', async () => {
    await open([]);
    press('Timeline');
    expect(await screen.findByText('No events are coming up.')).toBeTruthy();
    expect(screen.queryByText(/Times are/)).toBeNull();
  });

  it('shows a failed load with a way to try again, and a refusal', async () => {
    const r = await open(new Error('offline'));
    expect(screen.getByText("Couldn't load the calendar.")).toBeTruthy();
    getCalendarEvents.and.rejectWith(refused(403, 'FORBIDDEN'));
    press('Try again');
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });

  it('FR-015: has no subscribe controls', async () => {
    const r = await open();
    expect(r.container.textContent).not.toMatch(/subscribe|\.ics/i);
  });
});
