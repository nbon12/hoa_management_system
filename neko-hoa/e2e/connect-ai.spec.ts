import { test, expect, type Page } from '@playwright/test';
import { SEED_EMAIL, SEED_PASSWORD, establishSession } from './helpers/auth';

/**
 * 034 — connecting an AI app, in a real browser. The app is a made-up one that "runs on this computer";
 * its return address is answered by the test, so nothing leaves the browser.
 *
 *  - US1-S2: sign-in comes back to the same request.
 *  - US1-S4: Allow sends a code and the app's own state back.
 *  - US1-S6: a request that can't be used offers no Allow button.
 *  - US4-S1: steps and address for the chosen assistant.
 */
const API = process.env.PLAYWRIGHT_API_URL || 'http://localhost:5212';
const RETURN = 'http://localhost:9753/callback';

async function requestUrl(page: Page, name: string, redirect = RETURN): Promise<string> {
  const res = await page.request.post(`${API}/oauth/register`, {
    data: { client_name: name, redirect_uris: [RETURN] },
  });
  expect(res.status()).toBe(201);
  const query = new URLSearchParams({
    client_id: (await res.json()).client_id, redirect_uri: redirect, response_type: 'code', state: 'state-1',
    code_challenge: 'E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM', code_challenge_method: 'S256', scope: 'documents:read',
  });
  return `/connect?${query}`;
}

test('a signed-out person signs in, comes back to the request, and allows it', async ({ page }) => {
  const name = `Test app ${Date.now()}`;
  await page.route(`${RETURN}*`, route => route.fulfill({ contentType: 'text/html', body: 'back in the app' }));

  await page.goto(await requestUrl(page, name));
  await expect(page).toHaveURL(/\/login\?returnUrl=/);
  await page.getByPlaceholder('you@example.com').fill(SEED_EMAIL);
  await page.getByPlaceholder('••••••••').fill(SEED_PASSWORD);
  await page.getByRole('button', { name: /Sign in/ }).click();

  await expect(page.getByRole('heading', { name: `Allow ${name} to read your documents?` })).toBeVisible();
  await expect(page.getByText('This app runs on your computer.')).toBeVisible();
  await expect(page.getByRole('main').getByRole('listitem').first()).toContainText('Owner documents');
  await page.getByRole('button', { name: 'Allow', exact: true }).click();
  await expect(page.getByText('back in the app')).toBeVisible();
  const back = new URL(page.url());
  expect(back.origin + back.pathname).toBe(RETURN);
  expect(back.searchParams.get('state')).toBe('state-1');
  expect(back.searchParams.get('code')).toBeTruthy();
});

test('refusing sends the app away empty-handed, and an unusable request offers no Allow button', async ({ page }) => {
  await page.route(`${RETURN}*`, route => route.fulfill({ contentType: 'text/html', body: 'back in the app' }));
  await establishSession(page, SEED_EMAIL, SEED_PASSWORD);

  await page.goto(await requestUrl(page, 'Test app'));
  await page.getByRole('button', { name: "Don't allow" }).click();
  await expect(page.getByText('back in the app')).toBeVisible();
  expect(new URL(page.url()).searchParams.get('error')).toBe('access_denied');

  await page.goto(await requestUrl(page, 'Test app', 'https://elsewhere.example/callback'));
  await expect(page.getByRole('heading', { name: "This request can't be used" })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Allow', exact: true })).toHaveCount(0);
});

test('the page shows the steps and address for the chosen assistant, and fits a phone', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await establishSession(page, SEED_EMAIL, SEED_PASSWORD);
  await page.goto('/app/connect-ai');
  await expect(page.getByText('Add custom connector')).toBeVisible();
  await expect(page.getByText(/^https?:\/\/.*\/mcp$/)).toBeVisible();
  await page.getByRole('radio', { name: 'Claude Code' }).check();
  await expect(page.getByText(/^claude mcp add --transport http nekohoa http.*\/mcp$/)).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
});

test('on a phone the sign-in form gets the whole width', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/login');
  const box = await page.getByPlaceholder('you@example.com').boundingBox();
  expect(box!.width).toBeGreaterThan(300);
});
