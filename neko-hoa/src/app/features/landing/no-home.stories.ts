import type { Meta, StoryObj } from '@storybook/angular';
import { NoHomeComponent } from './no-home.component';
import { DANA, withServices } from '../../../storybook/company-fixtures';

// 030 T149 — brief 11 8.11.a: "No home linked to this account".
const meta: Meta<NoHomeComponent> = { title: 'Screens/No home', component: NoHomeComponent };
export default meta;
type Story = StoryObj<NoHomeComponent>;

const base: Story = { decorators: [withServices({ user: DANA })] };

export const Default: Story = base;
