import { expect, test, type Page } from '@playwright/test';
import { SEED_EMAIL, SEED_PASSWORD, establishSession } from './helpers/auth';

/**
 * 039 US4: what a manager posts to a home, its resident sees on their statement, without the reason. It undoes what
 * it added, so the seeded home owes what it owed before.
 */
const API = process.env.PLAYWRIGHT_API_URL || 'http://localhost:5212';
const MANAGER_EMAIL = process.env.PLAYWRIGHT_MANAGER_EMAIL || 'manager@nekohoa.dev';
const MANAGER_PASSWORD = process.env.PLAYWRIGHT_MANAGER_PASSWORD || 'Password1!';
const CHARGE = `E2E gate key ${Date.now()}${Math.floor(Math.random() * 1000)}`;

/** The resident's home and its community, which the manager may have several of. */
async function residentHome(page: Page): Promise<{ address: string; communityId: string }> {
  const login = await page.request.post(`${API}/api/v1/auth/login`, { data: { email: SEED_EMAIL, password: SEED_PASSWORD } });
  expect(login.ok()).toBeTruthy();
  const home = await page.request.get(`${API}/api/v1/property`, { headers: { Authorization: `Bearer ${(await login.json()).token}` } });
  expect(home.ok()).toBeTruthy();
  return home.json();
}

test('a manager charges a home, its resident sees the charge, and the manager undoes it', async ({ browser }) => {
  test.setTimeout(120_000);
  const manager = await (await browser.newContext()).newPage();
  const resident = await (await browser.newContext()).newPage();
  const { address, communityId } = await residentHome(resident);
  await establishSession(manager, MANAGER_EMAIL, MANAGER_PASSWORD);
  await establishSession(resident);

  await manager.goto(`/app/board/balances?community=${communityId}`);
  await expect(manager.getByRole('heading', { level: 1, name: 'Balances' })).toBeVisible({ timeout: 15_000 });
  await manager.getByRole('button', { name: /^All · / }).click();
  await manager.getByRole('searchbox', { name: 'Search homes' }).fill(address);
  await manager.getByRole('link', { name: address, exact: true }).click();

  await manager.getByRole('button', { name: 'Add a charge' }).click();
  await manager.getByLabel('Amount').fill('75.00');
  await manager.getByLabel('Description').fill(CHARGE);
  await manager.getByLabel('Reason').fill('E2E reason for staff only');
  await manager.getByRole('button', { name: 'Add charge' }).click();
  await expect(manager.getByText(`A $75.00 charge was added to ${address}.`)).toBeVisible();

  try {
    await resident.goto('/app/payments/statement');
    const line = resident.getByRole('row').filter({ hasText: CHARGE });
    await expect(line).toContainText('$75.00');
    await expect(resident.getByText('E2E reason for staff only')).toHaveCount(0);
  } finally {
    await manager.getByRole('button', { name: new RegExp(`^Undo ${CHARGE}`) }).click();
    await manager.getByLabel('Reason').fill('E2E cleanup');
    await manager.getByRole('button', { name: 'Undo entry' }).click();
    await expect(manager.getByText(`“${CHARGE}” was undone.`)).toBeVisible();
  }
  await resident.reload();
  await expect(resident.getByRole('row').filter({ hasText: `Undo: ${CHARGE}` })).toContainText('$75.00');
});
