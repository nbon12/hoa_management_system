import type { Meta, StoryObj } from '@storybook/angular';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { IN_CREDIT, NOBODY_OWES, NO_BALANCES, ROSA, balancesPage, balancesRoute, balancesServiceStub } from '../../../../storybook/balances-fixtures';
import { MORGAN } from '../../../../storybook/posts-fixtures';
import { BalancesPageComponent } from './balances-page.component';

// 039 US3: what homes owe. The design checks open every one.
const meta: Meta<BalancesPageComponent> = { title: 'Screens/Balances', component: BalancesPageComponent };
export default meta;
type Story = StoryObj<BalancesPageComponent>;

const list = (answer: () => Promise<unknown>, user = ROSA): Story =>
  ({ decorators: [withServices({ user, extra: [balancesRoute(), balancesServiceStub({ list: answer })] })] });

export const Default: Story = list(() => Promise.resolve(balancesPage()));
export const InCredit: Story = list(() => Promise.resolve(balancesPage(IN_CREDIT)));
export const NobodyOwes: Story = list(() => Promise.resolve(NOBODY_OWES));
export const NothingMatches: Story = list(() => Promise.resolve(balancesPage([])));
export const NothingYet: Story = list(() => Promise.resolve(NO_BALANCES));
export const NothingYetLookOnly: Story = list(() => Promise.resolve(NO_BALANCES), MORGAN);
export const Loading: Story = list(() => new Promise(() => undefined));
export const CouldntLoad: Story = list(() => Promise.reject(new Error('offline')));
export const NotAllowed: Story = list(() => Promise.reject(refused(403, 'FORBIDDEN')));
