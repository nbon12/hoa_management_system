import type { Meta, StoryObj } from '@storybook/angular';
import { expect, fireEvent, within } from 'storybook/test';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { WITH_ERRORS, homesRoute, homesServiceStub } from '../../../../storybook/homes-fixtures';
import { HomesImportComponent } from './homes-import.component';

// 038 US2: importing homes. The design checks open every one.
const meta: Meta<HomesImportComponent> = { title: 'Screens/Import homes', component: HomesImportComponent };
export default meta;
type Story = StoryObj<HomesImportComponent>;

const page = (stub: Parameters<typeof homesServiceStub>[0] = {}): Story => ({ decorators: [withServices({ extra: [homesRoute(), homesServiceStub(stub)] })] });
const choosing = (stub: Parameters<typeof homesServiceStub>[0], shows: RegExp): Story => ({
  ...page(stub),
  play: async ({ canvasElement }) => {
    const input = await within(canvasElement).findByLabelText<HTMLInputElement>('CSV file');
    await fireEvent.change(input, { target: { files: [new File(['x'], 'willow-bend-homes.csv', { type: 'text/csv' })] } });
    await expect(await within(canvasElement).findByText(shows)).toBeVisible();
  },
});

export const Choose: Story = page();
export const Checking: Story = choosing({ checkFile: () => new Promise(() => undefined) }, /Checking willow-bend-homes.csv/);
export const ReadyToSave: Story = choosing({}, /142 homes are ready to add/);
export const RowsToFix: Story = choosing({ checkFile: () => Promise.resolve(WITH_ERRORS) }, /Fix 2 problems/);
export const FileRefused: Story = choosing({ checkFile: () => Promise.reject({ error: { code: 'VALIDATION_ERROR', message: 'The file has no homes. Fill in one row for each home under the column names.' } }) }, /The file has no homes/);
export const NotAllowed: Story = choosing({ checkFile: () => Promise.reject(refused(403, 'FORBIDDEN')) }, /You don't have access to this/);
