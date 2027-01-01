import { expect, test } from '@playwright/test';
import { offline } from './checks';

// 037 US4-AS3, with real key presses: Chrome closes a dialog by itself after Esc is pressed a few
// times, which a made-up `cancel` event in a unit test can't show.
test('US4-AS3: pressing Esc again and again leaves the dialog open while the change is being made', async ({ page }) => {
  await offline(page);
  await page.goto('/iframe.html?id=patterns-confirm-dialog--busy&viewMode=story');
  const dialog = page.getByRole('dialog', { name: 'Mark Cedar Point Active?' });
  await expect(dialog).toBeVisible();
  for (let i = 0; i < 6; i++) await page.keyboard.press('Escape');
  await expect(dialog).toBeVisible();
  await expect(page.getByRole('button', { name: 'Saving…' })).toBeVisible();
});
