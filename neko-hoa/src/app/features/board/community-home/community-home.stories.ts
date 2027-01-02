import type { Meta, StoryObj } from '@storybook/angular';
import { expect, userEvent, within } from 'storybook/test';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { ROSA, balancesRoute } from '../../../../storybook/balances-fixtures';
import { ACCOUNTANT, FOR_ACCOUNTANTS, INCOMPLETE, NO_HOMES, NUMBERS, PARTIAL, QUIET, boardHomeServices, pageOf } from '../../../../storybook/board-home-fixtures';
import { MORGAN } from '../../../../storybook/posts-fixtures';
import { MetricSurface } from '../../../core/services/board.service';
import { CommunityHomeComponent } from './community-home.component';

// 044: Community Home in every state. The design checks open every one.
const meta: Meta<CommunityHomeComponent> = { title: 'Screens/Community home', component: CommunityHomeComponent };
export default meta;
type Story = StoryObj<CommunityHomeComponent>;

const home = (services = boardHomeServices(), user = ROSA): Story => ({ decorators: [withServices({ user, extra: [balancesRoute(), ...services] })] });
const resolved = <T>(value: T) => () => Promise.resolve(value);

export const Default: Story = home();
export const AsABoardMember: Story = home(undefined, MORGAN);
export const AsAnAccountant: Story = home(boardHomeServices(FOR_ACCOUNTANTS), ACCOUNTANT);
export const NothingIsWaiting: Story = home(boardHomeServices(QUIET));
export const SomeNumbersNotAvailable: Story = home(boardHomeServices(PARTIAL));
export const WhatANumberMeans: Story = {
  ...home(),
  play: async ({ canvasElement }) => {
    await userEvent.click(await within(canvasElement).findByRole('button', { name: 'What does Homes more than 30 days late mean?' }));
    await expect(within(canvasElement).getByRole('dialog', { name: 'What the numbers mean' })).toBeVisible();
  },
};
export const NoHomesYet: Story = home(boardHomeServices(NUMBERS, { getOverview: resolved(NO_HOMES) }));
export const NoHomesYetLookOnly: Story = home(boardHomeServices(NUMBERS, { getOverview: resolved(NO_HOMES) }), MORGAN);
export const ProfileNotComplete: Story = home(boardHomeServices(NUMBERS, { getOverview: resolved(INCOMPLETE) }));
export const Loading: Story = home(boardHomeServices(NUMBERS, { getOverview: () => new Promise(() => undefined) }));
export const OneSectionFailed: Story = home(boardHomeServices(NUMBERS, {
  getMetrics: (_: string, s: MetricSurface) => s === 'CommunityMetrics' ? Promise.reject(new Error('offline')) : Promise.resolve(pageOf(NUMBERS[s])),
}));
export const DetailsFailed: Story = home(boardHomeServices(NUMBERS, { getOverview: () => Promise.reject(new Error('offline')) }));
export const NotAllowed: Story = home(boardHomeServices(NUMBERS, { getOverview: () => Promise.reject(refused(403, 'FORBIDDEN')) }));
