import type { Meta, StoryObj } from '@storybook/angular';
import { CompanySignInComponent } from './company-sign-in.component';
import { withServices } from '../../../storybook/company-fixtures';

// 030 T149 — brief 01 / FR-036c: the bookmarkable company sign-in page.
const meta: Meta<CompanySignInComponent> = { title: 'Screens/Company sign-in', component: CompanySignInComponent };
export default meta;
type Story = StoryObj<CompanySignInComponent>;

const base: Story = { decorators: [withServices({ user: null })] };

export const Default: Story = base;
