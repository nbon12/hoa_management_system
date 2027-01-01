import type { Meta, StoryObj } from '@storybook/angular';
import { OLD_MILL, SAKURA, contextFor, refused, withServices } from '../../../../storybook/company-fixtures';
import { HOMES, NO_HOMES, RETIRED, homesPage, homesServiceStub } from '../../../../storybook/homes-fixtures';
import { HomesSectionComponent } from './homes-section.component';

// 038 US1: the Homes section, in each of its states. The design checks open every one.
const meta: Meta<HomesSectionComponent> = { title: 'Screens/Homes', component: HomesSectionComponent };
export default meta;
type Story = StoryObj<HomesSectionComponent>;

const homes = (list: () => Promise<unknown>, settings = SAKURA): Story =>
  ({ decorators: [withServices({ context: contextFor(settings), extra: [homesServiceStub({ list })] })] });

export const Ready: Story = homes(() => Promise.resolve(homesPage()));
export const Loading: Story = homes(() => new Promise(() => undefined));
export const CouldntLoad: Story = homes(() => Promise.reject(new Error('offline')));
export const Empty: Story = homes(() => Promise.resolve(NO_HOMES));
export const NothingMatches: Story = homes(() => Promise.resolve(homesPage([], { total: 0 })));
export const RetiredHomes: Story = homes(() => Promise.resolve(homesPage([RETIRED], { total: 1 })));
export const Archived: Story = homes(() => Promise.resolve(homesPage(HOMES.slice(0, 2), { total: 2, canWrite: false })), OLD_MILL);
export const NotAllowed: Story = homes(() => Promise.reject(refused(403, 'FORBIDDEN')));
