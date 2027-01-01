import type { Meta, StoryObj } from '@storybook/angular';
import { within, userEvent } from 'storybook/test';
import { CalendarEvent } from '../../../core/models';
import { CommunityService } from '../../../core/services/community.service';
import { dayInZone } from '../../../shared/date-format';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { calendarEvent } from '../../../../storybook/posts-fixtures';
import { CalendarComponent } from './calendar.component';

// 040: the resident's calendar, around today. The design checks open every one.
const meta: Meta<CalendarComponent> = { title: 'Screens/Calendar', component: CalendarComponent };
export default meta;
type Story = StoryObj<CalendarComponent>;

const inDays = (days: number, title: string, over: Partial<CalendarEvent> = {}): CalendarEvent => {
  const at = new Date(Date.now() + days * 86_400_000).toISOString();
  return calendarEvent(title, title, at, dayInZone(at, 'America/New_York'), over);
};
const EVENTS = [
  inDays(0, 'Annual meeting', { description: 'We vote on the 2027 budget.' }),
  inDays(1, 'Tree trimming', { category: 'Maintenance', location: 'Lantern Way' }),
  inDays(70, 'Spring cleanup day', { category: 'Social', location: 'Main entrance' }),
];
const calendar = (answer: () => Promise<unknown>): Story =>
  ({ decorators: [withServices({ extra: [{ provide: CommunityService, useValue: { getCalendarEvents: answer } }] })] });
const timeline: Story['play'] = async ({ canvasElement }) => userEvent.click(await within(canvasElement).findByRole('button', { name: 'Timeline' }));

export const Month: Story = calendar(() => Promise.resolve(EVENTS));
export const Timeline: Story = { ...calendar(() => Promise.resolve(EVENTS)), play: timeline };
export const NothingYet: Story = { ...calendar(() => Promise.resolve([])), play: timeline };
export const Loading: Story = calendar(() => new Promise(() => undefined));
export const CouldntLoad: Story = calendar(() => Promise.reject(new Error('offline')));
export const NotAllowed: Story = calendar(() => Promise.reject(refused(403, 'FORBIDDEN')));
