import type { Meta, StoryObj } from '@storybook/angular';
import { FileImportComponent, ImportCheck } from './file-import.component';

// 037 US5: importing homes, all or nothing.
const CHECK: ImportCheck = {
  fileName: 'willow-bend-homes.csv', count: 142, columns: ['Address', 'Owner', 'Monthly dues', 'Due day'], errors: [],
  preview: [{ row: 2, values: ['12 Lantern Way', 'Maya Ortiz', '$185.00', '1'] }, { row: 3, values: ['14 Lantern Way', 'Theo Lindqvist', '$185.00', '1'] }],
};
const BAD: ImportCheck = {
  ...CHECK,
  errors: [{ row: 17, column: 'Due day', value: '31', message: 'Due day must be 1 to 28.' }, { row: 58, column: 'Owner', value: '', message: 'Enter an owner.' }],
};

const meta: Meta<FileImportComponent> = {
  title: 'Patterns/File import',
  component: FileImportComponent,
  args: { noun: 'homes', nounOne: 'home', templateHref: 'data:text/csv,Address,Owner', templateName: 'homes-template.csv' },
};
export default meta;
type Story = StoryObj<FileImportComponent>;

export const Choose: Story = {};
export const CouldNotCheck: Story = { args: { refusal: "Couldn't check the file. Check your connection and try again." } };
export const Checking: Story = { args: { step: 'checking' } };
export const Preview: Story = { args: { step: 'review', check: CHECK } };
export const RowErrors: Story = { args: { step: 'review', check: BAD } };
export const Saving: Story = { args: { step: 'saving', check: CHECK } };
