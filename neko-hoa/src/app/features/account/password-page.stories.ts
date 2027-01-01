import { Meta, StoryObj, moduleMetadata } from '@storybook/angular';
import { AuthService } from '../../core/services/auth.service';
import { ROBIN, authServiceStub, refused, withServices } from '../../../storybook/company-fixtures';
import { FillComponent } from '../../../storybook/recovery-fixtures';
import { AccountMenuComponent } from '../../shell/account-menu.component';
import { PasswordPageComponent } from './password-page.component';

// 042 US2: each state of the Password page, and the account menu. The design checks open every one.
const meta: Meta = { title: 'Screens/Password' };
export default meta;
type Story = StoryObj;

const page = (changePassword: () => Promise<void>, press = 'Change password', values: Record<string, string> = {}): Story => ({
  decorators: [
    withServices({ extra: [{ provide: AuthService, useValue: { ...authServiceStub(ROBIN), changePassword } }] }),
    moduleMetadata({ imports: [FillComponent, PasswordPageComponent] }),
  ],
  render: () => ({
    props: { press, values: { currentPassword: 'Password1!', newPassword: 'An0ther!Password', again: 'An0ther!Password', ...values } },
    template: '<story-fill [values]="values" [press]="press"><app-password-page /></story-fill>',
  }),
});
const wrong = () => Promise.reject({ status: 422, error: { code: 'VALIDATION_ERROR', errors: [{ field: 'currentPassword', message: "That isn't your current password." }] } });

export const Default: Story = page(() => Promise.resolve(), '', { currentPassword: '', newPassword: '', again: '' });
export const Saved: Story = page(() => Promise.resolve());
export const Saving: Story = page(() => new Promise(() => undefined));
export const SomethingToFix: Story = page(wrong);
export const TooManyWrongPasswords: Story = page(() => Promise.reject(refused(429, 'TOO_MANY_ATTEMPTS')));
export const NoConnection: Story = page(() => Promise.reject(new Error('offline')));
export const Menu: Story = {
  decorators: [withServices(), moduleMetadata({ imports: [FillComponent, AccountMenuComponent] })],
  render: () => ({
    props: { user: ROBIN, initials: `${ROBIN.initials}▾` },
    template: '<story-fill [press]="initials"><div style="display:flex;justify-content:flex-end;min-height:220px;align-items:flex-start"><app-account-menu [user]="user" /></div></story-fill>',
  }),
};
