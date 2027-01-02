import type { Meta, StoryObj } from '@storybook/angular';
import { InviteCompanyAdminDialogComponent } from './invite-company-admin-dialog.component';
import { withServices } from '../../../storybook/company-fixtures';

// 030 T149 — brief 09 8.09.b: "Invite a Company Administrator".
const meta: Meta<InviteCompanyAdminDialogComponent> = { title: 'Screens/Company administrators – Invite dialog', component: InviteCompanyAdminDialogComponent };
export default meta;
type Story = StoryObj<InviteCompanyAdminDialogComponent>;

const base: Story = { decorators: [withServices()] };

export const Default: Story = base;
