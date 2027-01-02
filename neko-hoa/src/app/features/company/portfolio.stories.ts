import type { Meta, StoryObj } from '@storybook/angular';
import { PORTFOLIO, refused, withServices } from '../../../storybook/company-fixtures';
import { PortfolioComponent } from './portfolio.component';

// 030 US6: every community of the company. The design checks open every one.
const meta: Meta<PortfolioComponent> = { title: 'Screens/Portfolio', component: PortfolioComponent };
export default meta;
type Story = StoryObj<PortfolioComponent>;

const list = (getCommunities: () => Promise<unknown>): Story => ({ decorators: [withServices({ company: { getCommunities } })] });

export const Default: Story = { decorators: [withServices()] };
export const NothingYet: Story = list(() => Promise.resolve({ ...PORTFOLIO, items: [], total: 0, counts: { all: 0, onboarding: 0, active: 0, archived: 0, noManager: 0 } }));
export const NothingMatches: Story = list(() => Promise.resolve({ ...PORTFOLIO, items: [], total: 0 }));
export const Loading: Story = list(() => new Promise(() => undefined));
export const CouldntLoad: Story = list(() => Promise.reject(refused(0, '')));
