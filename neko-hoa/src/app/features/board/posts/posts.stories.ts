import { signal } from '@angular/core';
import type { Meta, StoryObj } from '@storybook/angular';
import { expect, userEvent, within } from 'storybook/test';
import { PostMailService, PostMailState } from '../../../core/services/post-mail.service';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { MORGAN, NO_POSTS, postRoute, postsPage, postsServiceStub } from '../../../../storybook/posts-fixtures';
import { PostsPageComponent } from './posts-page.component';

// 040: the editors' list. The design checks open every one.
const meta: Meta<PostsPageComponent> = { title: 'Screens/Announcements and events', component: PostsPageComponent };
export default meta;
type Story = StoryObj<PostsPageComponent>;

const list = (answer: () => Promise<unknown>): Story =>
  ({ decorators: [withServices({ user: MORGAN, extra: [postRoute(), postsServiceStub({ list: answer })] })] });

export const Default: Story = list(() => Promise.resolve(postsPage()));
export const NothingYet: Story = list(() => Promise.resolve(NO_POSTS));
export const NothingMatches: Story = list(() => Promise.resolve(postsPage([])));
export const Loading: Story = list(() => new Promise(() => undefined));
export const CouldntLoad: Story = list(() => Promise.reject(new Error('offline')));
export const NotAllowed: Story = list(() => Promise.reject(refused(403, 'FORBIDDEN')));
const mailing = (state: PostMailState): Story =>
  ({ decorators: [withServices({ user: MORGAN, extra: [postRoute(), postsServiceStub(), { provide: PostMailService, useValue: { state: signal(state), seen: () => undefined } }] })] });
export const Emailing: Story = mailing({ title: 'Pool opens Saturday', total: 131, sent: 50, failed: 0, phase: 'sending' });
export const Emailed: Story = mailing({ title: 'Pool opens Saturday', total: 131, sent: 128, failed: 3, phase: 'done' });
export const Remove: Story = {
  ...Default,
  play: async ({ canvasElement }) => {
    await userEvent.click(await within(canvasElement).findByRole('button', { name: 'Remove Pool opens Saturday' }));
    await expect(await within(canvasElement).findByRole('dialog')).toBeVisible();
  },
};
