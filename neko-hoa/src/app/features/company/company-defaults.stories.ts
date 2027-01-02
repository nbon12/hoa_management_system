import type { Meta, StoryObj } from '@storybook/angular';
import { CompanyDefaultsComponent } from './company-defaults.component';
import { DEFAULTS, JORDAN, refused, withServices } from '../../../storybook/company-fixtures';

// 030 T149 — brief 08: the company defaults, editable for a Company Administrator and read-only
// for a Community Manager in board mode.
const meta: Meta<CompanyDefaultsComponent> = { title: 'Screens/Company defaults', component: CompanyDefaultsComponent };
export default meta;
type Story = StoryObj<CompanyDefaultsComponent>;

const base: Story = { args: { mode: 'company' }, decorators: [withServices()] };

export const Default: Story = base;
export const ReadOnlyForACommunityManager: Story = {
  args: { mode: 'board' },
  decorators: [withServices({ user: JORDAN, company: { getDefaults: () => Promise.resolve({ ...DEFAULTS, updatedAt: null, canEdit: false }) } })],
};
export const Loading: Story = { ...base, decorators: [withServices({ company: { getDefaults: () => new Promise(() => undefined) } })] };
export const CouldntLoad: Story = { ...base, decorators: [withServices({ company: { getDefaults: () => Promise.reject(refused(0, '')) } })] };
