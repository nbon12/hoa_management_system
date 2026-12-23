import type { Meta, StoryObj } from '@storybook/angular';
import { applicationConfig } from '@storybook/angular';
import { storyAt } from '../../../storybook/variants';
import { LibraryDocument } from '../../core/services/library.service';
import { DocumentReviewComponent } from './document-review.component';
import { detailOf, doc, libraryProviders, listOf, pageOf } from './library-testing';

// 033 design §3: the review screen. The PDF pane has no file here, so it shows its fallback.
const meta: Meta<DocumentReviewComponent> = { title: 'Library/DocumentReview', component: DocumentReviewComponent };
export default meta;
type Story = StoryObj<DocumentReviewComponent>;
const at = storyAt<DocumentReviewComponent>();

const withDocument = (over: Partial<LibraryDocument> = {}) => applicationConfig({
  providers: libraryProviders({
    get: () => Promise.resolve(detailOf(doc(over), { suggestedVisibility: 'Owner' })),
    file: () => Promise.resolve(new ArrayBuffer(8)),
    page: (_c, _d, n) => Promise.resolve(pageOf(n, { markdown: '## Section 3. Fences\n\n**3.1** A fence may be at most 6 feet high.\n\n| Color | Allowed |\n|---|---|\n| Black | Yes |\n| Red | No |' })),
    references: () => Promise.resolve([{ id: 'd0', number: 3, title: 'Old Rules' }]),
    step: () => new Promise(() => undefined),
  }, { documentId: 'd1' }),
});

export const Desktop: Story = at('desktop', { decorators: [withDocument()] });
export const Phone: Story = at('phone', { decorators: [withDocument()] });
export const Converting: Story = at('desktop', { decorators: [withDocument({ conversionStatus: 'Converting', pagesConverted: 2 })] });
