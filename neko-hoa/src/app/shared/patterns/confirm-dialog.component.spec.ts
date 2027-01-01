import { fireEvent, render, screen, waitFor, within } from '@testing-library/angular';
import { ConfirmDialogComponent } from './confirm-dialog.component';

async function setup(over: Record<string, unknown> = {}) {
  const view = await render(ConfirmDialogComponent, {
    inputs: {
      heading: 'Retire 16 Lantern Way?', confirmLabel: 'Retire home', happens: ['No more dues are charged to it.'], unchanged: ['Its ledger stays.'], ...over,
    } as never,
  });
  const confirmed = jasmine.createSpy('confirmed');
  const dismissed = jasmine.createSpy('dismissed');
  view.fixture.componentInstance.confirmed.subscribe(confirmed);
  view.fixture.componentInstance.dismissed.subscribe(dismissed);
  const esc = () => view.container.querySelector('dialog')!.dispatchEvent(new Event('cancel', { cancelable: true }));
  return { confirmed, dismissed, esc, view };
}

describe('ConfirmDialogComponent (037 US4)', () => {
  it('AS1: asks about the named thing, lists the effects, and repeats the verb', async () => {
    const { confirmed } = await setup();
    const dialog = screen.getByRole('dialog', { name: 'Retire 16 Lantern Way?' });
    expect(within(dialog).getAllByRole('heading', { level: 3 }).map(h => h.textContent)).toEqual(['What happens', "What doesn't change"]);
    expect(within(dialog).getAllByRole('listitem').map(l => l.textContent)).toEqual(['No more dues are charged to it.', 'Its ledger stays.']);
    fireEvent.click(screen.getByRole('button', { name: 'Retire home' }));
    expect(confirmed.calls.allArgs()).toEqual([['']]);
  });

  it('AS2: sends nothing without a reason, then sends the reason', async () => {
    const { confirmed } = await setup({ reasonLabel: 'Reason' });
    const confirm = screen.getByRole('button', { name: 'Retire home' });
    const reason = screen.getByLabelText('Reason') as HTMLTextAreaElement;
    fireEvent.input(reason, { target: { value: '   ' } });
    fireEvent.click(confirm);
    expect(confirmed).not.toHaveBeenCalled();
    expect(screen.getByText('Enter a reason.')).toBeTruthy();
    expect(reason.getAttribute('aria-invalid')).toBe('true');
    expect(document.activeElement).toBe(reason);
    fireEvent.input(reason, { target: { value: ' Sold to the association. ' } });
    expect(screen.queryByText('Enter a reason.')).toBeNull();
    fireEvent.click(confirm);
    expect(confirmed.calls.allArgs()).toEqual([['Sold to the association.']]);
  });

  it('AS3: while busy, neither confirming again nor Esc does anything', async () => {
    const { confirmed, dismissed, esc } = await setup({ busy: true });
    fireEvent.click(screen.getByRole('button', { name: 'Saving…' }));
    esc();
    expect(confirmed).not.toHaveBeenCalled();
    fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape' });
    expect(dismissed).not.toHaveBeenCalled();
    expect((screen.getByRole('button', { name: 'Cancel' }) as HTMLButtonElement).disabled).toBeTrue();
    expect(screen.getByRole('dialog')).toBeTruthy();
  });

  it('AS4: a refusal that can\'t be fixed here leaves only "Close"', async () => {
    const { dismissed, view } = await setup({ busy: true, reasonLabel: 'Reason' });
    await view.rerender({ inputs: { busy: false, refusal: 'This home was already retired.' } as never, partialUpdate: true });
    await waitFor(() => { if (document.activeElement !== screen.getByRole('alert')) throw new Error('the refusal has no focus'); });
    expect(screen.queryByLabelText('Reason')).toBeNull();
    expect(screen.getByRole('alert').textContent).toBe('This home was already retired.');
    expect(screen.getAllByRole('button').map(b => b.textContent)).toEqual(['Close']);
    fireEvent.click(screen.getByRole('button', { name: 'Close' }));
    expect(dismissed).toHaveBeenCalledTimes(1);
  });

  it('hides projected fields once only "Close" is left', async () => {
    const { rerender } = await render('<app-confirm-dialog heading="Add a charge?" confirmLabel="Add charge" [note]="note" [refusal]="refusal"><input aria-label="Amount" /></app-confirm-dialog>',
      { imports: [ConfirmDialogComponent], componentProperties: { refusal: '', note: ["Entries can't be edited."] } });
    expect(screen.getByLabelText('Amount')).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Good to know' })).toBeTruthy();
    await rerender({ componentProperties: { refusal: 'This home was retired.' }, partialUpdate: true } as never);
    expect(screen.queryByLabelText('Amount')).toBeNull();
  });

  it('opens again if the browser closes it by itself', async () => {
    const { view } = await setup({ busy: true });
    const dialog = view.container.querySelector('dialog')!;
    dialog.close();
    await waitFor(() => { if (!dialog.open) throw new Error('still closed'); });
    expect(dialog.open).toBeTrue();
  });

  it('a refusal that can be fixed here keeps the button', async () => {
    await setup({ refusal: 'Try again in a minute.', canRetry: true });
    expect(screen.getByRole('button', { name: 'Retire home' })).toBeTruthy();
  });

  it('Cancel and Esc dismiss it', async () => {
    const { dismissed, esc } = await setup();
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    esc();
    expect(dismissed).toHaveBeenCalledTimes(2);
  });
});
