import { expect, test } from '@playwright/test';
import { establishSession } from './helpers/auth';

/** 044 US1, US4, SC-004: from My communities to what is waiting, one click from Community Home. It changes nothing. */
const MANAGER_EMAIL = process.env.PLAYWRIGHT_MANAGER_EMAIL || 'manager@nekohoa.dev';
const MANAGER_PASSWORD = process.env.PLAYWRIGHT_MANAGER_PASSWORD || 'Password1!';

test('a manager chooses a community, sees what is waiting there and opens it', async ({ page }) => {
  await establishSession(page, MANAGER_EMAIL, MANAGER_PASSWORD);
  await page.goto('/app/board/communities');
  await page.getByRole('link', { name: 'Sakura Heights', exact: false }).first().click();

  const name = page.getByRole('heading', { level: 1, name: /Sakura Heights/ });
  await expect(name).toBeVisible({ timeout: 15_000 });
  await expect(page).toHaveURL(/\/app\/board\/home\?community=/);
  const owing = page.getByRole('region', { name: 'Needs attention' }).getByRole('listitem').filter({ hasText: 'Homes that owe money' });
  await expect(owing.locator('b')).toHaveText(/^\d+$/);
  await expect(page.getByRole('region', { name: 'Community numbers' }).getByRole('row', { name: /Homes with a resident account/ })).toContainText(/\d+ of \d+ homes/);
  await expect(page.getByText("Couldn't load")).toHaveCount(0);

  // A reload opens the same community, although this manager has several.
  await page.reload();
  await expect(name).toBeVisible({ timeout: 15_000 });

  await owing.getByRole('link', { name: 'See balances' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Balances' })).toBeVisible();
  await expect(page.getByText(/owes? .* in total\.|No home owes money\./).first()).toBeVisible();
});
