import { Router } from '@angular/router';
import { TestBed } from '@angular/core/testing';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { until } from '../board/architectural/arc-testing';
import { LibraryService } from '../../core/services/library.service';
import { BoardNavigationService } from '../../core/services/board-navigation.service';
import { ToastService } from '../../core/services/toast.service';
import { LibraryPageComponent } from './library-page.component';
import { runConversion } from './conversion-runner';
import { statusLabel } from './library-format';
import { doc, libraryProviders, listOf, refused } from './library-testing';

describe('LibraryPageComponent (033 US2, US4)', () => {
  let library: jasmine.SpyObj<LibraryService>;

  beforeEach(() => {
    library = jasmine.createSpyObj<LibraryService>('LibraryService',
      ['list', 'add', 'step', 'search', 'wordGroups', 'addWordGroup', 'removeWordGroup']);
    library.wordGroups.and.resolveTo([{ id: 'g1', terms: ['clubhouse', 'amenity center'] }]);
    library.list.and.resolveTo(listOf([doc(), doc({ id: 'd2', number: 13, title: 'Bylaws', visibility: 'Owner', reviewStatus: 'Reviewed' })]));
  });

  const open = async (params: Record<string, string> = {}) => {
    const r = await render(LibraryPageComponent, { providers: libraryProviders(library, params) });
    return r;
  };

  it('lists documents with who can see them and their status in words', async () => {
    await open();
    const row = (await screen.findByRole('link', { name: 'Community Rules' })).closest('tr')!;
    expect(row.textContent).toContain('D12');
    expect(row.textContent).toContain('4 pages');
    expect(within(row).getByText('Board')).toBeTruthy();
    expect(within(row).getByText('Draft')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Bylaws' }).getAttribute('href')).toBe('/app/board/documents/d2');
    expect(library.list).toHaveBeenCalledWith('c1', { filter: 'all', limit: 25, offset: 0 });
  });

  it('in the company area uses the community in the address, and names it', async () => {
    await open({ communityId: 'c9' });
    expect((await screen.findByRole('link', { name: 'Bylaws' })).getAttribute('href')).toBe('/app/company/communities/c9/documents/d2');
    expect(await screen.findByText(/Maple Court/)).toBeTruthy();
    expect(library.list.calls.mostRecent().args[0]).toBe('c9');
  });

  // The address names the community, so a reload or a bookmark opens the same one for someone with several.
  it('opens the community the address names, and puts the active one in the address', async () => {
    const providers = libraryProviders(library, {}, { community: 'c2' }, ['c1', 'c2']);
    await render(LibraryPageComponent, { providers });
    await until(() => library.list.calls.count() > 0);
    expect(library.list.calls.allArgs().map(a => a[0])).toEqual(['c2']);
    expect(TestBed.inject(BoardNavigationService).activeCommunityId()).toBe('c2');

    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    TestBed.inject(BoardNavigationService).setActiveCommunity('c1');
    await until(() => navigate.calls.count() > 0);
    expect(navigate).toHaveBeenCalledOnceWith([], { queryParams: { community: 'c1' }, queryParamsHandling: 'merge', replaceUrl: true });
  });

  it('ignores a community in the address where the person has no role', async () => {
    await render(LibraryPageComponent, { providers: libraryProviders(library, {}, { community: 'c9' }) });
    await until(() => library.list.calls.count() > 0);
    expect(library.list.calls.mostRecent().args[0]).toBe('c1');
  });

  it('filters and pages through the server', async () => {
    library.list.and.resolveTo(listOf([doc()], { total: 60, counts: { all: 60, needsReview: 7, failed: 0 } }));
    await open();
    fireEvent.click(await screen.findByRole('button', { name: 'Page 2' }));
    await until(() => library.list.calls.mostRecent().args[1]!.offset === 25);
    fireEvent.click(await screen.findByRole('button', { name: 'Needs review · 7' }));
    await until(() => library.list.calls.mostRecent().args[1]!.filter === 'needsReview');
    expect(library.list.calls.mostRecent().args[1]!.offset).toBe(0);
  });

  it('says why the list could not load, and tries again', async () => {
    library.list.and.rejectWith(refused(403));
    await open();
    expect((await screen.findByRole('alert')).textContent).toContain("don't have access");
    library.list.and.resolveTo(listOf([doc()]));
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    expect(await screen.findByRole('link', { name: 'Community Rules' })).toBeTruthy();
  });

  it('invites the first document when there are none', async () => {
    library.list.and.resolveTo(listOf([]));
    await open();
    expect(await screen.findByText(/Add your declaration, bylaws/)).toBeTruthy();
  });

  // US2-S3: the open page keeps the conversion going and shows its progress.
  it('converts waiting documents step by step and shows progress', async () => {
    const waiting = doc({ conversionStatus: 'Pending', pagesConverted: 0 });
    library.list.and.returnValues(Promise.resolve(listOf([waiting])), Promise.resolve(listOf([doc()])));
    let finish!: () => void;
    library.step.and.returnValues(
      Promise.resolve({ outcome: 'Progress', document: doc({ conversionStatus: 'Converting', pagesConverted: 2 }) }),
      new Promise(resolve => { finish = () => resolve({ outcome: 'Done', document: doc() }); }));
    await open();
    expect(await screen.findByText('Converting · 2 of 4 pages')).toBeTruthy();
    expect(screen.getByRole('progressbar', { name: 'Converting Community Rules' })).toBeTruthy();
    finish();
    expect(await screen.findByText('Draft')).toBeTruthy();
    expect(library.step).toHaveBeenCalledTimes(2);
  });

  // A failed step can wait up to 50 minutes for its next try.
  it('converts the other documents while one waits to be tried again', async () => {
    const waiting = (id: string, over = {}) => doc({ id, title: id, conversionStatus: 'Pending', pagesConverted: 0, ...over });
    library.list.and.resolveTo(listOf([waiting('d1'), waiting('d2')]));
    library.step.and.callFake((_community, id) => Promise.resolve(id === 'd1'
      ? { outcome: 'Busy' as const, document: waiting('d1', { conversionRetryAt: new Date(Date.now() + 600_000).toISOString() }) }
      : { outcome: 'Done' as const, document: doc({ id: 'd2', title: 'd2' }) }));
    await open();
    expect(await screen.findByText('Draft')).toBeTruthy();
    expect(library.step.calls.allArgs()).toEqual([['c1', 'd1'], ['c1', 'd2']]);
  });

  // Busy without a time for the next try: the server may be at its limit, so asking about the others changes nothing.
  it('pauses for every document when the server is busy, then starts with another one', async () => {
    const waiting = (id: string) => doc({ id, title: id, conversionStatus: 'Pending', pagesConverted: 0 });
    library.list.and.resolveTo(listOf([waiting('d1'), waiting('d2')]));
    library.step.and.callFake((_community, id) => Promise.resolve({ outcome: 'Busy' as const, document: waiting(id) }));
    jasmine.clock().install().mockDate(new Date());
    try {
      const { fixture } = await open();
      const pass = async (ms: number) => { for (let t = 0; t < ms; t += 500) { jasmine.clock().tick(500); for (let i = 0; i < 10; i++) await Promise.resolve(); } };
      await pass(4000);
      expect(library.step.calls.allArgs()).toEqual([['c1', 'd1']]);
      await pass(3000);
      expect(library.step.calls.allArgs()).toEqual([['c1', 'd1'], ['c1', 'd2']]);
      fixture.destroy();
    } finally {
      jasmine.clock().uninstall();
    }
  });

  it('converts the next community\'s documents after switching to it mid-conversion', async () => {
    const waiting = (id: string) => doc({ id, conversionStatus: 'Pending', pagesConverted: 0 });
    library.list.and.callFake(community => Promise.resolve(listOf([waiting(community === 'c1' ? 'd1' : 'd2')])));
    let finish!: () => void;
    library.step.and.callFake((_community, id) => (id === 'd1'
      ? new Promise(resolve => { finish = () => resolve({ outcome: 'Progress', document: waiting('d1') }); })
      : new Promise(() => undefined)));
    await open();
    await until(() => !!finish);
    TestBed.inject(BoardNavigationService).setActiveCommunity('c2');
    await until(() => library.list.calls.mostRecent().args[0] === 'c2');
    expect(library.step).toHaveBeenCalledTimes(1);
    finish();
    await until(() => library.step.calls.mostRecent().args[0] === 'c2');
    expect(library.step.calls.mostRecent().args).toEqual(['c2', 'd2']);
  });

  it('opens a search result on the review screen at its page', async () => {
    library.search.and.resolveTo({ items: [{ documentId: 'd2', number: 13, pageNumber: 5, communityId: 'c1', communityName: 'Maple Court', title: 'Bylaws',
      reviewStatus: 'Draft', snippet: [{ text: 'a ', match: false }, { text: 'quorum', match: true }] }], total: 1, limit: 8, offset: 0 });
    await open();
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    const box = await screen.findByRole('searchbox', { name: 'Search inside documents' }) as HTMLInputElement;
    box.value = 'quorum';
    fireEvent.submit(box.form!);
    const hit = await screen.findByRole('button', { name: /D13 p\.5/ });
    expect(library.search).toHaveBeenCalledWith('quorum', { community: 'c1', limit: 8, offset: 0 });
    expect(hit.querySelector('mark')!.textContent).toBe('quorum');
    expect(screen.queryByRole('table')).toBeNull();
    fireEvent.click(hit);
    expect(navigate).toHaveBeenCalledWith(['/app/board/documents', 'd2'], { queryParams: { page: 5 } });
    fireEvent.click(screen.getByRole('button', { name: 'Clear' }));
    expect(await screen.findByRole('table')).toBeTruthy();
  });

  it('tells a failed search from one with no matches', async () => {
    await open();
    const box = await screen.findByRole('searchbox') as HTMLInputElement;
    box.value = 'gazebo';
    library.search.and.resolveTo({ items: [], total: 0, limit: 8, offset: 0 });
    fireEvent.submit(box.form!);
    expect(await screen.findByText(/No page matches/)).toBeTruthy();
    library.search.and.rejectWith(refused(429));
    fireEvent.submit(box.form!);
    expect((await screen.findByText(/Too many searches/))).toBeTruthy();
  });

  // US2-S1: Board is preselected; a level the person couldn't read isn't offered (US3-S5).
  it('adds a document, with Board preselected and only permitted levels', async () => {
    library.add.and.resolveTo(doc({ id: 'd3', number: 14, title: 'pool rules 2024' }));
    await open();
    const toast = spyOn(TestBed.inject(ToastService), 'show');
    await until(() => !(screen.getByRole('button', { name: 'Add a document' }) as HTMLButtonElement).disabled);
    fireEvent.click(screen.getByRole('button', { name: 'Add a document' }));
    const dialog = await screen.findByRole('dialog');
    await until(() => (within(dialog).getByRole('radio', { name: /^Board/ }) as HTMLInputElement).checked);
    expect(within(dialog).queryByRole('radio', { name: /^Managers/ })).toBeNull();

    fireEvent.click(within(dialog).getByRole('button', { name: 'Add document' }));
    expect((await within(dialog).findByRole('alert')).textContent).toContain('Choose a PDF file.');

    const file = new File(['%PDF-1.4'], 'pool_rules-2024.pdf', { type: 'application/pdf' });
    fireEvent.change(within(dialog).getByLabelText('PDF file'), { target: { files: [file] } });
    await until(() => (within(dialog).getByLabelText('Title') as HTMLInputElement).value === 'pool rules 2024');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Add document' }));
    await until(() => screen.queryByRole('dialog') === null);
    expect(library.add).toHaveBeenCalledOnceWith('c1', file, { title: '', category: 'Governing', visibility: 'Board' });
    expect(toast).toHaveBeenCalledWith('Added pool rules 2024 as D14.');
  });

  // US2-S2: the server's reason is shown, and the dialog stays open.
  it('shows why an upload was refused', async () => {
    library.add.and.rejectWith(refused(422, { code: 'UNUSABLE_FILE', message: 'This PDF is password-protected. Remove the password and add it again.' }));
    await open();
    await until(() => !(screen.getByRole('button', { name: 'Add a document' }) as HTMLButtonElement).disabled);
    fireEvent.click(screen.getByRole('button', { name: 'Add a document' }));
    const dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByLabelText('PDF file'), { target: { files: [new File(['x'], 'a.pdf')] } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Add document' }));
    expect((await within(dialog).findByRole('alert')).textContent).toContain('password-protected');
  });

  it('refuses a file over the limit without sending it', async () => {
    library.list.and.resolveTo(listOf([doc()], { maxFileBytes: 2 * 1024 * 1024, aiConversion: false }));
    await open();
    await until(() => !(screen.getByRole('button', { name: 'Add a document' }) as HTMLButtonElement).disabled);
    fireEvent.click(screen.getByRole('button', { name: 'Add a document' }));
    const dialog = await screen.findByRole('dialog');
    expect(dialog.textContent).toContain("Scanned documents can't be converted yet");
    fireEvent.change(within(dialog).getByLabelText('PDF file'), { target: { files: [new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'big.pdf')] } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Add document' }));
    expect((await within(dialog).findByRole('alert')).textContent).toContain('at most 2 MB');
    expect(library.add).not.toHaveBeenCalled();
  });

  it('adds and removes word groups, and shows a refusal on the field (US4)', async () => {
    library.addWordGroup.and.resolveTo({ id: 'g2', terms: ['pool', 'natatorium'] });
    library.removeWordGroup.and.resolveTo(null);
    await open();
    const box = await screen.findByLabelText('New group') as HTMLInputElement;
    box.value = 'pool, natatorium, ';
    fireEvent.submit(box.form!);
    expect(await screen.findByText('natatorium')).toBeTruthy();
    expect(library.addWordGroup).toHaveBeenCalledWith('c1', ['pool', 'natatorium']);
    fireEvent.click(screen.getByRole('button', { name: 'Remove the group clubhouse, amenity center' }));
    await until(() => screen.queryByText('clubhouse') === null);
    library.addWordGroup.and.rejectWith(refused(422, { errors: [{ field: 'terms', message: 'Enter at least two different words, separated by commas.' }] }));
    box.value = 'pool';
    fireEvent.submit(box.form!);
    expect(await screen.findByText(/at least two different words/)).toBeTruthy();
    expect(box.getAttribute('aria-invalid')).toBe('true');
  });
});

describe('runConversion (033)', () => {
  const document = doc();
  async function run(steps: (string | Error)[], alive = () => true) {
    const pauses: number[] = [];
    let calls = 0;
    await runConversion({
      alive, onUpdate: () => undefined, pause: async ms => void pauses.push(ms),
      step: async () => {
        const next = steps[calls++];
        if (next === undefined || next instanceof Error) throw next ?? new Error('ran past the end');
        return { outcome: next as any, document };
      },
    });
    return { calls, pauses };
  }

  it('stops when done, failed or no longer queued', async () => {
    for (const last of ['Done', 'Failed', 'NotQueued']) expect((await run(['Progress', last])).calls).toBe(2);
  });
  it('waits while someone else holds the document', async () => expect(await run(['Busy', 'Done'])).toEqual({ calls: 2, pauses: [5000] }));
  it('waits until the time of the next try after a failed step', async () => {
    const pauses: number[] = [];
    const outcomes = ['Busy', 'Done'];
    await runConversion({
      alive: () => true, onUpdate: () => undefined, pause: async ms => void pauses.push(ms),
      step: async () => ({ outcome: outcomes.shift() as any, document: doc({ conversionRetryAt: new Date(Date.now() + 120_000).toISOString() }) }),
    });
    expect(pauses.length).toBe(1);
    expect(pauses[0]).toBeGreaterThan(115_000);
  });
  it('carries on after an error, and gives up after eight in a row', async () => {
    expect((await run([new Error('offline'), 'Progress', 'Done'])).calls).toBe(3);
    expect((await run([])).calls).toBe(8);
  });
  it('does nothing once the page is left', async () => expect((await run(['Progress'], () => false)).calls).toBe(0));

  it('puts every state in words', () => {
    expect([
      doc({ conversionStatus: 'NotRequested' }), doc({ conversionStatus: 'Pending' }), doc({ conversionStatus: 'Converting', pagesConverted: 1 }),
      doc({ conversionStatus: 'Failed' }), doc(), doc({ reviewStatus: 'Reviewed' }),
    ].map(statusLabel)).toEqual(['Not searchable yet', 'Waiting to convert', 'Converting · 1 of 4 pages', 'Failed', 'Draft', 'Reviewed']);
  });
});
