import type { Meta, StoryObj } from '@storybook/angular';
import { NotLiveComponent } from './not-live.component';
import { DANA, withServices } from '../../../storybook/company-fixtures';

// 030 T149 — brief 11 8.11.b: "Your community isn't live yet".
const meta: Meta<NotLiveComponent> = { title: 'Screens/Community not live', component: NotLiveComponent };
export default meta;
type Story = StoryObj<NotLiveComponent>;

const ANN = { ...DANA, id: 'u-ann', firstName: 'Ann', lastName: 'Brooks', email: 'ann@example.com', initials: 'AB', landing: 'NotLive' as const };
const base: Story = { decorators: [withServices({ user: ANN })] };

export const Default: Story = base;
