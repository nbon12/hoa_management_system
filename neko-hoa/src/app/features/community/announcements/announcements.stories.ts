import type { Meta, StoryObj } from '@storybook/angular';
import { CommunityService } from '../../../core/services/community.service';
import { withServices } from '../../../../storybook/company-fixtures';
import { FEED } from '../../../../storybook/posts-fixtures';
import { AnnouncementsComponent } from './announcements.component';

// 040: the resident's feed. The design checks open every one.
const meta: Meta<AnnouncementsComponent> = { title: 'Screens/Community feed', component: AnnouncementsComponent };
export default meta;
type Story = StoryObj<AnnouncementsComponent>;

const POLL = { question: 'Which should we do first?', options: [{ label: 'Playground', percent: 60 }, { label: 'Tennis courts', percent: 40 }], totalVotes: 87, closesLabel: 'Closes June 30' };
const feed = (answer: () => Promise<unknown>, poll: unknown = null): Story =>
  ({ decorators: [withServices({ extra: [{ provide: CommunityService, useValue: { getAnnouncements: answer, getPoll: () => Promise.resolve(poll) } }] })] });

export const Default: Story = feed(() => Promise.resolve(FEED), POLL);
export const WithoutAPoll: Story = feed(() => Promise.resolve(FEED));
export const NothingYet: Story = feed(() => Promise.resolve([]));
export const Loading: Story = feed(() => new Promise(() => undefined));
export const CouldntLoad: Story = feed(() => Promise.reject(new Error('offline')));
