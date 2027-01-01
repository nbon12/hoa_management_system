import type { Meta, StoryObj } from '@storybook/angular';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { NO_VIOLATIONS, ROSA, VIOLATIONS, violationRoute, violationsPage, violationsServiceStub } from '../../../../storybook/violations-fixtures';
import { ViolationsPageComponent } from './violations-page.component';

// 041: the managers' list. The design checks open every one.
const meta: Meta<ViolationsPageComponent> = { title: 'Screens/Violations', component: ViolationsPageComponent };
export default meta;
type Story = StoryObj<ViolationsPageComponent>;

const list = (answer: () => Promise<unknown>): Story =>
  ({ decorators: [withServices({ user: ROSA, extra: [violationRoute(), violationsServiceStub({ list: answer })] })] });

export const Default: Story = list(() => Promise.resolve(violationsPage()));
export const BoardMember: Story = list(() => Promise.resolve(violationsPage(VIOLATIONS, { canManage: false })));
export const NothingYet: Story = list(() => Promise.resolve(NO_VIOLATIONS));
export const NothingYetAsABoardMember: Story = list(() => Promise.resolve({ ...NO_VIOLATIONS, canManage: false }));
export const NoneOpen: Story = list(() => Promise.resolve(violationsPage([], { counts: { open: 0, overdue: 0, saysFixed: 0, closed: 7, all: 7 } })));
export const Loading: Story = list(() => new Promise(() => undefined));
export const CouldntLoad: Story = list(() => Promise.reject(new Error('offline')));
export const NotAllowed: Story = list(() => Promise.reject(refused(403, 'FORBIDDEN')));
