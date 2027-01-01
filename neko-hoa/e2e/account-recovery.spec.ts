import { expect, test } from '@playwright/test';
import { emailedToken, provisionResident } from './helpers/accounts';
import { establishSession } from './helpers/auth';

/**
 * 042 SC-001: someone who forgot their password gets back in with one email, and then changes the
 * password from the account menu, which ends their session in another browser.
 */
test('a forgotten password is reset by email, and a changed one signs out the other browser', async ({ browser, request }) => {
  test.setTimeout(120_000);
  const { email } = await provisionResident(request, 'recovery', 'Rae Cover');
  const page = await (await browser.newContext()).newPage();

  await page.goto('/login');
  await page.getByRole('link', { name: 'Forgot password' }).click();
  await page.getByLabel('Email').fill(email);
  await page.getByRole('button', { name: 'Send the link' }).click();
  await expect(page.getByRole('heading', { name: 'Check your email' })).toBeVisible();

  const token = await emailedToken(request, email, 'resetLink');
  await page.goto(`/reset-password#t=${token}`);
  await expect(page.getByText(email)).toBeVisible();
  expect(page.url()).not.toContain(token);
  await page.getByLabel('New password', { exact: true }).fill('An0ther!Password');
  await page.getByLabel('New password again').fill('An0ther!Password');
  await page.getByRole('button', { name: 'Save new password' }).click();
  await expect(page.getByText('Your password was changed.')).toBeVisible();

  // The link works once.
  await page.goto('/login');
  await page.goto(`/reset-password#t=${token}`);
  await expect(page.getByText(/It was already used/)).toBeVisible();

  await page.goto('/login');
  await page.locator('input[name="email"]').fill(email);
  await page.locator('input[name="password"]').fill('An0ther!Password');
  await page.getByRole('button', { name: /Sign in/ }).click();
  await page.waitForURL('**/app/dashboard');

  const other = await (await browser.newContext()).newPage();
  await establishSession(other, email, 'An0ther!Password');
  await other.goto('/app/dashboard');
  await expect(other.getByRole('button', { name: /^Your account/ })).toBeVisible();

  await page.getByRole('button', { name: /^Your account/ }).click();
  await page.getByRole('menuitem', { name: 'Password' }).click();
  await page.getByLabel('Current password').fill('An0ther!Password');
  await page.getByLabel('New password', { exact: true }).fill('Th1rd!Password');
  await page.getByLabel('New password again').fill('Th1rd!Password');
  await page.getByRole('button', { name: 'Change password' }).click();
  await expect(page.getByText(/^Your password was changed\./)).toBeVisible();

  await other.goto('/app/dashboard');
  await expect(other).toHaveURL(/\/login/);
  await page.goto('/app/dashboard');
  await expect(page.getByRole('button', { name: /^Your account/ })).toBeVisible();
});
