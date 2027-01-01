import type { Meta, StoryObj } from '@storybook/angular';
import { applicationConfig, moduleMetadata } from '@storybook/angular';
import { provideRouter } from '@angular/router';
import { StatePanelComponent } from './state-panel.component';

// 037 FR-006: one story per state. Every "Patterns/…" story is checked at both widths by design-tests/.
const meta: Meta<StatePanelComponent> = {
  title: 'Patterns/State panel',
  component: StatePanelComponent,
  decorators: [applicationConfig({ providers: [provideRouter([])] }), moduleMetadata({ imports: [StatePanelComponent] })],
  args: { noun: 'homes' },
};
export default meta;
type Story = StoryObj<StatePanelComponent>;

export const Loading: Story = { args: { kind: 'loading' } };
export const LoadError: Story = { args: { kind: 'error' } };
export const NoMatch: Story = { args: { kind: 'no-match' } };
export const Denied: Story = { args: { kind: 'denied' } };
export const Empty: Story = {
  render: () => ({
    template: `<app-state-panel kind="empty" noun="homes" heading="Willow Bend has no homes yet." detail="Import them from a spreadsheet, or add them one at a time.">
      <button type="button" class="btn btn--primary">Import homes</button><button type="button" class="btn">Add a home</button></app-state-panel>`,
  }),
};
