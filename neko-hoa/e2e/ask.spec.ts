import { test, expect, type Page } from '@playwright/test';
import { establishSession, BOARD_EMAIL, BOARD_PASSWORD, SEED_EMAIL, SEED_PASSWORD } from './helpers/auth';
import { expectPdfOpensAt } from './helpers/pdf';

/**
 * 035 — asking about the documents in a real browser. Test environments have no AI key, so the browser
 * answers the chat's own requests here; AskTests and ChatLimitTests cover the server with a scripted AI.
 * Everything else, the cited PDF included, is the seeded, invented data.
 *
 *  - US1-S1, S2: the answer appears in the page and its citation opens the PDF at that page.
 *  - US3-S1: an owner is told the chat isn't open to them, from the real server.
 */
async function openSignedIn(page: Page, path: string, email: string, password: string): Promise<void> {
  for (let attempt = 1; attempt <= 2; attempt++) {
    await establishSession(page, email, password);
    await page.goto(path);
    await page.waitForURL(/\/app\/|\/login/, { timeout: 15_000 });
    if (!/\/login/.test(page.url())) return;
  }
  throw new Error(`${path} bounced to /login on both attempts.`);
}

const events = (reference: string) => [
  ['lookup', { tool: 'search', detail: 'fence' }],
  ['text', { text: 'A fence needs approval first. ' }],
  ['text', { text: `[${reference} p.2]` }],
  ['done', { leftToday: 29, cutShort: false, historyShortened: false }],
].map(([name, data]) => `event: ${name}\ndata: ${JSON.stringify(data)}\n\n`).join('');

async function answerChat(page: Page, reference: string): Promise<void> {
  await page.route('**/document-chat', route => route.request().method() === 'POST'
    ? route.fulfill({ status: 200, contentType: 'text/event-stream', body: events(reference) })
    : route.fulfill({ json: { available: true, blocked: null, leftToday: 30, resetsAt: '2030-01-01T00:00:00Z', canManage: true, ownersCanAsk: false, usedThisMonth: 3, monthlyLimit: 500 } }));
}

test('a board member asks, reads the answer and opens the cited page', async ({ page }) => {
  await openSignedIn(page, '/app/board/documents', BOARD_EMAIL, BOARD_PASSWORD);
  const row = page.getByRole('row').filter({ has: page.getByRole('link', { name: 'CC&R Declaration' }) });
  const reference = /D\d+/.exec(await row.innerText())![0];
  await answerChat(page, reference);

  await page.getByRole('link', { name: 'Ask a question' }).click();
  await expect(page).toHaveURL(/\/app\/board\/ask/);
  await page.getByLabel('Your question').fill('Do I need approval for a fence?');
  await page.keyboard.press('Enter');

  const log = page.getByRole('log');
  await expect(log).toContainText('Do I need approval for a fence?');
  await expect(log).toContainText('A fence needs approval first.');
  await expectPdfOpensAt(page, log.getByRole('link', { name: `Open document ${reference} at page 2` }), 2);
});

test('the question box stays in reach on a phone', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 780 });
  await openSignedIn(page, '/app/board/home', BOARD_EMAIL, BOARD_PASSWORD);
  // Leaving before the page has signed in loses the new refresh token, and the next page then asks to sign in.
  await page.getByRole('heading', { level: 1 }).waitFor();
  await answerChat(page, 'D1');
  await page.goto('/app/board/ask');
  await expect(page.getByLabel('Your question')).toBeInViewport();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
});

test('an owner is told when the chat is not open to them', async ({ page }) => {
  await openSignedIn(page, '/app/community/ask', SEED_EMAIL, SEED_PASSWORD);
  await expect(page.getByText(/Your board hasn't opened this to owners|Asking questions isn't available right now/)).toBeVisible();
  await expect(page.getByLabel('Your question')).toHaveCount(0);
  await page.getByRole('link', { name: 'Connect your AI' }).last().click();
  await expect(page).toHaveURL(/\/app\/connect-ai/);
});
