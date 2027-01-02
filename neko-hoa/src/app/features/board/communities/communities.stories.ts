import type { Meta, StoryObj } from '@storybook/angular';
import { JORDAN, refused, withServices } from '../../../../storybook/company-fixtures';
import { BoardService } from '../../../core/services/board.service';
import { CommunitiesComponent } from './communities.component';

// 044 US4: the communities a person serves in. The design checks open every one.
const meta: Meta<CommunitiesComponent> = { title: 'Screens/My communities', component: CommunitiesComponent };
export default meta;
type Story = StoryObj<CommunitiesComponent>;

const list = (getMyCommunities: () => Promise<unknown>): Story =>
  ({ decorators: [withServices({ user: JORDAN, extra: [{ provide: BoardService, useValue: { getMyCommunities } }] })] });
const page = (items: unknown[]) => () => Promise.resolve({ items, total: items.length, limit: 25, offset: 0 });

export const Default: Story = list(page([
  { id: 'c-cp', communityName: 'Cedar Point', role: 'CommunityManager', status: 'Onboarding' },
  { id: 'c-hr', communityName: 'Harbor Row', role: 'BoardMember/CommunityManager', status: 'Active' },
  { id: 'c-wb', communityName: 'Willow Bend', role: 'BoardMember', status: 'Active' },
]));
export const None: Story = list(page([]));
export const Loading: Story = list(() => new Promise(() => undefined));
export const CouldntLoad: Story = list(() => Promise.reject(new Error('offline')));
export const NotAllowed: Story = list(() => Promise.reject(refused(403, 'FORBIDDEN')));
