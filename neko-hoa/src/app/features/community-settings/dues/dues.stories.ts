import type { Meta, StoryObj } from '@storybook/angular';
import { within } from 'storybook/test';
import { OLD_MILL, SAKURA, contextFor, refused, withServices } from '../../../../storybook/company-fixtures';
import { NO_FEE, duesServiceStub, duesSettings } from '../../../../storybook/dues-fixtures';
import { DuesSectionComponent } from './dues-section.component';

// 039 US2: Dues and late fees, in each of its states. The design checks open every one.
const meta: Meta<DuesSectionComponent> = { title: 'Screens/Dues and late fees', component: DuesSectionComponent };
export default meta;
type Story = StoryObj<DuesSectionComponent>;

const dues = (get: () => Promise<unknown>, save = get, settings = SAKURA): Story =>
  ({ decorators: [withServices({ context: contextFor(settings), extra: [duesServiceStub(get, save)] })] });
const ready = () => Promise.resolve(duesSettings());
const press: Story['play'] = async ({ canvasElement }) => (await within(canvasElement).findByRole('button', { name: 'Save late fee' })).click();

export const Ready: Story = dues(ready);
export const NoLateFee: Story = dues(() => Promise.resolve(duesSettings(NO_FEE)));
export const Saved: Story = { ...dues(ready), play: press };
export const SomethingToFix: Story = {
  ...dues(ready, () => Promise.reject({ error: { code: 'VALIDATION_ERROR', errors: [{ field: 'days', message: 'Days must be 1 to 60.' }, { field: 'amount', message: 'The late fee must be $0.01 to $1,000.00, such as 25.00.' }] } })), play: press,
};
export const CouldntSave: Story = { ...dues(ready, () => Promise.reject(new Error('offline'))), play: press };
export const NoHomesYet: Story = dues(() => Promise.resolve(duesSettings(NO_FEE, { homes: 0, monthlyTotal: 0 })));
export const Archived: Story = dues(() => Promise.resolve(duesSettings(undefined, { canWrite: false })), undefined, OLD_MILL);
export const Loading: Story = dues(() => new Promise(() => undefined));
export const CouldntLoad: Story = dues(() => Promise.reject(new Error('offline')));
export const NotAllowed: Story = dues(() => Promise.reject(refused(403, 'FORBIDDEN')));
