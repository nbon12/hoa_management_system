import { fireEvent, render, screen, waitFor, within } from '@testing-library/angular';
import { FileImportComponent, ImportCheck, MAX_ERRORS_SHOWN } from './file-import.component';

const GOOD: ImportCheck = {
  fileName: 'homes.csv', count: 3, columns: ['Address', 'Owner'], errors: [],
  preview: [{ row: 2, values: ['12 Lantern Way', 'Maya Ortiz'] }, { row: 3, values: ['14 Lantern Way', 'Theo Lindqvist'] }],
};
const BAD: ImportCheck = { ...GOOD, errors: [{ row: 17, column: 'Due day', value: '31', message: 'Due day must be 1 to 28.' }] };

async function setup(over: Record<string, unknown> = {}) {
  const view = await render(FileImportComponent, { inputs: { nounOne: 'home', noun: 'homes', templateHref: 'data:text/csv,Address', templateName: 'homes-template.csv', ...over } as never });
  const events: unknown[][] = [];
  const c = view.fixture.componentInstance;
  c.fileChosen.subscribe(f => events.push(['file', f.name]));
  c.saved.subscribe(() => events.push(['saved']));
  c.reset.subscribe(() => events.push(['reset']));
  return { view, events };
}
const csv = (name = 'homes.csv', content: BlobPart = 'Address\n12 Lantern Way') => new File([content], name);
const pick = (file: File) => fireEvent.change(screen.getByLabelText('CSV file'), { target: { files: [file] } });
/** Waits by throwing: Jasmine would record a failed `expect` on every poll. */
const focused = (is: () => boolean) => waitFor(() => { if (!is()) throw new Error(`focus is on ${document.activeElement?.tagName}`); });
const text = (el: Element) => el.textContent!.replace(/\s+/g, ' ').trim();

