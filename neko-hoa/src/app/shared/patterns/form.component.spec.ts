import { fireEvent, render, screen, waitFor } from '@testing-library/angular';
import { EditFormComponent, FieldControlDirective, FormError, FormFieldComponent } from './form.component';

const TEMPLATE = `
  <app-edit-form submitLabel="Add home" [errors]="errors" [refusal]="refusal" [saving]="saving" (submitted)="submitted()" (cancelled)="cancelled()">
    <app-form-field name="street" label="Street address" help="As the post office writes it."><input class="field" appFieldControl /></app-form-field>
    <app-form-field name="unit" label="Unit" [optional]="true"><input class="field" appFieldControl /></app-form-field>
  </app-edit-form>`;

async function setup(over: Record<string, unknown> = {}) {
  const submitted = jasmine.createSpy('submitted');
  const cancelled = jasmine.createSpy('cancelled');
  const componentProperties = { errors: [] as FormError[], refusal: '', saving: false, submitted, cancelled, ...over };
  const view = await render(TEMPLATE, { imports: [EditFormComponent, FormFieldComponent, FieldControlDirective], componentProperties });
  return { submitted, cancelled, set: (p: Record<string, unknown>) => view.rerender({ componentProperties: p, partialUpdate: true } as never) };
}
/** Waits by throwing: Jasmine would record a failed `expect` on every poll. */
const focused = (is: () => boolean) => waitFor(() => { if (!is()) throw new Error(`focus is on ${document.activeElement?.tagName}`); });
const describedBy = (el: HTMLElement) => (el.getAttribute('aria-describedby') ?? '').split(' ').filter(Boolean).map(id => document.getElementById(id)?.textContent?.trim());

describe('EditFormComponent and FormFieldComponent (037 US3)', () => {
  it('AS1: ties the label and help to the control, and marks optional fields', async () => {
    await setup();
    const street = screen.getByLabelText('Street address');
    expect(describedBy(street)).toEqual(['As the post office writes it.']);
    expect(street.getAttribute('aria-required')).toBe('true');
    const unit = screen.getByLabelText('Unit (optional)');
    expect(unit.hasAttribute('aria-required')).toBeFalse();
    expect(unit.hasAttribute('aria-invalid')).toBeFalse();
  });

  it('AS2: lists the errors, focuses the summary, and links each one to its field', async () => {
    const { set } = await setup();
    await set({ errors: [{ field: 'street', message: 'Enter the street address.' }, { field: 'unit', message: 'Too long.' }] });
    const summary = screen.getByRole('alert');
    expect(summary.textContent).toContain('Fix 2 problems to continue');
    await focused(() => document.activeElement === summary);
    expect(document.activeElement).toBe(summary);
    const street = screen.getByLabelText('Street address');
    expect(street.getAttribute('aria-invalid')).toBe('true');
    expect(describedBy(street)).toEqual(['As the post office writes it.', 'Enter the street address.']);
    fireEvent.click(screen.getByRole('link', { name: 'Enter the street address.' }));
    expect(document.activeElement).toBe(street);
  });

  it('AS3: sends once while it is saving, and says so', async () => {
    const { submitted, set } = await setup();
    fireEvent.click(screen.getByRole('button', { name: 'Add home' }));
    await set({ saving: true });
    fireEvent.click(screen.getByRole('button', { name: 'Saving…' }));
    expect(submitted).toHaveBeenCalledTimes(1);
  });

  it('AS4: shows a refusal as an alert and keeps what was typed', async () => {
    const { set } = await setup();
    const street = screen.getByLabelText('Street address') as HTMLInputElement;
    fireEvent.input(street, { target: { value: '18 Lantern Way' } });
    await set({ refusal: '18 Lantern Way is already a home.' });
    expect(screen.getByRole('alert').textContent).toBe('18 Lantern Way is already a home.');
    expect((screen.getByLabelText('Street address') as HTMLInputElement).value).toBe('18 Lantern Way');
  });

  it('cancels', async () => {
    const { cancelled, submitted } = await setup();
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(cancelled).toHaveBeenCalledTimes(1);
    expect(submitted).not.toHaveBeenCalled();
  });

  it('a field works on its own, with its own error', async () => {
    await render('<app-form-field name="a" label="Amount" error="Enter an amount."><input appFieldControl /></app-form-field>', { imports: [FormFieldComponent, FieldControlDirective] });
    expect(describedBy(screen.getByLabelText('Amount'))).toEqual(['Enter an amount.']);
  });
});
