import type { Meta, StoryObj } from '@storybook/angular';
import { expect, userEvent, within } from 'storybook/test';
import { withServices } from '../../../../storybook/company-fixtures';
import { HOMES, homesServiceStub } from '../../../../storybook/homes-fixtures';
import { InviteOwnerDialogComponent } from './invite-owner-dialog.component';
import { InviteOwnersComponent } from './invite-owners.component';

// 038 US3: inviting owners. The design checks open every one.
const meta: Meta<InviteOwnersComponent> = { title: 'Screens/Invite owners', component: InviteOwnersComponent };
export default meta;
type Story = StoryObj<InviteOwnersComponent>;

const story = (stub: Parameters<typeof homesServiceStub>[0], shows: RegExp, confirm = true): Story => ({
  decorators: [withServices({ extra: [homesServiceStub(stub)] })],
  render: () => ({
    template: `<button type="button" class="btn" (click)="owners.ask()">Invite owners</button><app-invite-owners communityId="c-sh" communityName="Sakura Heights" #owners />`,
    moduleMetadata: { imports: [InviteOwnersComponent] },
  }),
  play: async ({ canvasElement }) => {
    await userEvent.click(within(canvasElement).getByRole('button', { name: 'Invite owners' }));
    if (confirm) await userEvent.click(within(await within(canvasElement).findByRole('dialog')).getByRole('button', { name: 'Invite owners' }));
    await expect(await within(canvasElement).findByText(shows)).toBeVisible();
  },
});

export const Ask: Story = story({}, /2 homes have no owner email/, false);
export const AskDuringSetUp: Story = story({ ownerInvitations: () => Promise.resolve({ ready: 88, noEmail: 0, sendsNow: false }) }, /marked Active/, false);
export const NobodyToInvite: Story = story({ ownerInvitations: () => Promise.resolve({ ready: 0, noEmail: 2, sendsNow: true }) }, /nobody to invite/, false);
export const Inviting: Story = story({ inviteOwners: () => new Promise(() => undefined) }, /0 of 7 homes done/);
export const Invited: Story = story({
  inviteOwners: () => Promise.resolve({ invited: 6, leftOut: [{ homeId: 'h40', address: '40 Lantern Way', reason: "You can't give yourself a role or a home." }], next: null }),
}, /1 owner wasn't invited/);
export const One: Story = {
  decorators: [withServices()],
  render: () => ({ template: `<app-invite-owner-dialog communityId="c-sh" communityName="Sakura Heights" [home]="home" [sendsNow]="true" />`, props: { home: HOMES[2] }, moduleMetadata: { imports: [InviteOwnerDialogComponent] } }),
};
