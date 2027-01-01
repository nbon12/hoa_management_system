import { Meta, StoryObj, moduleMetadata } from '@storybook/angular';
import { AccountRecoveryService } from '../../core/services/account-recovery.service';
import { refused, withServices } from '../../../storybook/company-fixtures';
import { FillComponent } from '../../../storybook/recovery-fixtures';
import { ForgotPasswordComponent } from './forgot-password.component';
import { ResetPasswordComponent } from './reset-password.component';

// 042 US1: each state of the two pages. The design checks open every one.
const meta: Meta = { title: 'Screens/Getting back in' };
export default meta;
type Story = StoryObj;

const never = () => new Promise<never>(() => undefined);
const offline = () => Promise.reject(new Error('offline'));
const story = (page: 'forgot' | 'reset', service: Partial<AccountRecoveryService>, press = '', values: Record<string, string> = {}): Story => ({
  decorators: [
    withServices({ user: null, extra: [{ provide: AccountRecoveryService, useValue: service }] }),
    moduleMetadata({ imports: [FillComponent, ForgotPasswordComponent, ResetPasswordComponent] }),
  ],
  render: () => {
    if (page === 'reset') history.replaceState(null, '', '#t=story');
    return { props: { values, press }, template: `<story-fill [values]="values" [press]="press"><app-${page}-password /></story-fill>` };
  },
});
const forgot = (requestLink: () => Promise<void>, email = 'maya@example.com') => story('forgot', { requestLink }, 'Send the link', { email });
const works = () => Promise.resolve('maya@example.com');
const PASSWORD = { newPassword: 'An0ther!Password', again: 'An0ther!Password' };
const reset = (save: () => Promise<void>, values = PASSWORD) => story('reset', { checkLink: works, reset: save }, 'Save new password', values);
const link = (status: number, code: string) => story('reset', { checkLink: () => Promise.reject(refused(status, code)) });

export const Forgot: Story = story('forgot', {});
export const ForgotSent: Story = forgot(() => Promise.resolve());
export const ForgotSending: Story = forgot(never);
export const ForgotSomethingToFix: Story = forgot(never, 'maya@');
export const ForgotTooManyRequests: Story = forgot(() => Promise.reject(refused(429, 'RATE_LIMITED')));
export const ForgotNoConnection: Story = forgot(offline);
export const ChooseNew: Story = story('reset', { checkLink: works });
export const ChooseNewChecking: Story = story('reset', { checkLink: never });
export const ChooseNewSaved: Story = reset(() => Promise.resolve());
export const ChooseNewSaving: Story = reset(never);
export const ChooseNewSomethingToFix: Story = reset(never, { newPassword: 'short', again: 'other' });
export const ChooseNewUsed: Story = link(410, 'RESET_LINK_USED');
export const ChooseNewExpired: Story = link(410, 'RESET_LINK_EXPIRED');
export const ChooseNewUnknown: Story = link(404, 'RESET_LINK_INVALID');
export const ChooseNewTooManyRequests: Story = reset(() => Promise.reject(refused(429, 'RATE_LIMITED')));
export const ChooseNewCouldntCheck: Story = story('reset', { checkLink: offline });
export const ChooseNewNoConnection: Story = reset(offline);
