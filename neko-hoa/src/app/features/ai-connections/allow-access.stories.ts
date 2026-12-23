import type { Meta, StoryObj } from '@storybook/angular';
import { applicationConfig } from '@storybook/angular';
import { storyAt } from '../../../storybook/variants';
import { AccessPreview } from '../../core/services/ai-connection.service';
import { AllowAccessComponent } from './allow-access.component';
import { QUERY, access, aiProviders } from './ai-connections-testing';

// 034 design §2.
const meta: Meta<AllowAccessComponent> = { title: 'AI connections/Allow access', component: AllowAccessComponent };
export default meta;
type Story = StoryObj<AllowAccessComponent>;
const at = storyAt<AllowAccessComponent>();
const asking = (check: () => Promise<AccessPreview>) => ({ decorators: [applicationConfig({ providers: aiProviders({ check }, QUERY) })] });

export const Desktop: Story = at('desktop', asking(() => Promise.resolve(access())));
export const Phone: Story = at('phone', asking(() => Promise.resolve(access())));
export const AppOnThisComputer: Story = at('desktop', asking(() => Promise.resolve(access({ clientName: 'Claude Code', sentTo: 'localhost', isLocalApp: true }))));
export const CannotBeUsed: Story = at('desktop', asking(() => Promise.reject({ status: 422, error: { message: "The return address isn't registered to this app." } })));
