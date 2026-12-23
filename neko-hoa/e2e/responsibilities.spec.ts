import { test, expect } from '@playwright/test';
import { establishSession, BOARD_EMAIL, BOARD_PASSWORD } from './helpers/auth';

/**
 * 036 — the responsibility list in a real browser, against the seeded, invented rows. Read-only: the seed is
 * shared across runs, so deciding and editing are covered by the component spec and ResponsibilityTests.
 */
async function openList(page: import('@playwright/test').Page): Promise<void> {
  // The documented cold-boot bounce to /login (board-role-gate.spec.ts): retry once.
  for (let attempt = 1; attempt <= 2; attempt++) {
    await establishSession(page, BOARD_EMAIL, BOARD_PASSWORD);
    await page.goto('/app/board/documents');
    await page.waitForURL(/\/app\/|\/login/, { timeout: 15_000 });
    if (!/\/login/.test(page.url())) break;
  }
  await page.getByRole('link', { name: "Who's responsible" }).click();
  await expect(page.getByRole('heading', { level: 1, name: "Who's responsible" })).toBeVisible();
}

// US1-S1
test("a board member reads the list and opens a row's page", async ({ page }) => {
  await openList(page);
  await page.getByRole('button', { name: /^In use/ }).click();
  const row = page.getByRole('article', { name: 'Roofs and siding' });
  await expect(row).toContainText('Sakura Heights');
  await expect(row).toContainText('An owner who damages a roof or siding pays for the repair.');
  await expect(row).toContainText('Checked');

  const [pdf] = await Promise.all([
    page.context().waitForEvent('page'),
    row.getByRole('button', { name: 'Open CC&R Declaration, page 4' }).click(),
  ]);
  await expect.poll(() => pdf.url()).toMatch(/#page=4$/);
});

test('on a phone, a row and its form fit the screen', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 800 });
  await openList(page);
  const fits = () => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth);
  const row = page.getByRole('article', { name: 'Driveways, front walks and patios' });
  await expect(row).toBeVisible();
  expect(await fits()).toBe(true);
  await row.getByRole('button', { name: /^Edit/ }).click();
  const dialog = page.getByRole('dialog', { name: 'Change this row' });
  await expect(dialog.getByLabel('Who maintains it')).toHaveValue('Owner');
  expect(await dialog.evaluate(d => d.scrollWidth <= d.clientWidth)).toBe(true);
});
