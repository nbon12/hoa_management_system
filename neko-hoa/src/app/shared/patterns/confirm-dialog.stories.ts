import type { Meta, StoryObj } from '@storybook/angular';
import { ConfirmDialogComponent } from './confirm-dialog.component';

// 037 US4: confirming one change to one named thing.
const meta: Meta<ConfirmDialogComponent> = {
  title: 'Patterns/Confirm dialog',
  component: ConfirmDialogComponent,
  args: {
    heading: 'Mark Cedar Point Active?', confirmLabel: 'Mark Active',
    happens: ['9 scheduled invitations are sent now.', 'Dues are charged from January 1, 2027.'], unchanged: ['You can still change homes, dues and people.'],
  },
};
export default meta;
type Story = StoryObj<ConfirmDialogComponent>;

export const Default: Story = {};
export const Danger: Story = {
  args: { heading: 'Retire 16 Lantern Way?', confirmLabel: 'Retire home', danger: true, happens: ['No more dues are charged to it.'], unchanged: ['Its ledger stays.'], reasonLabel: 'Reason', reasonHelp: "For the record. The owner doesn't see it." },
};
export const Busy: Story = { args: { busy: true } };
export const Refused: Story = { args: { refusal: "Cedar Point can't be marked Active yet. It needs a Community Manager with no end date." } };
