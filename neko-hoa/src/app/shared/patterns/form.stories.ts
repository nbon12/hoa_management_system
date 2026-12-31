import type { Meta, StoryObj } from '@storybook/angular';
import { moduleMetadata } from '@storybook/angular';
import { EditFormComponent, FieldControlDirective, FormFieldComponent } from './form.component';

// 037 US3: a create or edit form.
const meta: Meta = {
  title: 'Patterns/Edit form',
  decorators: [moduleMetadata({ imports: [EditFormComponent, FormFieldComponent, FieldControlDirective] })],
  args: { errors: [], refusal: '', saving: false },
  render: args => ({
    props: args,
    template: `
      <app-edit-form submitLabel="Add home" [errors]="errors" [refusal]="refusal" [saving]="saving">
        <div class="edit-form__grid">
          <app-form-field name="street" label="Street address"><input class="field" appFieldControl autocomplete="off" /></app-form-field>
          <app-form-field name="unit" label="Unit" [optional]="true"><input class="field" appFieldControl /></app-form-field>
          <app-form-field name="email" label="Owner email" [wide]="true" [optional]="true" help="Used to invite the owner. They aren't emailed until you invite them."><input class="field" type="email" appFieldControl /></app-form-field>
          <app-form-field name="status" label="Status"><select class="field" appFieldControl><option>In use</option><option>Retired</option></select></app-form-field>
          <app-form-field name="notes" label="Notes" [wide]="true" [optional]="true"><textarea class="field" rows="3" appFieldControl></textarea></app-form-field>
        </div>
      </app-edit-form>`,
  }),
};
export default meta;
type Story = StoryObj;

export const Default: Story = {};
export const WithErrors: Story = { args: { errors: [{ field: 'street', message: 'Enter the street address.' }, { field: 'email', message: 'Enter a valid email address.' }] } };
export const Refused: Story = { args: { refusal: '18 Lantern Way is already a home in Willow Bend.' } };
export const Saving: Story = { args: { saving: true } };
