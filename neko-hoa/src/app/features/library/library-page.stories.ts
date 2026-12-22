import type { Meta, StoryObj } from '@storybook/angular';
import { applicationConfig } from '@storybook/angular';
import { storyAt } from '../../../storybook/variants';
import { LibraryPageComponent } from './library-page.component';
import { doc, libraryProviders, listOf } from './library-testing';

// 033 design §1: the Documents page in each state. The step never finishes, so progress stays on screen.
const meta: Meta<LibraryPageComponent> = { title: 'Library/LibraryPage', component: LibraryPageComponent };
export default meta;
type Story = StoryObj<LibraryPageComponent>;
const at = storyAt<LibraryPageComponent>();

const documents = [
  doc({ id: 'd1', number: 21, title: '2026 Landscape Contract', category: 'Contracts', conversionStatus: 'Converting', pagesConverted: 6, pageCount: 24 }),
  doc({ id: 'd2', number: 12, title: 'Community Rules', visibility: 'Owner', reviewStatus: 'Reviewed' }),
  doc({ id: 'd3', number: 14, title: 'Pool Notice (scan)', conversionStatus: 'Failed', conversionError: 'This PDF is a scan with no text in it. Converting scans needs AI conversion, which is switched off here.' }),
  doc({ id: 'd4', number: 7, title: 'Bylaws', category: 'Governing', visibility: 'Owner', conversionStatus: 'NotRequested', pageCount: null }),
];
const withLibrary = (items = documents) => applicationConfig({
  providers: libraryProviders({
    list: () => Promise.resolve(listOf(items, { counts: { all: items.length, needsReview: 1, failed: 1 } })),
    step: () => new Promise(() => undefined),
    wordGroups: () => Promise.resolve({ items: [{ id: 'g1', terms: ['clubhouse', 'amenity center'] }], total: 1, limit: 100, offset: 0 }),
  }),
});

export const Desktop: Story = at('desktop', { decorators: [withLibrary()] });
export const Phone: Story = at('phone', { decorators: [withLibrary()] });
export const Empty: Story = at('desktop', { decorators: [withLibrary([])] });
