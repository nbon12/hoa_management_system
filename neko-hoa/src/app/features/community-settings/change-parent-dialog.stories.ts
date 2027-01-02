import type { Meta, StoryObj } from '@storybook/angular';
import { ChangeParentDialogComponent } from './change-parent-dialog.component';
import { withServices } from '../../../storybook/company-fixtures';

// 030 T149 — brief 04 8.04.w: "Change the parent of …?".
const meta: Meta<ChangeParentDialogComponent> = { title: 'Screens/Community settings – Change parent dialog', component: ChangeParentDialogComponent };
export default meta;
type Story = StoryObj<ChangeParentDialogComponent>;

const base: Story = { args: { communityId: 'c-kcm', communityName: 'Keystone Crossing Master', currentParent: null }, decorators: [withServices()] };

export const Default: Story = base;
export const WithAParent: Story = {
  ...base, args: { communityId: 'c-th', communityName: 'Keystone Crossing TH', currentParent: { id: 'c-kcm', communityName: 'Keystone Crossing Master' } },
};
