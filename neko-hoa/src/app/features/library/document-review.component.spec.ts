import { Component, input, output } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { Router } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { until } from '../board/architectural/arc-testing';
import { LibraryDetail, LibraryService } from '../../core/services/library.service';
import { PdfPageComponent } from '../../shared/pdf-page.component';
import { DocumentReviewComponent } from './document-review.component';
import { detailOf, doc, libraryProviders, listOf, pageOf, refused } from './library-testing';

/** pdf-page.component.spec.ts covers the drawing; here only the page it is given matters. */
@Component({ selector: 'app-pdf-page', standalone: true, template: 'PDF page {{ page() }}' })
class PdfPageStub {
  readonly data = input<ArrayBuffer | null>(null);
  readonly page = input(1);
  readonly opened = output<number>();
}

describe('DocumentReviewComponent (033 US3)', () => {
  let library: jasmine.SpyObj<LibraryService>;

  beforeEach(() => {
    library = jasmine.createSpyObj<LibraryService>('LibraryService',
      ['get', 'file', 'page', 'savePage', 'setReviewed', 'update', 'remove', 'requestConversion', 'step', 'references', 'link']);
    library.get.and.resolveTo(detailOf(doc()));
    library.file.and.resolveTo(new ArrayBuffer(1));
    library.page.and.callFake((_c, _d, n) => Promise.resolve(pageOf(n)));
    library.references.and.resolveTo([{ id: 'd1', number: 12, title: 'Community Rules' }, { id: 'd0', number: 3, title: 'Old Rules' }]);
  });

  async function open(query: Record<string, string> = {}) {
    const r = await render(DocumentReviewComponent, {
      providers: libraryProviders(library, { documentId: 'd1' }, query),
      configureTestBed: bed => bed.overrideComponent(DocumentReviewComponent, { remove: { imports: [PdfPageComponent] }, add: { imports: [PdfPageStub] } }),
    });
    await screen.findByRole('heading', { name: 'Community Rules' });
    return r;
  }
  const button = (name: string | RegExp) => screen.getByRole('button', { name });

  // US3-S1
  it('shows the PDF page and its text, and moves both together', async () => {
    await open({ page: '2' });
    expect(await screen.findByText('page 2')).toBeTruthy();
    expect(screen.getByText('PDF page 2')).toBeTruthy();
    fireEvent.click(button('Next'));
    expect(await screen.findByText('page 3')).toBeTruthy();
    expect(screen.getByText('PDF page 3')).toBeTruthy();
    const box = screen.getByRole('spinbutton') as HTMLInputElement;
    fireEvent.change(box, { target: { value: '99' } });
    expect(await screen.findByText('page 4')).toBeTruthy();
    expect((button('Next') as HTMLButtonElement).disabled).toBeTrue();
  });

  // Documents from before 033 have no page count until they are converted.
  it('pages through a PDF whose page count is not stored yet', async () => {
    library.get.and.resolveTo(detailOf(doc({ pageCount: null, pagesConverted: 0, conversionStatus: 'Failed', conversionError: 'This PDF is a scan.' })));
    const r = await open();
    const stub = r.fixture.debugElement.query(By.directive(PdfPageStub)).componentInstance as PdfPageStub;
    stub.opened.emit(3);
    r.detectChanges();
    expect(screen.getByText('of 3')).toBeTruthy();
    fireEvent.click(button('Next'));
    expect(await screen.findByText('PDF page 2')).toBeTruthy();
  });

  /** Pages after the first arrive when the test says so. */
  function slowPages(): Record<number, () => void> {
    const arrive: Record<number, () => void> = {};
    library.page.and.callFake((_c, _d, n) => (n === 1 ? Promise.resolve(pageOf(1)) : new Promise(resolve => { arrive[n] = () => resolve(pageOf(n)); })));
    return arrive;
  }

  it('offers Edit only for the text of the page on screen', async () => {
    const arrive = slowPages();
    await open();
    await screen.findByRole('button', { name: 'Edit' });
    fireEvent.click(button('Next'));
    await until(() => !!arrive[2]);
    expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull();
    arrive[2]();
    fireEvent.click(await screen.findByRole('button', { name: 'Edit' }));
    expect((await screen.findByRole('textbox', { name: /Text of this page/ }) as HTMLTextAreaElement).value).toBe('Text of **page 2** itself');
  });

  it('shows a page again when the person comes back before the next one loads', async () => {
    const arrive = slowPages();
    await open();
    await screen.findByText('page 1');
    fireEvent.click(button('Next'));
    await until(() => !!arrive[2]);
    fireEvent.click(button('Previous'));
    expect(await screen.findByText('page 1')).toBeTruthy();
  });

  it('names the pages without text', async () => {
    library.get.and.resolveTo(detailOf(doc(), { emptyPages: [3, 7] }));
    const r = await open();
    expect(screen.getByText(/No text was found on pages 3 and 7\./)).toBeTruthy();
    const c = r.fixture.componentInstance;
    expect([c.pageList([4]), c.pageList([1, 2, 3]), c.pageList(Array.from({ length: 12 }, (_, i) => i + 1))])
      .toEqual(['page 4', 'pages 1, 2 and 3', 'pages 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 and 2 more']);
  });

  it('keeps what the person types while the details are being saved', async () => {
    let finish!: () => void;
    library.update.and.returnValue(new Promise(resolve => { finish = () => resolve(detailOf(doc({ title: 'New title' }))); }));
    await open();
    const title = await screen.findByLabelText('Title') as HTMLInputElement;
    await until(() => title.value === 'Community Rules');
    fireEvent.input(title, { target: { value: 'New title' } });
    fireEvent.click(button('Save details'));
    const summary = screen.getByLabelText('Summary') as HTMLTextAreaElement;
    fireEvent.input(summary, { target: { value: 'Typed meanwhile' } });
    finish();
    await until(() => !(button('Save details') as HTMLButtonElement).disabled);
    expect(summary.value).toBe('Typed meanwhile');
    expect(screen.queryByText('Saved')).toBeNull();
    fireEvent.click(button('Save details'));
    expect(library.update.calls.mostRecent().args[2]).toEqual({ summary: 'Typed meanwhile' });
  });

  // US3-S2
  it('saves an edited page', async () => {
    library.savePage.and.resolveTo(pageOf(1, { markdown: 'Corrected', version: 2, editedAt: '2026-12-20T10:00:00Z', editedBy: 'Sam Lee' }));
    await open();
    fireEvent.click(await screen.findByRole('button', { name: 'Edit' }));
    fireEvent.input(await screen.findByRole('textbox', { name: /Text of this page/ }), { target: { value: 'Corrected' } });
    expect((button('Next') as HTMLButtonElement).disabled).toBeTrue();
    fireEvent.click(button('Save'));
    expect(await screen.findByText('Corrected')).toBeTruthy();
    expect(library.savePage).toHaveBeenCalledOnceWith('c1', 'd1', { pageNumber: 1, version: 1, markdown: 'Corrected' });
    expect(screen.getByText('Edited by Sam Lee on Dec 20, 2026.')).toBeTruthy();
  });

  it('takes no more typing while the page is being saved', async () => {
    let finish!: () => void;
    library.savePage.and.returnValue(new Promise(resolve => { finish = () => resolve(pageOf(1, { markdown: 'Corrected', version: 2 })); }));
    await open();
    fireEvent.click(await screen.findByRole('button', { name: 'Edit' }));
    const editor = await screen.findByRole('textbox', { name: /Text of this page/ }) as HTMLTextAreaElement;
    expect(editor.readOnly).toBeFalse();
    fireEvent.click(button('Save'));
    await until(() => editor.readOnly);
    finish();
    expect(await screen.findByText('Corrected')).toBeTruthy();
  });

  it('says when converting again stopped, and still shows the earlier text', async () => {
    library.get.and.resolveTo(detailOf(doc({ conversionError: 'The AI service declined to convert this document.', pagesConverted: 0 })));
    await open();
    expect(await screen.findByText(/The last conversion didn't finish/)).toBeTruthy();
    expect(screen.getByText(/The AI service declined/)).toBeTruthy();
    expect(await screen.findByText('page 1')).toBeTruthy();
  });

  // US3-S3
  it('offers the other version when someone saved first, and never overwrites it silently', async () => {
    library.savePage.and.rejectWith(refused(409, { code: 'PAGE_CHANGED', message: 'Someone else changed this page after you opened it.' }));
    await open();
    fireEvent.click(await screen.findByRole('button', { name: 'Edit' }));
    const editor = await screen.findByRole('textbox', { name: /Text of this page/ }) as HTMLTextAreaElement;
    fireEvent.input(editor, { target: { value: 'Mine' } });
    library.page.and.resolveTo(pageOf(1, { markdown: 'Theirs', version: 5 }));
    fireEvent.click(button('Save'));
    fireEvent.click(await screen.findByRole('button', { name: 'Keep mine' }));
    await until(() => !(button('Save') as HTMLButtonElement).disabled);
    fireEvent.click(button('Save'));
    await until(() => library.savePage.calls.count() === 2);
    expect(library.savePage.calls.mostRecent().args[2]).toEqual({ pageNumber: 1, version: 5, markdown: 'Mine' });
    fireEvent.click(await screen.findByRole('button', { name: 'Show their version' }));
    await until(() => editor.value === 'Theirs');
  });

  // US3-S4
  it('marks reviewed, names the reviewer, and reopens', async () => {
    library.setReviewed.and.callFake((_c, _d, reviewed) => Promise.resolve(detailOf(doc({ reviewStatus: reviewed ? 'Reviewed' : 'Draft' }),
      reviewed ? { reviewedBy: 'Sam Lee', reviewedAt: '2026-12-20T10:00:00Z' } : {})));
    await open();
    fireEvent.click(button('Mark reviewed'));
    expect(await screen.findByText('Reviewed by Sam Lee on Dec 20, 2026.')).toBeTruthy();
    expect(screen.queryByText('Draft')).toBeNull();
    fireEvent.click(button('Reopen'));
    expect(await screen.findByText('Draft')).toBeTruthy();
  });

  // US2-S8 and US3-S5
  it('shows the suggested visibility without applying it, and offers only permitted levels', async () => {
    library.get.and.resolveTo(detailOf(doc(), { suggestedVisibility: 'Owner', suggestedCategory: 'Governing' }));
    library.update.and.callFake((_c, _d, patch) => Promise.resolve(detailOf(doc({ ...patch } as any))));
    await open();
    const visibility = await screen.findByLabelText('Who can see it') as HTMLSelectElement;
    await until(() => visibility.value === 'Board');
    expect(screen.getByText('Suggested by AI: Owners.')).toBeTruthy();
    expect(screen.getByText('Suggested by AI: Governing.')).toBeTruthy();
    expect(Array.from(visibility.options).map(o => o.value)).toEqual(['Owner', 'Board']);
    fireEvent.change(visibility, { target: { value: 'Owner' } });
    fireEvent.change(await screen.findByLabelText('Replaces'), { target: { value: 'd0' } });
    fireEvent.input(screen.getByLabelText('Summary'), { target: { value: '' } });
    fireEvent.click(button('Save details'));
    expect(await screen.findByText('Saved')).toBeTruthy();
    expect(library.update).toHaveBeenCalledOnceWith('c1', 'd1', { visibility: 'Owner', supersedesDocumentId: 'd0', summary: null });
  });

  it('keeps what the person typed when the details refresh', async () => {
    let finish!: (d: LibraryDetail) => void;
    library.get.and.returnValues(Promise.resolve(detailOf(doc({ conversionStatus: 'Converting', pagesConverted: 1 }), { summary: null })),
      new Promise<LibraryDetail>(resolve => { finish = resolve; }));
    library.step.and.resolveTo({ outcome: 'Done', document: doc() });
    await open();
    const title = await screen.findByLabelText('Title') as HTMLInputElement;
    await until(() => title.value === 'Community Rules');
    fireEvent.input(title, { target: { value: 'My title' } });
    finish(detailOf(doc({ title: 'Drafted title' }), { summary: 'Drafted summary' }));
    await until(() => (screen.getByLabelText('Summary') as HTMLTextAreaElement).value === 'Drafted summary');
    expect(title.value).toBe('My title');
  });

  // US2-S3
  it('converts while open, showing each finished page', async () => {
    library.get.and.returnValues(Promise.resolve(detailOf(doc({ conversionStatus: 'Pending', pagesConverted: 0 }))), Promise.resolve(detailOf(doc())));
    let more!: () => void;
    library.step.and.returnValues(
      Promise.resolve({ outcome: 'Progress', document: doc({ conversionStatus: 'Converting', pagesConverted: 1 }) }),
      new Promise(resolve => { more = () => resolve({ outcome: 'Done', document: doc() }); }));
    await open();
    expect(await screen.findByText('page 1')).toBeTruthy();
    expect(screen.getAllByText(/Converting · 1 of 4 pages/).length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: 'Mark reviewed' })).toBeNull();
    fireEvent.click(button('Next'));
    expect(await screen.findByText("This page isn't converted yet.")).toBeTruthy();
    more();
    expect(await screen.findByText('page 2')).toBeTruthy();
    expect(button('Mark reviewed')).toBeTruthy();
  });

  // US2-S6
  it('gives the reason a conversion failed, and starts it again', async () => {
    library.get.and.resolveTo(detailOf(doc({ conversionStatus: 'Failed', conversionError: 'The conversion failed several times. Try again later.', pagesConverted: 0 })));
    library.requestConversion.and.resolveTo(detailOf(doc({ conversionStatus: 'Pending', pagesConverted: 0 })));
    library.step.and.returnValue(new Promise(() => undefined));
    await open();
    expect(screen.getByRole('alert').textContent).toContain('failed several times');
    fireEvent.click(button('Try again'));
    expect((await screen.findAllByText(/Waiting to convert/)).length).toBeGreaterThan(0);
    expect(library.requestConversion).toHaveBeenCalledOnceWith('c1', 'd1', false);
    expect(library.step).toHaveBeenCalled();
  });

  it('asks before starting over or deleting, and leaves after a delete', async () => {
    library.remove.and.resolveTo(null);
    await open();
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fireEvent.click(button('Convert again from the start'));
    fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Cancel' }));
    await until(() => screen.queryByRole('dialog') === null);
    expect(library.requestConversion).not.toHaveBeenCalled();
    fireEvent.click(button('Delete document'));
    fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Delete' }));
    await until(() => navigate.calls.any());
    expect(library.remove).toHaveBeenCalledOnceWith('c1', 'd1');
    expect(navigate).toHaveBeenCalledWith(['/app/board/documents']);
  });

  it('opens the PDF at the page on screen with the opener severed', async () => {
    library.link.and.resolveTo('https://files.test/a.pdf#page=1');
    const tab = { opener: {}, location: { href: '' }, close: () => undefined };
    spyOn(window, 'open').and.returnValue(tab as any);
    await open();
    fireEvent.click(button('Open PDF'));
    await until(() => tab.location.href !== '');
    expect(tab.location.href).toBe('https://files.test/a.pdf#page=1');
    expect(tab.opener).toBeNull();
  });

  it('shows a missing document as an error', async () => {
    library.get.and.rejectWith(refused(404, { code: 'DOCUMENT_NOT_FOUND', message: 'Document not found.' }));
    await render(DocumentReviewComponent, { providers: libraryProviders(library, { documentId: 'nope' }) });
    expect((await screen.findByRole('alert')).textContent).toContain('Document not found.');
  });
});
