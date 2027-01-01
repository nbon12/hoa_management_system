import type { Meta, StoryObj } from '@storybook/angular';
import { expect, userEvent, within } from 'storybook/test';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { LOOK_ONLY, ROSA, balancesRoute, balancesServiceStub, homeLedger } from '../../../../storybook/balances-fixtures';
import { HomeLedgerPageComponent } from './home-ledger-page.component';

// 039 US3, US4: a home's ledger and its dialogs. The design checks open every one.
const meta: Meta<HomeLedgerPageComponent> = { title: 'Screens/Home ledger', component: HomeLedgerPageComponent };
export default meta;
type Story = StoryObj<HomeLedgerPageComponent>;

const ledger = (answer: () => Promise<unknown> = () => Promise.resolve(homeLedger()), over: Parameters<typeof balancesServiceStub>[0] = {}): Story =>
  ({ decorators: [withServices({ user: ROSA, extra: [balancesRoute('h14'), balancesServiceStub({ ledger: answer, ...over })] })] });
const open = (...names: (string | RegExp)[]): Story['play'] => async ({ canvasElement }) => {
  for (const name of names) await userEvent.click(await within(canvasElement).findByRole('button', { name }));
  await expect(await within(canvasElement).findByRole('dialog')).toBeVisible();
};
const fails = (code: string, message: string, errors?: object[]) => () => Promise.reject({ error: { code, message, errors } });

export const Default: Story = ledger();
export const LookOnly: Story = ledger(() => Promise.resolve(LOOK_ONLY));
export const Retired: Story = ledger(() => Promise.resolve(homeLedger({ retired: true, nextDues: null })));
export const NothingYet: Story = ledger(() => Promise.resolve(homeLedger({ items: [], total: 0, balance: 0 })));
export const Loading: Story = ledger(() => new Promise(() => undefined));
export const CouldntLoad: Story = ledger(() => Promise.reject(new Error('offline')));
export const NotAllowed: Story = ledger(() => Promise.reject(refused(403, 'FORBIDDEN')));
export const AddACharge: Story = { ...Default, play: open('Add a charge') };
export const AddACredit: Story = { ...Default, play: open('Add a credit') };
export const RecordACheck: Story = { ...Default, play: open('Record a check') };
export const SomethingToFix: Story = {
  ...ledger(undefined, { add: fails('VALIDATION_ERROR', 'x', [{ field: 'amount', message: 'Enter an amount from $0.01 to $100,000.00, such as 75.00.' }, { field: 'description', message: 'Enter a description.' }, { field: 'reason', message: 'Enter a reason.' }]) }),
  play: open('Add a charge', 'Add charge'),
};
export const CheckAlreadyRecorded: Story = {
  ...ledger(undefined, { add: fails('CHECK_RECORDED', "Check 1043 for $235.00 is already on this home's ledger. Nothing was added.") }), play: open('Record a check', 'Record check'),
};
export const Refused: Story = { ...ledger(undefined, { add: fails('HOME_RETIRED', "This home was retired, so it can't be charged.") }), play: open('Add a charge', 'Add charge') };
export const UndoAnEntry: Story = { ...Default, play: open(/^Undo Lost gate key/) };
export const UndoDues: Story = { ...Default, play: open(/^Undo December 2026 dues/) };
export const UndoACheck: Story = { ...Default, play: open(/^Undo Check 1042/) };
