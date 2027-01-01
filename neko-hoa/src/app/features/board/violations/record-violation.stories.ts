import { HttpErrorResponse } from '@angular/common/http';
import type { Meta, StoryObj } from '@storybook/angular';
import { userEvent, within } from 'storybook/test';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { ROSA, homesStub, violationRoute, violationsServiceStub } from '../../../../storybook/violations-fixtures';
import { RecordViolationComponent } from './record-violation.component';

// 041: recording a violation. The design checks open every one.
const meta: Meta<RecordViolationComponent> = { title: 'Screens/Record a violation', component: RecordViolationComponent };
export default meta;
type Story = StoryObj<RecordViolationComponent>;

const form = (record: () => Promise<unknown>, homes = homesStub()): Story =>
  ({ decorators: [withServices({ user: ROSA, extra: [violationRoute(), homes, violationsServiceStub({ record })] })] });
const send: Story['play'] = async ({ canvasElement }) => {
  await userEvent.click(await within(canvasElement).findByRole('button', { name: 'Record and email the owner' }));
};
const invalid = new HttpErrorResponse({
  status: 422, error: { code: 'VALIDATION_ERROR', message: '', errors: [{ field: 'homeId', message: 'Choose a home.' }, { field: 'title', message: 'Enter a title.' }, { field: 'fixBy', message: 'Choose a date.' }] },
});

export const Default: Story = form(() => new Promise(() => undefined));
export const SomethingToFix: Story = { ...form(() => Promise.reject(invalid)), play: send };
export const Saving: Story = { ...form(() => new Promise(() => undefined)), play: send };
export const Refused: Story = {
  ...form(() => Promise.reject(new HttpErrorResponse({ status: 503, error: { code: 'STORAGE_UNAVAILABLE', message: "Photos can't be saved right now. Nothing was saved. Try again in a few minutes." } }))), play: send,
};
export const NoOwnerEmail: Story = {
  ...Default,
  play: async ({ canvasElement }) => {
    await userEvent.type(await within(canvasElement).findByRole('combobox', { name: 'Home' }), '9 Lantern');
    await userEvent.click(await within(canvasElement).findByRole('option', { name: /9 Lantern Way/ }));
  },
};
export const NotAllowed: Story = form(() => Promise.resolve(), homesStub(() => Promise.reject(refused(403, 'FORBIDDEN'))));
