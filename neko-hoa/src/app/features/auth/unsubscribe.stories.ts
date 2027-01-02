import { Meta, StoryObj, moduleMetadata } from '@storybook/angular';
import { NotificationSettingsService, Unsubscribe } from '../../core/services/notification-settings.service';
import { refused, withServices } from '../../../storybook/company-fixtures';
import { FillComponent } from '../../../storybook/recovery-fixtures';
import { UnsubscribeComponent } from './unsubscribe.component';

// 043 US4: each state of the page behind the link in an email. The design checks open every one.
const meta: Meta = { title: 'Screens/Turn off these emails' };
export default meta;
type Story = StoryObj;

const about: Unsubscribe = { type: 'announcements', label: 'Announcements', place: 'Willow Bend', on: true };
const never = () => new Promise<never>(() => undefined);
const offline = () => Promise.reject(new Error('offline'));
const page = (checkLink: () => Promise<Unsubscribe>, turnOff?: () => Promise<Unsubscribe>): Story => ({
  decorators: [
    withServices({ user: null, extra: [{ provide: NotificationSettingsService, useValue: { checkLink, turnOff } }] }),
    moduleMetadata({ imports: [FillComponent, UnsubscribeComponent] }),
  ],
  render: () => {
    history.replaceState(null, '', `${location.pathname}${location.search}#t=token`);
    return { props: { press: !!turnOff }, template: '<story-fill [press]="press" button="button"><app-unsubscribe /></story-fill>' };
  },
});
const works = () => Promise.resolve(about);

export const Default: Story = page(works);
export const Checking: Story = page(never);
export const Saving: Story = page(works, never);
export const TurnedOff: Story = page(works, () => Promise.resolve({ ...about, on: false }));
export const AlreadyOff: Story = page(() => Promise.resolve({ ...about, on: false }));
export const NotALinkWeSent: Story = page(() => Promise.reject(refused(404, 'UNSUBSCRIBE_LINK_INVALID')));
export const CouldNotCheck: Story = page(offline);
export const NoConnectionWhileSaving: Story = page(works, offline);
