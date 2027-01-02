import { expect, test } from '@playwright/test';
import { TEST_PASSWORD, emailedToken, provisionResident } from './helpers/accounts';
import { establishSession } from './helpers/auth';

/**
 * 043 SC-003: the link in an email turns that kind of email off with two clicks and without signing in, and the
 * settings show it. What the outbox then does is covered by the API's UnsubscribeTests.
 */
test('the link in an email turns it off, and the settings turn it on again', async ({ browser, request }) => {
  test.setTimeout(120_000);
  const { email } = await provisionResident(request, 'notifications', 'Nora Quiet');
  const token = await emailedToken(request, email, 'unsubscribeLink');

  const signedOut = await (await browser.newContext()).newPage();
  await signedOut.goto(`/unsubscribe#t=${token}`);
  await expect(signedOut.getByRole('heading', { name: 'Turn off these emails?' })).toBeVisible();
  expect(signedOut.url()).not.toContain(token);
  await signedOut.getByRole('button', { name: 'Turn off these emails' }).click();
  await expect(signedOut.getByRole('heading', { name: 'These emails are off' })).toBeVisible();

  const page = await (await browser.newContext()).newPage();
  await establishSession(page, email, TEST_PASSWORD);
  await page.goto('/app/dashboard');
  await page.getByRole('button', { name: /your account$/ }).click();
  await page.getByRole('menuitem', { name: 'Notification settings' }).click();
  const announcements = page.getByRole('checkbox', { name: /^Announcements/ });
  await expect(announcements).not.toBeChecked();
  await expect(page.getByRole('checkbox', { name: /^Events/ })).toBeChecked();
  await announcements.check();
  await expect(page.getByText('✓ Saved')).toBeVisible();
  await page.reload();
  await expect(page.getByRole('checkbox', { name: /^Announcements/ })).toBeChecked();
});
