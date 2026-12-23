import type { Meta, StoryObj } from '@storybook/angular';
import { applicationConfig } from '@storybook/angular';
import { storyAt } from '../../../storybook/variants';
import { ResponsibilityList, ResponsibilityService } from '../../core/services/responsibility.service';
import { libraryProviders } from '../library/library-testing';
import { ResponsibilitiesPageComponent } from './responsibilities-page.component';
import { rowOf, rowsOf } from './responsibility-testing';

// 036 design §1: the list in each state.
const meta: Meta<ResponsibilitiesPageComponent> = { title: 'Library/Responsibilities', component: ResponsibilitiesPageComponent };
export default meta;
type Story = StoryObj<ResponsibilitiesPageComponent>;
const at = storyAt<ResponsibilitiesPageComponent>();

const rows = [
  rowOf(),
  rowOf({
    id: 'r2', item: 'Entrance beds', aliases: [], maintains: { party: 'Community', communityId: null, label: "An association (the documents don't say which)" },
    confidence: 'Conflict', drafted: true, notes: 'The master declaration gives them to the neighborhood. The rules give them to the master.', visibility: 'Board',
  }),
  rowOf({ id: 'r3', item: 'Holiday lights', aliases: ['decorations'], confidence: 'Operational', drafted: false, sources: [] }),
];
const withRows = (list: ResponsibilityList) => applicationConfig({
  providers: [
    ...libraryProviders({ references: () => Promise.resolve([{ id: 'd1', number: 12, title: 'Covenants' }]) }),
    { provide: ResponsibilityService, useValue: { list: () => Promise.resolve(list), documents: () => Promise.resolve([{ id: 'd1', number: 12, title: 'Covenants', association: null }]) } },
  ],
});

export const Desktop: Story = at('desktop', { decorators: [withRows(rowsOf(rows))] });
export const Phone: Story = at('phone', { decorators: [withRows(rowsOf(rows))] });
export const Manager: Story = at('desktop', { decorators: [withRows(rowsOf(rows, { canDecide: false }))] });
export const Empty: Story = at('desktop', { decorators: [withRows(rowsOf([]))] });
