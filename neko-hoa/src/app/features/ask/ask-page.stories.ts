import type { Meta, StoryObj } from '@storybook/angular';
import { applicationConfig } from '@storybook/angular';
import { NEVER, concat, of } from 'rxjs';
import { ChatEvent, ChatState } from '../../core/services/document-chat.service';
import { storyAt } from '../../../storybook/variants';
import { AskPageComponent } from './ask-page.component';
import { ANSWER, askProviders, chatState, managing } from './ask-testing';

// 035 design brief. The conversation stories ask as soon as they open.
const meta: Meta<AskPageComponent> = { title: 'Ask your documents/Page', component: AskPageComponent };
export default meta;
type Story = StoryObj<AskPageComponent>;
const at = storyAt<AskPageComponent>();

const showing = (state: ChatState, ...events: ChatEvent[]) => ({
  decorators: [applicationConfig({ providers: askProviders({ state: () => Promise.resolve(state), ask: () => concat(of(...events), NEVER) }) })],
});
const asks = async ({ canvasElement }: { canvasElement: HTMLElement }) => {
  await new Promise(r => setTimeout(r, 300));
  canvasElement.querySelector<HTMLButtonElement>('.ask__examples button')?.click();
};
const answered: ChatEvent[] = [{ type: 'text', text: ANSWER }, { type: 'done', leftToday: 4, cutShort: false, historyShortened: false }];

export const Start: Story = at('desktop', showing(chatState()));
export const Answered: Story = at('desktop', { ...showing(managing(), ...answered), play: asks });
export const AnsweredOnAPhone: Story = at('phone', { ...showing(chatState(), ...answered), play: asks });
export const LookingThingsUp: Story = at('desktop', { ...showing(chatState(), { type: 'lookup', tool: 'search', detail: 'roof repair' }), play: asks });
export const LimitReached: Story = at('desktop', showing(chatState({ available: false, blocked: 'PersonLimit', leftToday: 0 })));
export const NotOpenToOwners: Story = at('desktop', showing(chatState({ available: false, blocked: 'OwnersNotIncluded' })));
export const SwitchedOff: Story = at('desktop', showing(managing({ available: false, blocked: 'Unavailable' })));
