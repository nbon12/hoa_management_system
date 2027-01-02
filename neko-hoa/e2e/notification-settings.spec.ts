import { expect, test } from '@playwright/test';
import { TEST_PASSWORD, emailedToken, provisionResident } from './helpers/accounts';

/**
 * 043 SC-003: the link in an email turns that kind of email off with two clicks and without signing in, and the
 * settings show it. What the outbox then does is covered by the API's UnsubscribeTests.
 */
test('the link in an email turns it off, and the settings turn it on again', async ({ browser, request }) => {
  test.setTimeout(120_000);
  const { email } = await provisionResident(request, 'notifications', 'Nora Quiet');
  const token = await emailedToken(request, email, 'unsubscribeLink');

  const page = await (await browser.newContext()).newPage();
  await page.goto(`/unsubscribe#t=${token}`);
  await expect(page.getByRole('heading', { name: 'Turn off these emails?' })).toBeVisible();
  expect(page.url()).not.toContain(token);
  await page.getByRole('button', { name: 'Turn off these emails' }).click();
  await expect(page.getByRole('heading', { name: 'These emails are off' })).toBeVisible();

  // The settings need a sign-in, which leads back to them.
  await page.getByRole('link', { name: 'See all your notification settings' }).click();
  await expect(page).toHaveURL(/\/login\?returnUrl=/);
  await expect(page.getByText(/AI app/)).toHaveCount(0);
  await page.locator('input[name="email"]').fill(email);
  await page.locator('input[name="password"]').fill(TEST_PASSWORD);
  await page.getByRole('button', { name: /Sign in/ }).click();
  await expect(page).toHaveURL(/\/app\/account\/notifications$/);
  const announcements = page.getByRole('checkbox', { name: /^Announcements/ });
  await expect(announcements).not.toBeChecked();
  await expect(page.getByRole('checkbox', { name: /^Events/ })).toBeChecked();
  await announcements.check();
  await expect(page.getByText('✓ Saved')).toBeVisible();
  await page.reload();
  await expect(page.getByRole('checkbox', { name: /^Announcements/ })).toBeChecked();
});
