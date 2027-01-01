import type { Meta, StoryObj } from '@storybook/angular';
import { expect, userEvent, within } from 'storybook/test';
import { PostKind } from '../../../core/services/posts.service';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { MORGAN, announcementDetail, eventDetail, postRoute, postsServiceStub } from '../../../../storybook/posts-fixtures';
import { PostPageComponent } from './post-page.component';

// 040: writing and changing an announcement or an event. The design checks open every one.
const meta: Meta<PostPageComponent> = { title: 'Screens/Announcement or event', component: PostPageComponent };
export default meta;
type Story = StoryObj<PostPageComponent>;

const page = (kind: PostKind, postId?: string, stub: Parameters<typeof postsServiceStub>[0] = {}): Story =>
  ({ decorators: [withServices({ user: MORGAN, extra: [postRoute(kind, postId), postsServiceStub(stub)] })] });
const press = (name: string): Story['play'] => async ({ canvasElement }) => userEvent.click(await within(canvasElement).findByRole('button', { name }));

export const WriteAnAnnouncement: Story = page('announcement');
export const AddAnEvent: Story = page('event');
export const ChangeAnAnnouncement: Story = page('announcement', 'p-pool');
export const ChangeAnEvent: Story = page('event', 'p-meeting');
const meeting = { get: () => Promise.resolve(eventDetail({ eventDate: new Date(Date.now() + 864e5).toISOString() })) };
export const WhoIsComing: Story = page('event', 'p-meeting', meeting);
export const MoveAnEvent: Story = {
  ...page('event', 'p-meeting', meeting),
  play: async ctx => {
    await userEvent.type(await within(ctx.canvasElement).findByLabelText('Place'), ' garden');
    await press('Save changes')!(ctx);
    await expect(await within(ctx.canvasElement).findByRole('dialog')).toBeVisible();
  },
};
export const NobodyIsComingYet: Story = page('event', 'p-meeting', { going: () => Promise.resolve({ items: [], total: 0, limit: 25, offset: 0 }) });
export const ChangeAScheduledOne: Story = page('announcement', 'p-gate', {
  get: () => Promise.resolve(announcementDetail({ title: 'Gate code change', status: 'scheduled', publishAt: '2027-01-02T08:00', publishedAt: '2027-01-02T13:00:00Z', pinned: false })),
});
export const SomethingToFix: Story = {
  ...page('event', undefined, { add: () => Promise.reject({ error: { code: 'VALIDATION_ERROR', message: '', errors: [
    { field: 'title', message: 'Enter a title.' }, { field: 'startsAt', message: 'The event must start in the future.' }] } }) }),
  play: async ctx => { await press('Publish')!(ctx); await expect(await within(ctx.canvasElement).findByText('Fix 2 problems to continue')).toBeVisible(); },
};
export const SomeoneElseChangedIt: Story = {
  ...page('announcement', 'p-pool', { save: () => Promise.reject(refused(409, 'POST_CHANGED')) }),
  play: async ctx => { await press('Save changes')!(ctx); await expect(await within(ctx.canvasElement).findByText(/Someone else changed/)).toBeVisible(); },
};
export const PublishWithEmail: Story = {
  ...page('announcement', 'p-gate', { get: () => Promise.resolve(announcementDetail({ status: 'draft', publishAt: null, publishedAt: null, emailResidents: true })) }),
  play: async ctx => { await press('Publish')!(ctx); await expect(await within(ctx.canvasElement).findByRole('dialog')).toBeVisible(); },
};
export const TooManyEmails: Story = {
  ...page('announcement', undefined, { add: () => Promise.reject({ error: { code: 'POST_EMAIL_LIMIT', message: "This wasn't saved. Residents can be emailed about 10 posts a day, and 10 are already planned for that day. Untick “Also email it to residents”, or choose a later day." } }) }),
  play: async ctx => { await press('Publish')!(ctx); await expect(await within(ctx.canvasElement).findByText(/10 posts a day/)).toBeVisible(); },
};
export const Saving: Story = { ...page('announcement', undefined, { add: () => new Promise(() => undefined) }), play: press('Publish') };
export const Loading: Story = page('announcement', 'p-pool', { get: () => new Promise(() => undefined) });
export const CouldntLoad: Story = page('event', 'p-meeting', { get: () => Promise.reject(new Error('offline')) });
export const NotAllowed: Story = page('event', 'p-meeting', { get: () => Promise.reject(refused(403, 'FORBIDDEN')) });