describe('FileImportComponent (037 US5)', () => {
  it('AS1: offers the template and a labelled file input that takes the focus', async () => {
    const { events } = await setup();
    const template = screen.getByRole('link', { name: 'Download the template (CSV)' });
    expect(template.getAttribute('download')).toBe('homes-template.csv');
    expect(template.getAttribute('href')).toBe('data:text/csv,Address');
    expect(screen.getByLabelText('CSV file').tabIndex).toBe(0);
    const input = screen.getByLabelText('CSV file');
    input.focus();
    expect(document.activeElement).toBe(input);
    pick(csv());
    expect(events).toEqual([['file', 'homes.csv']]);
  });

  it('AS1: takes a dropped file', async () => {
    const { view, events } = await setup();
    const box = view.container.querySelector('.file-import__pick')!;
    const data = new DataTransfer();
    data.items.add(csv());
    box.dispatchEvent(new DragEvent('dragover', { cancelable: true }));
    view.detectChanges();
    expect(box.classList).toContain('file-import__pick--over');
    box.dispatchEvent(new DragEvent('drop', { dataTransfer: data, cancelable: true }));
    view.detectChanges();
    expect(box.classList).not.toContain('file-import__pick--over');
    expect(events).toEqual([['file', 'homes.csv']]);
  });

  const TOO_BIG = new Uint8Array(1024 * 1024 + 1);
  for (const [why, file, message] of [
    ['the wrong type', csv('homes.xlsx'), "homes.xlsx isn't a CSV file. In your spreadsheet, save it as CSV and choose that file."],
    ['empty', csv('homes.csv', ''), 'homes.csv is empty.'],
    ['too large', csv('homes.csv', TOO_BIG), 'homes.csv is larger than 1 MB. Split it into smaller files.'],
  ] as const) {
    it(`AS2: a file that is ${why} isn't sent, and says which rule it breaks`, async () => {
      const { events } = await setup({ maxMegabytes: 1 });
      pick(file);
      expect(screen.getByRole('alert').textContent).toBe(message);
      expect(screen.getByLabelText('CSV file').getAttribute('aria-invalid')).toBe('true');
      expect(events).toEqual([]);
    });
  }

  it('AS3: shows how many rows and a preview, and saves only when asked', async () => {
    const { events } = await setup({ step: 'review', check: GOOD });
    expect(screen.getByRole('status').textContent).toBe('3 homes are ready to add. Nothing is saved yet.');
    const rows = within(screen.getByRole('region', { name: 'Preview of the file' })).getAllByRole('row').slice(1);
    expect(rows.map(r => within(r).getByRole('rowheader').textContent)).toEqual(['Row 2', 'Row 3']);
    expect(text(rows[0])).toContain('12 Lantern Way');
    expect(screen.getAllByRole('columnheader').map(text)).toEqual(['Row', 'Address', 'Owner']);
    expect(rows.map(r => within(r).getAllByRole('cell').map(c => text(c.lastElementChild!)))).toEqual([['12 Lantern Way', 'Maya Ortiz'], ['14 Lantern Way', 'Theo Lindqvist']]);
    expect(screen.getByText('And 1 more.')).toBeTruthy();
    expect(events).toEqual([]);
    fireEvent.click(screen.getByRole('button', { name: 'Add 3 homes' }));
    expect(events).toEqual([['saved']]);
  });

  it('AS4: one bad row: nothing saved, the cell and problem listed, and no way to save', async () => {
    const { events } = await setup({ step: 'review', check: BAD });
    expect(screen.getByRole('alert').textContent).toBe('Nothing was saved. Fix 1 problem in your file, then choose it again.');
    const row = screen.getAllByRole('row')[1];
    expect(within(row).getByRole('rowheader').textContent).toBe('Row 17');
    expect(within(row).getAllByRole('cell').map(c => text(c.lastElementChild!))).toEqual(['Due day', '31', 'Due day must be 1 to 28.']);
    expect(screen.getAllByRole('button').map(b => b.textContent)).toEqual(['Choose another file']);
    fireEvent.click(screen.getByRole('button', { name: 'Choose another file' }));
    expect(events).toEqual([['reset']]);
  });

  it('takes one file with a bad row, and then the corrected one, from choosing to saving', async () => {
    const { view, events } = await setup();
    const go = (inputs: Record<string, unknown>) => view.rerender({ inputs: inputs as never, partialUpdate: true });
    pick(csv());
    await go({ step: 'checking' });
    await go({ step: 'review', check: BAD });
    expect(screen.queryByRole('button', { name: /^Add/ })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Choose another file' }));
    await go({ step: 'choose', check: null });
    pick(csv());
    await go({ step: 'checking' });
    await go({ step: 'review', check: GOOD });
    fireEvent.click(screen.getByRole('button', { name: 'Add 3 homes' }));
    expect(events).toEqual([['file', 'homes.csv'], ['reset'], ['file', 'homes.csv'], ['saved']]);
  });

  it('lists the first 50 problems and counts the rest', async () => {
    const errors = Array.from({ length: MAX_ERRORS_SHOWN + 7 }, (_, i) => ({ row: i + 2, column: 'Owner', value: '', message: 'Enter an owner.' }));
    await setup({ step: 'review', check: { ...GOOD, errors } });
    expect(screen.getAllByRole('row').length).toBe(1 + MAX_ERRORS_SHOWN);
    expect(screen.getByText('And 7 more.')).toBeTruthy();
    expect(screen.getAllByText('(empty)').length).toBe(MAX_ERRORS_SHOWN);
  });

  it('AS5: while checking, says so and takes no file', async () => {
    const { view, events } = await setup();
    pick(csv());
    await view.rerender({ inputs: { step: 'checking' } as never, partialUpdate: true });
    expect(screen.getByRole('status').textContent).toBe('Checking homes.csv…');
    expect(screen.queryByLabelText('CSV file')).toBeNull();
    const data = new DataTransfer();
    data.items.add(csv('other.csv'));
    view.container.querySelector('.file-import__pick')!.dispatchEvent(new DragEvent('drop', { dataTransfer: data }));
    expect(events).toEqual([['file', 'homes.csv']]);
  });

  it('AS5: while saving, says so and can\'t save again or change the file', async () => {
    const { events } = await setup({ step: 'saving', check: GOOD });
    fireEvent.click(screen.getByRole('button', { name: 'Adding…' }));
    expect((screen.getByRole('button', { name: 'Choose another file' }) as HTMLButtonElement).disabled).toBeTrue();
    expect(events).toEqual([]);
  });

  it('moves the focus to the result, and back to the file input', async () => {
    const { view } = await setup({ step: 'checking' });
    await view.rerender({ inputs: { step: 'review', check: GOOD } as never, partialUpdate: true });
    await focused(() => document.activeElement?.textContent === 'homes.csv');
    expect(document.activeElement?.textContent).toBe('homes.csv');
    await view.rerender({ inputs: { step: 'choose', check: null } as never, partialUpdate: true });
    await focused(() => document.activeElement === screen.getByLabelText('CSV file'));
    expect(document.activeElement).toBe(screen.getByLabelText('CSV file'));
  });

  it('moves the focus to the result when saving finds rows to fix', async () => {
    const { view } = await setup({ step: 'saving', check: GOOD });
    await view.rerender({ inputs: { step: 'review', check: BAD } as never, partialUpdate: true });
    await focused(() => document.activeElement?.textContent === 'homes.csv');
    expect(document.activeElement?.textContent).toBe('homes.csv');
  });

  it('AS2: forgets a refused file, so the same name can be chosen again once it is fixed', async () => {
    const { events } = await setup();
    const input = screen.getByLabelText('CSV file') as HTMLInputElement;
    const data = new DataTransfer();
    data.items.add(csv('homes.csv', ''));
    input.files = data.files;
    input.dispatchEvent(new Event('change'));
    expect(input.files!.length).toBe(0);
    pick(csv());
    expect(events).toEqual([['file', 'homes.csv']]);
  });

  it('shows why the server refused, and uses the singular for one row', async () => {
    await setup({ step: 'review', check: { ...GOOD, count: 1, preview: GOOD.preview.slice(0, 1) }, refusal: 'Homes changed since the check. Choose the file again.' });
    expect(screen.getByText('1 home is ready to add. Nothing is saved yet.')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Add 1 home' })).toBeTruthy();
    expect(screen.getByRole('alert').textContent).toContain('Homes changed since the check.');
  });
});
