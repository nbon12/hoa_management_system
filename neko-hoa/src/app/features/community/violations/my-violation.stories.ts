import type { Meta, StoryObj } from '@storybook/angular';
import { userEvent, within } from 'storybook/test';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { CLOSED, RECORDED, SAID_FIXED, asResident, violationDetail, violationRoute, violationsServiceStub } from '../../../../storybook/violations-fixtures';
import { MyViolationComponent } from './my-violation.component';

// 041: one violation, as a resident of the home sees it. The design checks open every one.
const meta: Meta<MyViolationComponent> = { title: "Screens/A violation, as the home's owner", component: MyViolationComponent };
export default meta;
type Story = StoryObj<MyViolationComponent>;

const shows = (getMine: () => Promise<unknown>, more: object = {}): Story =>
  ({ decorators: [withServices({ extra: [violationRoute('v-fence'), violationsServiceStub({ getMine, ...more })] })] });
const open = () => Promise.resolve(asResident(violationDetail()));
const replied: Story['play'] = async ({ canvasElement }) => {
  await userEvent.type(await within(canvasElement).findByLabelText(/^Message/), 'Both panels are back up.');
  await userEvent.click(within(canvasElement).getByRole('button', { name: 'Send reply' }));
};

export const Default: Story = shows(open);
export const Overdue: Story = shows(() => Promise.resolve(asResident(violationDetail({ overdue: true, fixBy: '2026-12-28' }))));
export const SaidFixed: Story = shows(() => Promise.resolve(asResident(violationDetail({ ownerSaysFixed: true, entries: [SAID_FIXED, RECORDED], photos: [] }))));
export const Closed: Story = shows(() => Promise.resolve(asResident(CLOSED)));
export const ReplySent: Story = { ...shows(open), play: replied };
export const NothingToSend: Story = {
  ...shows(open),
  play: async ({ canvasElement }) => { await userEvent.click(await within(canvasElement).findByRole('button', { name: 'Send reply' })); },
};
let asked = 0;
export const ClosedWhileTyping: Story = {
  ...shows(() => Promise.resolve(asResident(asked++ ? CLOSED : violationDetail())), { reply: () => Promise.reject(refused(409, 'VIOLATION_CLOSED')) }),
  play: async context => { await replied!(context); },
};
export const Loading: Story = shows(() => new Promise(() => undefined));
export const CouldntLoad: Story = shows(() => Promise.reject(new Error('offline')));
export const NotAllowed: Story = shows(() => Promise.reject(refused(403, 'FORBIDDEN')));
