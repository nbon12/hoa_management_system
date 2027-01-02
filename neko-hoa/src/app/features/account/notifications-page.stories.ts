import { Meta, StoryObj, moduleMetadata } from '@storybook/angular';
import { NotificationChoice, NotificationSettings, NotificationSettingsService } from '../../core/services/notification-settings.service';
import { refused, withServices } from '../../../storybook/company-fixtures';
import { LIVES_THERE, MANAGES, ON_THE_BOARD, RUNS_THE_COMPANY, settingsOf } from '../../../storybook/notification-fixtures';
import { FillComponent } from '../../../storybook/recovery-fixtures';
import { NotificationsPageComponent } from './notifications-page.component';

// 043: each state of the notification settings. The design checks open every one.
const meta: Meta = { title: 'Screens/Notification settings' };
export default meta;
type Story = StoryObj;

const never = () => new Promise<never>(() => undefined);
const page = (service: Partial<Record<'load' | 'set' | 'setTexts', (...args: never[]) => Promise<unknown>>>, button = '', values: Record<string, string> = {}): Story => ({
  decorators: [
    withServices({ extra: [{ provide: NotificationSettingsService, useValue: { load: () => Promise.resolve(settingsOf(LIVES_THERE, ON_THE_BOARD)), set: (c: NotificationChoice) => Promise.resolve(c), ...service } }] }),
    moduleMetadata({ imports: [FillComponent, NotificationsPageComponent] }),
  ],
  render: () => ({ props: { button, values }, template: '<story-fill [press]="!!button" [button]="button" [values]="values"><app-notifications-page /></story-fill>' }),
});
const shows = (settings: NotificationSettings) => page({ load: () => Promise.resolve(settings) });
const events = 'li:nth-child(2) input';
const home = LIVES_THERE.homes[0];

export const Default: Story = page({});
export const Saved: Story = page({}, events);
export const CouldNotSave: Story = page({ set: () => Promise.reject(new Error('offline')) }, events);
export const ARoleEnded: Story = page({ set: () => Promise.reject(refused(403, 'FORBIDDEN')) }, events);
export const SettingUpTexts: Story = page({}, '.ht__btn');
export const TextsOn: Story = shows(settingsOf({ ...LIVES_THERE, homes: [{ ...home, textOn: true, phone: '+19195551234' }] }));
export const TwoHomes: Story = shows(settingsOf({ ...LIVES_THERE, homes: [home, { ...home, homeId: 'h2', address: '14 Lantern Way', emailOn: false }] }));
export const CommunityManager: Story = shows(settingsOf(MANAGES));
export const CompanyAdministrator: Story = shows(settingsOf(RUNS_THE_COMPANY));
export const NothingToTurnOff: Story = shows(settingsOf());
export const Loading: Story = page({ load: never });
export const CouldNotLoad: Story = page({ load: () => Promise.reject(new Error('offline')) });
