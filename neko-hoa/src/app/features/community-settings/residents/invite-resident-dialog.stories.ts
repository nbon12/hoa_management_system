import type { Meta, StoryObj } from '@storybook/angular';
import { InviteResidentDialogComponent } from './invite-resident-dialog.component';
import { SAKURA, contextFor, withServices } from '../../../../storybook/company-fixtures';

// 030 T149 — brief 06 8.06.f, h, l: invite a resident, from the drawer or from the header.
const meta: Meta<InviteResidentDialogComponent> = { title: 'Screens/Community settings – Invite resident dialog', component: InviteResidentDialogComponent };
export default meta;
type Story = StoryObj<InviteResidentDialogComponent>;

const fixed = { propertyId: 'p29', address: '711 Keystone Park Dr #29', residentCount: 2 };
const base: Story = {
  args: { communityId: 'c-sh', communityName: 'Sakura Heights', fixedProperty: fixed },
  decorators: [withServices({ context: contextFor(SAKURA) })],
};

export const Default: Story = base;
export const ChooseTheProperty: Story = { ...base, args: { communityId: 'c-sh', communityName: 'Sakura Heights', fixedProperty: null } };
export const Onboarding: Story = {
  ...base, args: { communityId: 'c-kr', communityName: 'Keystone Ridge', onboarding: true, fixedProperty: { propertyId: 'r8', address: '8 Ridgeview Ct', residentCount: 0 } },
};
