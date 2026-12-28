import { fireEvent, render, screen, within } from '@testing-library/angular';
import { until } from '../board/architectural/arc-testing';
import { LibraryService } from '../../core/services/library.service';
import { DraftResult, ResponsibilityService } from '../../core/services/responsibility.service';
import { ToastService } from '../../core/services/toast.service';
import { TestBed } from '@angular/core/testing';
import { libraryProviders, refused } from '../library/library-testing';
import { ResponsibilitiesPageComponent } from './responsibilities-page.component';
import { rowOf, rowsOf } from './responsibility-testing';

describe('ResponsibilitiesPageComponent (036 US1)', () => {
  let service: jasmine.SpyObj<ResponsibilityService>;
  let library: jasmine.SpyObj<LibraryService>;

  beforeEach(() => {
    service = jasmine.createSpyObj<ResponsibilityService>('ResponsibilityService', ['list', 'save', 'decide', 'draft', 'documents']);
    service.list.and.resolveTo(rowsOf([rowOf()]));
    service.documents.and.resolveTo([{ id: 'd1', number: 12, title: 'Covenants', association: null }, { id: 'd9', number: 2, title: 'Master Covenants', association: 'Maple Master' }]);
    library = jasmine.createSpyObj<LibraryService>('LibraryService', ['references', 'link']);
    library.references.and.resolveTo([{ id: 'd1', number: 12, title: 'Covenants' }, { id: 'd2', number: 13, title: 'Bylaws' }]);
  });

  const open = async () => {
    const { fixture } = await render(ResponsibilitiesPageComponent, { providers: [...libraryProviders(library), { provide: ResponsibilityService, useValue: service }] });
    const toast = spyOn(TestBed.inject(ToastService), 'show');
    return { toast, fixture };
  };
  const button = (name: string | RegExp) => screen.getByRole('button', { name }) as HTMLButtonElement;
  const field = (name: string) => screen.getByLabelText(name) as HTMLInputElement;
  const type = (name: string, value: string) => fireEvent.input(field(name), { target: { value } });
  const pick = (name: string, value: string) => fireEvent.change(field(name), { target: { value } });

  // US1-S1
  it('shows a proposed row with its parties, its pages and who proposed it', async () => {
    await open();
    const row = (await screen.findByRole('heading', { name: 'Roofs and siding' })).closest('article')!;
    expect(row.textContent).toContain('Also: shingles');
    expect(within(row).getByText('Maintains').parentElement!.textContent).toContain('Maple Court');
    expect(within(row).getByText('Insures').parentElement!.textContent).toContain('Not stated');
    expect(within(row).getByRole('button', { name: 'Open Covenants, page 2' }).textContent).toContain('D12 p.2 §3.1');
    expect(row.textContent).toContain('repairs the roofs');
    expect(within(row).getByText('Drafted by AI')).toBeTruthy();
    expect(button('To check · 1').getAttribute('aria-pressed')).toBe('true');
    expect(service.list).toHaveBeenCalledWith('c1', { status: 'Proposed', limit: 25, offset: 0 });
  });

  // US1-S3, S4
  it('accepts and rejects with the version it showed, then refreshes', async () => {
    const { toast } = await open();
    service.decide.and.resolveTo(rowOf({ status: 'Accepted' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Accept: Roofs and siding' }));
    await until(() => toast.calls.count() === 1);
    expect(service.decide).toHaveBeenCalledWith('c1', jasmine.objectContaining({ id: 'r1', version: 3 }), true);
    expect(toast).toHaveBeenCalledWith('“Roofs and siding” is in use.');
    await until(() => document.activeElement === screen.getByRole('heading', { level: 1 }));
    expect(service.list).toHaveBeenCalledTimes(2);

    fireEvent.click(button('Reject: Roofs and siding'));
    await until(() => toast.calls.count() === 2);
    expect(service.decide.calls.mostRecent().args[2]).toBeFalse();
  });

  // US1-S5
  it('lets someone who is not on the board prepare rows but not decide', async () => {
    service.list.and.resolveTo(rowsOf([rowOf()], { canDecide: false }));
    await open();
    expect(await screen.findByText('You can prepare these rows. A board member accepts them.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Accept/ })).toBeNull();
    expect(button('Edit: Roofs and siding')).toBeTruthy();

    service.list.and.resolveTo(rowsOf([rowOf({ status: 'Accepted', confidence: 'Confirmed' })], { canDecide: false }));
    fireEvent.click(button(/In use/));
    await until(() => !screen.queryByRole('button', { name: /Edit/ }));
    expect(screen.getByText('Checked')).toBeTruthy();
    expect(service.list.calls.mostRecent().args[1].status).toBe('Accepted');
  });

  // US1-S6, S7: the server's words, and the row as it is now.
  it('says why a decision was refused and shows the row again', async () => {
    const { toast } = await open();
    service.decide.and.rejectWith(refused(409, { code: 'ROW_CHANGED', message: 'Someone else changed this row. Look at it again.' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Accept: Roofs and siding' }));
    await until(() => service.list.calls.count() === 2);
    expect(toast).toHaveBeenCalledWith('Someone else changed this row. Look at it again.');
  });

  it('changes a row, keeping what was not touched', async () => {
    await open();
    service.save.and.resolveTo(rowOf());
    fireEvent.click(await screen.findByRole('button', { name: 'Edit: Roofs and siding' }));
    await until(() => field('Document').querySelectorAll('option').length === 3);
    await until(() => field('Document').value === 'd1' && field('Who maintains it').value === 'Community:c1');
    pick('Who insures it', 'Community');
    type('Notes', 'Damage by an owner is theirs.');
    fireEvent.click(button('Save'));

    await until(() => service.save.calls.count() === 1);
    const [community, input, existing] = service.save.calls.mostRecent().args;
    expect(community).toBe('c1');
    expect(existing!.version).toBe(3);
    expect(input).toEqual({
      item: 'Roofs and siding', aliases: ['shingles'], maintains: { party: 'Community', communityId: 'c1' }, pays: { party: 'Owner', communityId: null },
      insures: { party: 'Community', communityId: null }, confidence: 'Documented', notes: 'Damage by an owner is theirs.', visibility: 'Owner',
      sources: [{ documentId: 'd1', pageNumber: 2, section: '3.1' }],
    });
    await until(() => !screen.queryByRole('dialog'));
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  // US1-S7: after "someone else changed this row", closing the dialog shows the row as it is now.
  it('reads the list again when a change is given up', async () => {
    await open();
    fireEvent.click(await screen.findByRole('button', { name: 'Edit: Roofs and siding' }));
    await screen.findByRole('dialog');
    service.save.and.rejectWith(refused(409, { code: 'ROW_CHANGED', message: 'Someone else changed this row. Look at it again.' }));
    fireEvent.click(button('Save'));
    await screen.findByText('Someone else changed this row. Look at it again.');
    service.list.and.resolveTo(rowsOf([rowOf({ item: 'Roofs only', version: 4 })]));
    fireEvent.click(button('Cancel'));
    expect(await screen.findByRole('heading', { name: 'Roofs only' })).toBeTruthy();
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  // US1-S12
  it("offers the master association's documents as sources, and says whose they are", async () => {
    await open();
    await screen.findByRole('heading', { name: 'Roofs and siding' });
    fireEvent.click(button('Add a row'));
    await until(() => field('Document').querySelectorAll('option').length === 3);
    expect([...field('Document').querySelectorAll('option')].map(o => o.textContent!.trim())).toEqual(['Choose one', 'D2 · Master Covenants (Maple Master)', 'D12 · Covenants']);
    expect(service.documents).toHaveBeenCalledWith('c1');
  });

  // US1-S9
  it('adds a row, and points out what is missing before sending it', async () => {
    const { toast } = await open();
    await screen.findByRole('heading', { name: 'Roofs and siding' });
    fireEvent.click(button('Add a row'));
    expect(field('How sure is it?').textContent).not.toContain('Checked');
    fireEvent.click(button('Save'));
    expect((await screen.findByText('Say what this row is about.')).getAttribute('role')).toBe('alert');
    type('What it is', 'Pool');
    type('Page', '3');
    fireEvent.click(button('Save'));
    await screen.findByText('Choose a document and a page for each source, or remove it.');
    expect(service.save).not.toHaveBeenCalled();

    fireEvent.click(button('Remove source 1'));
    service.save.and.rejectWith(refused(422, { code: 'VALIDATION_FAILED', errors: [{ field: 'item', message: 'There is already a row with this name.' }] }));
    fireEvent.click(button('Save'));
    await screen.findByText('There is already a row with this name.');
    service.save.and.resolveTo(rowOf({ id: 'r9', item: 'Pool' }));
    fireEvent.click(button('Save'));
    await until(() => toast.calls.count() === 1);
    expect(service.save.calls.mostRecent().args[1]).toEqual(jasmine.objectContaining({ item: 'Pool', sources: [], visibility: 'Board' }));
    expect(service.save.calls.mostRecent().args[2]).toBeNull();
  });

  // US1-S1, S8
  it('drafts rows from the chosen document and says what was found', async () => {
    const { toast } = await open();
    await screen.findByRole('heading', { name: 'Roofs and siding' });
    fireEvent.click(button('Draft from a document'));
    await until(() => field('Document').querySelectorAll('option').length === 3);
    expect(button('Draft rows').disabled).toBeTrue();
    pick('Document', 'd2');
    await until(() => !button('Draft rows').disabled);
    service.draft.and.rejectWith(refused(409, { code: 'DRAFTED_RECENTLY', message: 'Rows were just drafted from this document. Try again in ten minutes.' }));
    fireEvent.click(button('Draft rows'));
    await screen.findByText('Rows were just drafted from this document. Try again in ten minutes.');

    let finish!: (r: DraftResult) => void;
    service.draft.and.returnValue(new Promise(resolve => { finish = resolve; }));
    fireEvent.click(button('Draft rows'));
    await screen.findByText('Reading the document. This can take up to 90 seconds.');
    finish({ added: 4, alreadyListed: 1, pagesRead: 6, pagesLeft: 2, differing: [] });
    await until(() => toast.calls.count() === 1);
    expect(service.draft).toHaveBeenCalledWith('c1', 'd2');
    expect(toast).toHaveBeenCalledWith("4 rows to check. 1 already on the list. 2 of the document's pages weren't read.");
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(screen.queryByText('Look at these rows again')).toBeNull();
  });

  it('keeps an association that the row names, after the community has left it', async () => {
    const row = rowOf({ maintains: { party: 'Community', communityId: 'c7', label: 'Former Master' } });
    service.list.and.resolveTo(rowsOf([row]));
    service.save.and.resolveTo(row);
    await open();
    fireEvent.click(await screen.findByRole('button', { name: 'Edit: Roofs and siding' }));
    await until(() => field('Who maintains it').value === 'Community:c7');
    expect((field('Who maintains it') as unknown as HTMLSelectElement).selectedOptions[0].textContent).toBe('Former Master');
  });

  it('names the rows that a document contradicts or adds to, until they are dealt with', async () => {
    const { toast, fixture } = await open();
    await screen.findByRole('heading', { name: 'Roofs and siding' });
    await fixture.componentInstance.onDrafted({ added: 0, alreadyListed: 3, pagesRead: 2, pagesLeft: 0, differing: [{ item: 'Fences', pages: [4] }, { item: 'Pool', pages: [2, 7] }] });
    const notice = await screen.findByRole('group', { name: 'Look at these rows again' });
    expect([...notice.querySelectorAll('li')].map(li => li.textContent!.trim())).toEqual(['Fences: page 4', 'Pool: pages 2, 7']);
    expect(toast).toHaveBeenCalledWith('No new rows found. 3 already on the list. 2 of those need another look.');
    fireEvent.click(button('Done'));
    await until(() => !screen.queryByText('Look at these rows again'));
  });

  it('offers no drafting without the AI, and a way to start', async () => {
    service.list.and.resolveTo(rowsOf([], { draftingAvailable: false }));
    await open();
    expect(await screen.findByText(/Add a row for the things people ask about most/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Draft from a document' })).toBeNull();
  });

  it('opens the page a row cites, and says so when it cannot', async () => {
    const { toast } = await open();
    const tab = { opener: {}, location: { href: '' }, close: jasmine.createSpy('close') };
    spyOn(window, 'open').and.returnValue(tab as unknown as Window);
    library.link.and.resolveTo('https://files.test/d1#page=2');
    fireEvent.click(await screen.findByRole('button', { name: 'Open Covenants, page 2' }));
    await until(() => tab.location.href !== '');
    expect(library.link).toHaveBeenCalledWith('d1', 2);
    library.link.and.rejectWith(refused(404));
    fireEvent.click(button('Open Covenants, page 2'));
    await until(() => toast.calls.count() === 1);
    expect(tab.close).toHaveBeenCalled();
  });

  it('can be tried again when the list does not load', async () => {
    service.list.and.rejectWith(refused(500));
    await open();
    await screen.findByText("Couldn't load the list.");
    service.list.and.resolveTo(rowsOf([rowOf()]));
    fireEvent.click(button('Try again'));
    expect(await screen.findByRole('heading', { name: 'Roofs and siding' })).toBeTruthy();
  });
});
