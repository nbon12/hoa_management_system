import type { Meta, StoryObj } from '@storybook/angular';
import { CompanyAdministratorsComponent } from './company-administrators.component';
import { ADMINISTRATORS, refused, withServices } from '../../../storybook/company-fixtures';

// 030 T149 — brief 09: Company administrators and their invitations.
const meta: Meta<CompanyAdministratorsComponent> = { title: 'Screens/Company administrators', component: CompanyAdministratorsComponent };
export default meta;
type Story = StoryObj<CompanyAdministratorsComponent>;

const base: Story = { decorators: [withServices()] };

export const Default: Story = base;
/** US7-S3: the last one's "Revoke role" is disabled, with its reason on hover and focus. */
export const LastAdministrator: Story = {
  decorators: [withServices({ company: {
    getAdministrators: () => Promise.resolve({ items: [ADMINISTRATORS[0]], total: 1, limit: 25, offset: 0 }),
    getInvitations: () => Promise.resolve({ items: [], total: 0, limit: 25, offset: 0 }),
  } })],
};
const both = (answer: () => Promise<unknown>): Story => ({ decorators: [withServices({ company: { getAdministrators: answer, getInvitations: answer } })] });
export const Loading: Story = both(() => new Promise(() => undefined));
export const CouldntLoad: Story = both(() => Promise.reject(refused(0, '')));
