import type { Meta, StoryObj } from '@storybook/angular';
import { expect, userEvent, within } from 'storybook/test';
import { refused, withServices } from '../../../../storybook/company-fixtures';
import { RETIRED, homeDetail, homesRoute, homesServiceStub } from '../../../../storybook/homes-fixtures';
import { HomePageComponent } from './home-page.component';

// 038 US1: adding and changing a home. The design checks open every one.
const meta: Meta<HomePageComponent> = { title: 'Screens/Home', component: HomePageComponent };
export default meta;
type Story = StoryObj<HomePageComponent>;

const page = (params: Record<string, string>, stub: Parameters<typeof homesServiceStub>[0] = {}): Story =>
  ({ decorators: [withServices({ extra: [homesRoute(params), homesServiceStub(stub)] })] });
const pressAdd: Story['play'] = async ({ canvasElement }) =>
  userEvent.click(await within(canvasElement).findByRole('button', { name: 'Add home' }));

export const Add: Story = page({});
export const SomethingToFix: Story = {
  ...page({}, {
    add: () => Promise.reject({ error: { code: 'VALIDATION_ERROR', message: '', errors: [
      { field: 'address', message: 'Enter the street address.' }, { field: 'ownerEmail', message: 'Enter a valid email address.' }] } }),
  }),
  play: async ctx => { await pressAdd(ctx); await expect(await within(ctx.canvasElement).findByText('Fix 2 problems to continue')).toBeVisible(); },
};
export const Refused: Story = {
  ...page({}, { add: () => Promise.reject({ error: { code: 'HOME_EXISTS', message: '18 Lantern Way is already a home in Sakura Heights.' } }) }),
  play: async ctx => { await pressAdd(ctx); await expect(await within(ctx.canvasElement).findByText(/already a home/)).toBeVisible(); },
};
export const Saving: Story = { ...page({}, { add: () => new Promise(() => undefined) }), play: pressAdd };
export const Edit: Story = page({ homeId: 'h16' });
export const Retired: Story = page({ homeId: 'h20' }, { get: () => Promise.resolve(homeDetail(RETIRED)) });
export const RetireIt: Story = {
  ...page({ homeId: 'h16' }),
  play: async ({ canvasElement }) => {
    await userEvent.click(await within(canvasElement).findByRole('button', { name: 'Retire home' }));
    await expect(await within(canvasElement).findByText('No more dues are charged to it.')).toBeVisible();
  },
};
export const ReadOnly: Story = page({ homeId: 'h20' }, { get: () => Promise.resolve(homeDetail(RETIRED, { canWrite: false, balance: null })) });
export const Loading: Story = page({ homeId: 'h16' }, { get: () => new Promise(() => undefined) });
export const CouldntLoad: Story = page({ homeId: 'h16' }, { get: () => Promise.reject(new Error('offline')) });
export const NotAllowed: Story = page({ homeId: 'h16' }, { get: () => Promise.reject(refused(403, 'FORBIDDEN')) });
