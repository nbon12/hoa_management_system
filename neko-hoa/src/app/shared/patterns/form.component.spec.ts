import { ChangeDetectionStrategy, Component } from '@angular/core';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/angular';
import { ChoiceGroupComponent, EditFormComponent, FieldControlDirective, FormError, FormFieldComponent } from './form.component';

const TEMPLATE = `
  <app-edit-form submitLabel="Add home" [errors]="errors" [refusal]="refusal" [saving]="saving" (submitted)="submitted()" (cancelled)="cancelled()">
    <app-form-field name="street" label="Street address" help="As the post office writes it."><input class="field" appFieldControl /></app-form-field>
    <app-form-field name="unit" label="Unit" [optional]="true"><input class="field" appFieldControl /></app-form-field>
    <button form-actions type="button">Save as draft</button>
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

const save = () => fireEvent.click(screen.getByRole('button', { name: 'Add home' }));

@Component({
  selector: 'app-push-fields', standalone: true, imports: [FormFieldComponent, FieldControlDirective], changeDetection: ChangeDetectionStrategy.OnPush,
  template: '<app-form-field name="city" label="City"><input appFieldControl /></app-form-field>',
})
class PushFieldsComponent {}

describe('EditFormComponent and FormFieldComponent (037 US3)', () => {
  it('AS1: ties the label and help to the control, and marks optional fields', async () => {
    await setup();
    const street = screen.getByLabelText('Street address');
    expect(describedBy(street)).toEqual(['As the post office writes it.']);
    expect(screen.getByText('Street address').checkVisibility()).toBeTrue();
    expect(street.getAttribute('aria-required')).toBe('true');
    const unit = screen.getByLabelText('Unit (optional)');
    expect(unit.hasAttribute('aria-required')).toBeFalse();
    expect(unit.hasAttribute('aria-invalid')).toBeFalse();
  });

  it('AS2: lists the errors, focuses the summary, and links each one to its field', async () => {
    const { set } = await setup();
    save();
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
    const unit = screen.getByLabelText('Unit (optional)');
    expect(unit.getAttribute('aria-invalid')).toBe('true');
    expect(describedBy(unit)).toEqual(['Too long.']);
    expect(within(summary).getAllByRole('link').map(a => a.textContent)).toEqual(['Enter the street address.', 'Too long.']);
    fireEvent.click(within(summary).getByRole('link', { name: 'Too long.' }));
    expect(document.activeElement).toBe(unit);
  });

  it('AS3: sends once while it is saving, and says so', async () => {
    const { submitted, set } = await setup();
    fireEvent.click(screen.getByRole('button', { name: 'Add home' }));
    await set({ saving: true });
    fireEvent.click(screen.getByRole('button', { name: 'Saving…' }));
    expect(submitted).toHaveBeenCalledTimes(1);
    // Neither can the other buttons send or leave meanwhile.
    for (const name of ['Save as draft', 'Cancel']) expect(screen.getByRole('button', { name }).matches(':disabled')).toBeTrue();
  });

  it('AS4: shows a refusal as an alert and keeps what was typed', async () => {
    const { set } = await setup();
    const street = screen.getByLabelText('Street address') as HTMLInputElement;
    fireEvent.input(street, { target: { value: '18 Lantern Way' } });
    save();
    await set({ saving: true });
    await set({ saving: false, refusal: '18 Lantern Way is already a home.' });
    const refusal = screen.getByRole('alert');
    expect(refusal.textContent).toBe('18 Lantern Way is already a home.');
    expect(screen.getByRole('button', { name: 'Add home' }).closest('form')!.firstElementChild).toBe(refusal);
    await focused(() => document.activeElement === refusal);
    expect(document.activeElement).toBe(refusal);
    expect((screen.getByLabelText('Street address') as HTMLInputElement).value).toBe('18 Lantern Way');
  });

  it('AS2: the same errors on a second save take the focus again, and an edit takes it from nobody', async () => {
    const errors = [{ field: 'street', message: 'Enter the street address.' }, { field: 'unit', message: 'Too long.' }];
    const { set } = await setup({ errors });
    const summary = screen.getByRole('alert');
    save();
    await focused(() => document.activeElement === summary);
    const unit = screen.getByLabelText('Unit (optional)');
    unit.focus();
    await set({ errors: errors.slice(0, 1) });
    await new Promise(resolve => setTimeout(resolve, 20));
    expect(document.activeElement).toBe(unit);
  });

  it('AS2: an error on a group of choices names the group and links to it', async () => {
    await render(`<app-edit-form submitLabel="Publish" [errors]="errors"><app-choice-group name="when" label="When?" help="Until then, nobody sees it.">
      <label><input type="radio" name="w" /> Now</label><label><input type="radio" name="w" /> Later</label></app-choice-group></app-edit-form>`,
      { imports: [EditFormComponent, ChoiceGroupComponent], componentProperties: { errors: [{ field: 'when', message: 'Choose when.' }] } });
    const group = screen.getByRole('group', { name: 'When?' });
    expect(describedBy(group)).toEqual(['Until then, nobody sees it.', 'Choose when.']);
    expect(screen.getByRole('radio', { name: 'Later' })).toBeTruthy();
    fireEvent.click(screen.getByRole('link', { name: 'Choose when.' }));
    expect(document.activeElement).toBe(group);
  });

  it('AS2: a field inside an OnPush component shows its error', async () => {
    const view = await render('<app-edit-form submitLabel="Save" [errors]="errors"><app-push-fields /></app-edit-form>',
      { imports: [EditFormComponent, PushFieldsComponent], componentProperties: { errors: [] as FormError[] } });
    await view.rerender({ componentProperties: { errors: [{ field: 'city', message: 'Enter the city.' }] }, partialUpdate: true } as never);
    expect(screen.getByLabelText('City').getAttribute('aria-invalid')).toBe('true');
    expect(describedBy(screen.getByLabelText('City'))).toEqual(['Enter the city.']);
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
