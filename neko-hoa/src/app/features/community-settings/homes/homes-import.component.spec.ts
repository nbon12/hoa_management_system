import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { fireEvent, render, screen, within } from '@testing-library/angular';
import { AuthService } from '../../../core/services/auth.service';
import { HomesService } from '../../../core/services/homes.service';
import { ToastService } from '../../../core/services/toast.service';
import { JORDAN, authServiceStub, refused } from '../../../../storybook/company-fixtures';
import { CHECKED, WITH_ERRORS, homesRoute } from '../../../../storybook/homes-fixtures';
import { HomesImportComponent } from './homes-import.component';

describe('HomesImportComponent (038 US2)', () => {
  let svc: jasmine.SpyObj<HomesService>;
  let navigate: jasmine.Spy;
  const FILE = new File(['Address\n'], 'homes.csv', { type: 'text/csv' });

  async function open(mode: 'company' | 'board' = 'company') {
    svc = jasmine.createSpyObj<HomesService>('HomesService', ['checkFile', 'importFile']);
    svc.checkFile.and.resolveTo(CHECKED);
    svc.importFile.and.resolveTo({ added: 142 });
    const r = await render(HomesImportComponent, {
      providers: [provideRouter([]), homesRoute({}, mode), { provide: HomesService, useValue: svc }, { provide: AuthService, useValue: authServiceStub(JORDAN) }],
      configureTestBed: bed => { navigate = spyOn(bed.inject(Router), 'navigate').and.resolveTo(true); },
    });
    return r;
  }
  type Rendered = Awaited<ReturnType<typeof open>>;
  async function settle(r: Rendered) {
    await r.fixture.whenStable();
    r.fixture.detectChanges();
    await new Promise(done => setTimeout(done));
  }
  async function choose(r: Rendered) {
    fireEvent.change(screen.getByLabelText('CSV file'), { target: { files: [FILE] } });
    await settle(r);
  }
  const press = async (r: Rendered, name: string) => { fireEvent.click(screen.getByRole('button', { name })); await settle(r); };
  afterEach(() => TestBed.inject(ToastService).clear());

  it('US2-AS1: offers the template that the server reads', async () => {
    await open();
    expect(screen.getByRole('link', { name: 'Download the template (CSV)' }).getAttribute('href')).toBe('assets/homes-template.csv');
  });

  it('US2-AS2: shows what would be added, saves the same file when asked, and goes to the list', async () => {
    const r = await open();
    await choose(r);

    expect(svc.checkFile).toHaveBeenCalledOnceWith('c-sh', FILE);
    expect(svc.importFile).not.toHaveBeenCalled();
    expect(screen.getByText('142 homes are ready to add. Nothing is saved yet.')).toBeTruthy();
    expect(within(screen.getByRole('region', { name: 'Preview of the file' })).getByText('Samuel Okafor')).toBeTruthy();

    await press(r, 'Add 142 homes');

    expect(svc.importFile).toHaveBeenCalledOnceWith('c-sh', FILE);
    expect(TestBed.inject(ToastService).toasts().map(t => t.message)).toEqual(['142 homes were added. Next, invite the owners.']);
    expect(navigate).toHaveBeenCalledWith(['/app/company/communities', 'c-sh', 'settings', 'homes']);
  });

  it('doesn\'t pull the person back if they left while it was saving', async () => {
    const r = await open();
    await choose(r);
    let done!: (x: { added: number }) => void;
    svc.importFile.and.returnValue(new Promise(resolve => { done = resolve; }));
    fireEvent.click(screen.getByRole('button', { name: 'Add 142 homes' }));
    r.fixture.destroy();
    done({ added: 142 });
    await new Promise(next => setTimeout(next));
    expect(navigate).not.toHaveBeenCalled();
  });

  it('says "1 home" for one', async () => {
    const r = await open();
    svc.importFile.and.resolveTo({ added: 1 });
    await choose(r);
    await press(r, 'Add 142 homes');
    expect(TestBed.inject(ToastService).toasts()[0].message).toBe('1 home was added. Next, invite the owners.');
  });

  it('US2-AS3: lists the rows to fix, with no way to save', async () => {
    const r = await open();
    svc.checkFile.and.resolveTo(WITH_ERRORS);
    await choose(r);

    const row = within(screen.getByRole('region', { name: 'Problems in the file' })).getByRole('rowheader', { name: 'Row 17' }).closest('tr')!;
    for (const text of ['Due day', '31', 'Due day must be 1 to 28.']) expect(within(row).getAllByText(text).length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: /^Add/ })).toBeNull();

    svc.checkFile.and.resolveTo(CHECKED);
    await press(r, 'Choose another file');
    await choose(r);
    expect(screen.getByRole('button', { name: 'Add 142 homes' })).toBeTruthy();
  });

  it('US2-AS8: a save refused for a row shows that row', async () => {
    const r = await open();
    await choose(r);
    svc.importFile.and.rejectWith({ error: { code: 'IMPORT_HAS_ERRORS', message: 'Nothing was saved.', check: WITH_ERRORS } });

    await press(r, 'Add 142 homes');

    expect(screen.getByText('This address is also in row 2.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /^Add/ })).toBeNull();
    expect(navigate).not.toHaveBeenCalled();
  });

  it('US2-AS6: shows why the server refused the file, and lets another be chosen', async () => {
    const r = await open();
    svc.checkFile.and.rejectWith({ error: { code: 'VALIDATION_ERROR', message: 'The file has no homes.' } });
    await choose(r);
    expect(screen.getByRole('alert').textContent).toContain('The file has no homes.');
    expect(screen.getByLabelText('CSV file')).toBeTruthy();
  });

  for (const [what, err, text] of [
    ['too many requests', refused(429, 'RATE_LIMITED'), 'Too many requests'],
    ['a lost connection', new Error('offline'), "Couldn't add the homes. Check your connection and try again."],
  ] as const) {
    it(`after ${what} while saving, the same file can be saved again`, async () => {
      const r = await open();
      await choose(r);
      svc.importFile.and.rejectWith(err);
      await press(r, 'Add 142 homes');
      expect(screen.getByRole('alert').textContent).toContain(text);
      svc.importFile.and.resolveTo({ added: 142 });
      await press(r, 'Add 142 homes');
      expect(navigate).toHaveBeenCalled();
    });
  }

  it('US2-AS9: says so when the person may not import', async () => {
    const r = await open();
    svc.checkFile.and.rejectWith(refused(403, 'FORBIDDEN'));
    await choose(r);
    expect(screen.getByText("You don't have access to this.")).toBeTruthy();
  });

  it('in board mode with no community chosen, asks for one and sends nothing', async () => {
    const r = await open('board');
    expect(navigate).toHaveBeenCalledWith(['/app/board/communities']);
    await r.fixture.componentInstance.checkFile(FILE);
    await r.fixture.componentInstance.save();
    expect(svc.checkFile).not.toHaveBeenCalled();
    expect(svc.importFile).not.toHaveBeenCalled();
  });
});
