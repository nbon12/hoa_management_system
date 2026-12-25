import { test, expect, type Page } from '@playwright/test';
import { establishSession, BOARD_EMAIL, BOARD_PASSWORD, SEED_EMAIL, SEED_PASSWORD } from './helpers/auth';

/**
 * 033 — the document knowledge base in a real browser against the seeded, invented documents.
 * Read-only: the seed is shared across runs. Editing and review are covered by the component specs and
 * by LibraryEndpointTests.
 *
 *  - US1-S7: a word group finds "pool" pages from "natatorium".
 *  - US3-S1: the PDF page and its text show side by side, and moving to another page moves both.
 *  - US3-S7: a resident sees no Board document in the list or in search results.
 */
async function openSignedIn(page: Page, path: string, email: string, password: string): Promise<void> {
  // The documented cold-boot bounce to /login (board-role-gate.spec.ts): retry once.
  for (let attempt = 1; attempt <= 2; attempt++) {
    await establishSession(page, email, password);
    await page.goto(path);
    await page.waitForURL(/\/app\/|\/login/, { timeout: 15_000 });
    if (!/\/login/.test(page.url())) return;
  }
  throw new Error(`${path} bounced to /login on both attempts.`);
}

async function search(page: Page, text: string): Promise<void> {
  await page.getByRole('searchbox', { name: 'Search inside documents' }).fill(text);
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await expect(page.getByRole('heading', { name: `Pages matching “${text}”` })).toBeVisible();
}

/** True once pdf.js has drawn something dark on the canvas. */
const drawn = (page: Page) => page.locator('canvas').evaluate((c: HTMLCanvasElement) => {
  const { data } = c.getContext('2d')!.getImageData(0, 0, c.width, c.height);
  for (let i = 0; i < data.length; i += 4) if (data[i + 3] > 0 && data[i] < 100) return true;
  return false;
});

test('a board member searches inside documents and reads the page beside its PDF', async ({ page }) => {
  await openSignedIn(page, '/app/board/documents', BOARD_EMAIL, BOARD_PASSWORD);
  await expect(page.getByRole('link', { name: '2026 Landscape Maintenance Contract' })).toBeVisible();

  await search(page, 'patio fence');
  await page.getByRole('button', { name: /CC&R Declaration/ }).first().click();
  await expect(page.getByRole('heading', { name: 'CC&R Declaration' })).toBeVisible();
  const text = page.getByRole('region', { name: 'Converted text' });
  await expect(text).toContainText(/fence/i);
  await expect.poll(() => drawn(page)).toBe(true);

  const number = page.getByRole('spinbutton');
  const before = Number(await number.inputValue());
  const target = before === 1 ? 2 : before - 1;
  await number.fill(String(target));
  await number.press('Enter');
  await expect(text.getByRole('heading', { name: `Text of page ${target}` })).toBeVisible();
  await expect(page.getByRole('img', { name: `Page ${target} of the PDF` })).toBeVisible();

  // The address names the community, so a reload or a bookmark finds the document again.
  await expect(page).toHaveURL(/\/app\/board\/documents\/[0-9a-f-]+\?.*community=[0-9a-f-]{36}/);
  await page.reload();
  await expect(page.getByRole('heading', { name: 'CC&R Declaration' })).toBeVisible();
});

test('a resident finds pages through the word group and never sees a Board document', async ({ page }) => {
  await openSignedIn(page, '/app/community/documents', SEED_EMAIL, SEED_PASSWORD);
  await expect(page.getByRole('button', { name: 'CC&R Declaration' })).toBeVisible();
  await expect(page.getByText('2026 Landscape Maintenance Contract')).toHaveCount(0);

  await search(page, 'natatorium');
  await expect(page.getByRole('listitem').filter({ hasText: /pool/i }).first()).toBeVisible();
  await search(page, 'landscape contractor mowing');
  await expect(page.getByText('Landscape Maintenance Contract')).toHaveCount(0);
});

test('on a phone the page never scrolls sideways, and the dialog opens in the middle', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await openSignedIn(page, '/app/board/documents', BOARD_EMAIL, BOARD_PASSWORD);
  await expect(page.getByRole('link', { name: '2026 Landscape Maintenance Contract' })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(390);

  await page.getByRole('button', { name: 'Add a document' }).click();
  const box = (await page.getByRole('dialog').boundingBox())!;
  expect(Math.abs(box.x + box.width / 2 - 195)).toBeLessThan(2);
  expect(Math.abs(box.y + box.height / 2 - 422)).toBeLessThan(2);
});
