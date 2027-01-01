import type { Meta, StoryObj } from '@storybook/angular';
import { expect, userEvent, within } from 'storybook/test';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { CLOSED, RECORDED, ROSA, SAID_FIXED, entry, violationDetail, violationRoute, violationsServiceStub } from '../../../../storybook/violations-fixtures';
import { ViolationPageComponent } from './violation-page.component';

// 041: one violation, as its managers see it. The design checks open every one.
const meta: Meta<ViolationPageComponent> = { title: 'Screens/A violation', component: ViolationPageComponent };
export default meta;
type Story = StoryObj<ViolationPageComponent>;

const shows = (get: () => Promise<unknown>, more: object = {}): Story =>
  ({ decorators: [withServices({ user: ROSA, extra: [violationRoute('v-fence'), violationsServiceStub({ get, ...more })] })] });
const opened = (button: string, base: Story = Default, then?: string): Story => ({
  ...base,
  play: async ({ canvasElement }) => {
    await userEvent.click(await within(canvasElement).findByRole('button', { name: button }));
    await expect(await within(canvasElement).findByRole('dialog')).toBeVisible();
    if (then) await userEvent.click(within(canvasElement).getByRole('button', { name: then }));
  },
});

export const Default: Story = shows(() => Promise.resolve(violationDetail()));
export const OverdueAndSaidFixed: Story = shows(() => Promise.resolve(violationDetail({ overdue: true, ownerSaysFixed: true, entries: [SAID_FIXED, RECORDED], photos: [] })));
export const BoardMember: Story = shows(() => Promise.resolve(violationDetail({ canManage: false })));
export const Closed: Story = shows(() => Promise.resolve(CLOSED));
export const EmailFailed: Story = shows(() => Promise.resolve(violationDetail({ entries: [entry('message', '2026-12-20T14:00:00Z', { email: 'failed', text: 'Any news?' }), RECORDED] })));
export const NoOwnerEmail: Story = shows(() => Promise.resolve(violationDetail({ entries: [{ ...RECORDED, email: 'noAddress' }] })));
export const NoHistory: Story = shows(() => Promise.resolve(violationDetail({ entries: [], photos: [], ruleCited: null, fixBy: null, version: 0 })));
export const PhotoNotLoaded: Story = shows(() => Promise.resolve(violationDetail()), { photo: () => Promise.reject(new Error('offline')) });
export const SendAMessage: Story = opened('Send a message');
export const ChangeTheDate: Story = opened('Change the date');
export const CloseIt: Story = opened('Close violation');
export const ReopenIt: Story = opened('Reopen', Closed);
export const ChangedMeanwhile: Story = opened('Send a message', shows(() => Promise.resolve(violationDetail()), { act: () => Promise.reject(refused(409, 'VIOLATION_CHANGED')) }), 'Send message');
export const Loading: Story = shows(() => new Promise(() => undefined));
export const CouldntLoad: Story = shows(() => Promise.reject(new Error('offline')));
export const NotAllowed: Story = shows(() => Promise.reject(refused(403, 'FORBIDDEN')));
