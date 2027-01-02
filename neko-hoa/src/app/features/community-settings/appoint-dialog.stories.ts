import type { Meta, StoryObj } from '@storybook/angular';
import { AppointDialogComponent } from './appoint-dialog.component';
import { withServices } from '../../../storybook/company-fixtures';

// 030 T149 — brief 05 §5.2–§5.3: appoint a Community Manager, or a board member or accountant.
const meta: Meta<AppointDialogComponent> = { title: 'Screens/Community settings – Appoint dialog', component: AppointDialogComponent };
export default meta;
type Story = StoryObj<AppointDialogComponent>;

const base: Story = {
  args: { kind: 'manager', communityId: 'c-sh', communityName: 'Sakura Heights', communityStatus: 'Active', hasOpenEndedManager: true },
  decorators: [withServices()],
};

export const Default: Story = base;
export const BoardMemberOrAccountant: Story = { ...base, args: { ...base.args, kind: 'board' } };
export const NoOneInTheCommunityYet: Story = {
  args: { ...base.args, communityStatus: 'Onboarding', hasOpenEndedManager: false },
  decorators: [withServices({ settings: { getPeople: () => Promise.resolve({ items: [], total: 0, limit: 25, offset: 0 }) } })],
};
