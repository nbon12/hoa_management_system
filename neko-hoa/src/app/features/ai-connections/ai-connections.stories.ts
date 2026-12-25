import type { Meta, StoryObj } from '@storybook/angular';
import { applicationConfig } from '@storybook/angular';
import { storyAt } from '../../../storybook/variants';
import { ConnectAiPageComponent } from './connect-ai-page.component';
import { aiProviders, connection, connections } from './ai-connections-testing';

// 034 design §1.
const meta: Meta<ConnectAiPageComponent> = { title: 'AI connections/Connect your AI', component: ConnectAiPageComponent };
export default meta;
type Story = StoryObj<ConnectAiPageComponent>;
const at = storyAt<ConnectAiPageComponent>();
const showing = (data = connections([connection(), connection({ id: 'a2', name: 'Claude Code', host: null, lastUsedAt: null })])) =>
  ({ decorators: [applicationConfig({ providers: aiProviders({ list: () => Promise.resolve(data) }) })] });

export const Desktop: Story = at('desktop', showing());
export const Phone: Story = at('phone', showing());
export const NothingConnected: Story = at('desktop', showing(connections()));
export const SwitchedOff: Story = at('desktop', showing(connections([], { enabled: false, serverUrl: null })));
