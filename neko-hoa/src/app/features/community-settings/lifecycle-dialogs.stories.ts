import type { Meta, StoryObj } from '@storybook/angular';
import { LifecycleDialogsComponent } from './lifecycle-dialogs.component';
import { LifecycleAction } from '../../core/services/company.service';
import { CommunitySettings } from '../../core/services/community-settings.service';
import { KEYSTONE_PARK, OLD_MILL, OPEN_WORK, SAKURA, contextFor, settings, withServices } from '../../../storybook/company-fixtures';

// 030 T149 — brief 04 §5.4–§5.7: the Mark Active, Archive and Restore dialogs.
const meta: Meta<LifecycleDialogsComponent> = { title: 'Screens/Community settings – Lifecycle dialogs', component: LifecycleDialogsComponent };
export default meta;
type Story = StoryObj<LifecycleDialogsComponent>;

function opened(s: CommunitySettings, action: LifecycleAction, company: Record<string, unknown> = {}) {
  const ctx = contextFor(s);
  ctx.requestLifecycle(action);
  return [withServices({ context: ctx, company })];
}

const base: Story = { decorators: opened(SAKURA, 'archive') };

export const Default: Story = base;
export const MarkActive: Story = { decorators: opened(settings({ id: 'c-kr', communityName: 'Keystone Ridge', status: 'Onboarding' }), 'activate') };
export const MarkActiveRefused: Story = {
  decorators: opened(KEYSTONE_PARK, 'activate', {
    getLifecyclePreview: () => Promise.resolve({ action: 'activate', allowed: false, consequences: null, refusal: { code: 'NO_ACTIVE_MANAGER', message: 'x' } }),
  }),
};
export const ArchiveRefusedOpenWork: Story = { decorators: opened(SAKURA, 'archive', { getLifecyclePreview: () => Promise.resolve(OPEN_WORK) }) };
export const Restore: Story = { decorators: opened(OLD_MILL, 'restore') };
