import type { Meta, StoryObj } from '@storybook/angular';
import { AddCommunityComponent } from './add-community.component';
import { JORDAN, withServices } from '../../../storybook/company-fixtures';

// 030 T149 — brief 03: Add community, in the company area and in board mode.
const meta: Meta<AddCommunityComponent> = { title: 'Screens/Add community', component: AddCommunityComponent };
export default meta;
type Story = StoryObj<AddCommunityComponent>;

const base: Story = { args: { variant: 'company' }, decorators: [withServices()] };

export const Default: Story = base;
export const CommunityManagerInBoardMode: Story = { args: { variant: 'board' }, decorators: [withServices({ user: JORDAN })] };
