import type { Meta, StoryObj } from '@storybook/angular';
import { withServices } from '../../../../storybook/company-fixtures';
import { myViolationsPage, violationsServiceStub } from '../../../../storybook/violations-fixtures';
import { ViolationsComponent } from './violations.component';

// 041: a resident's list. The design checks open every one.
const meta: Meta<ViolationsComponent> = { title: 'Screens/Violations at my home', component: ViolationsComponent };
export default meta;
type Story = StoryObj<ViolationsComponent>;

const list = (mine: () => Promise<unknown>): Story => ({ decorators: [withServices({ extra: [violationsServiceStub({ mine })] })] });

export const Default: Story = list(() => Promise.resolve(myViolationsPage()));
export const NothingYet: Story = list(() => Promise.resolve(myViolationsPage([], { openCount: 0, closedCount: 0 })));
export const NoneOpen: Story = list(() => Promise.resolve(myViolationsPage([], { openCount: 0 })));
export const Loading: Story = list(() => new Promise(() => undefined));
export const CouldntLoad: Story = list(() => Promise.reject(new Error('offline')));
