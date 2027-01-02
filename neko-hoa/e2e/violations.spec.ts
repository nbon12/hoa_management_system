import { expect, test } from '@playwright/test';
import { establishSession } from './helpers/auth';

/**
 * 041 SC-001: a manager records a violation with a photo, the home's resident opens it and answers, and the
 * manager closes it. A violation can't be deleted, so each run leaves one closed violation behind.
 */
const TITLE = `E2E fence ${Date.now()}${Math.floor(Math.random() * 1000)}`;
// Four by three gray pixels. The app makes a JPG of it, as of any photo.
const PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAQAAAADCAIAAAA7ljmRAAAAEElEQVR4nGNomFAARww4OQBf9hIBJwTcIQAAAABJRU5ErkJggg==', 'base64');
const photo = { name: 'fence.png', mimeType: 'image/png', buffer: PNG };

test('a violation goes from recorded to answered to closed', async ({ browser }) => {
  test.setTimeout(120_000);
  const manager = await (await browser.newContext()).newPage();
  const resident = await (await browser.newContext()).newPage();
  await establishSession(manager, 'manager@nekohoa.dev');
  await establishSession(resident);

  // Choosing a community first, because this manager has several.
  await manager.goto('/app/board/communities');
  await manager.getByRole('row', { name: /Sakura Heights/ }).getByRole('link').or(manager.getByRole('button', { name: /Sakura Heights/ })).first().click();
  // Before this, the menu still leads to the community that was open until now.
  await expect(manager.getByRole('heading', { level: 1, name: /Sakura Heights/ })).toBeVisible();
  await manager.getByRole('link', { name: 'Violations', exact: true }).click();
  await manager.getByRole('link', { name: 'Record a violation' }).click();
  await manager.getByRole('combobox', { name: 'Home' }).fill('1 Sakura Drive');
  await manager.getByRole('option', { name: /^1 Sakura Drive/ }).click();
  await manager.getByLabel('Fix by').fill(new Date(Date.now() + 10 * 86_400_000).toISOString().slice(0, 10));
  await manager.getByLabel('Title').fill(TITLE);
  await manager.getByLabel('Rule cited').fill('CC&R 7.3');
  await manager.getByLabel('What you saw').fill('Two panels are down.');
  await manager.locator('input[type=file]').setInputFiles(photo);
  await expect(manager.getByText('1 photo added')).toBeVisible();
  await manager.getByRole('button', { name: /^Record/ }).click();
  await expect(manager.getByRole('heading', { level: 1, name: TITLE })).toBeVisible();

  await resident.goto('/app/community/violations');
  await resident.getByRole('link', { name: TITLE }).click();
  await expect(resident.getByText('Two panels are down.')).toBeVisible();
  // The photo comes through the API and passes the page's content policy.
  await expect.poll(() => resident.locator('app-violation-photos img').first().evaluate((i: HTMLImageElement) => i.naturalWidth)).toBe(4);
  await resident.getByLabel('Message').fill('Both panels are back up.');
  await resident.locator('input[type=file]').setInputFiles(photo);
  await expect(resident.getByText('1 photo added').first()).toBeVisible();
  await resident.getByRole('radio', { name: /Yes, it is fixed/ }).check();
  await resident.getByRole('button', { name: 'Send reply' }).click();
  await expect(resident.getByText('Your reply was sent to your Community Manager.')).toBeVisible();

  await manager.reload();
  await expect(manager.getByText('Both panels are back up.')).toBeVisible();
  await expect(manager.getByText(/The owner says this is fixed/)).toBeVisible();
  await manager.getByRole('button', { name: 'Close violation' }).click();
  await manager.getByRole('dialog').getByRole('button', { name: 'Close violation' }).click();
  await expect(manager.getByRole('button', { name: 'Reopen' })).toBeVisible();

  await resident.reload();
  await expect(resident.getByText(/This violation was closed on/)).toBeVisible();
  await expect(resident.getByRole('button', { name: 'Send reply' })).toHaveCount(0);
});
