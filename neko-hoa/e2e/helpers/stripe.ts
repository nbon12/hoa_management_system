import { expect, type FrameLocator, type Locator, type Page } from '@playwright/test';

export const TEST_CARD = '4242424242424242';
const TEST_EXP = '12 / 34';
const TEST_CVC = '123';
const TEST_ZIP = '28210';

/** Stripe's form, with its card fields open. Where it offers several methods it can start as a closed list, and then this chooses Card. */
export async function paymentElementFrame(page: Page): Promise<FrameLocator> {
  // Stripe adds a second, hidden frame with the same title.
  const frames = page.locator('iframe[title="Secure payment input frame"]:not([aria-hidden="true"])');
  const frame = frames.contentFrame();
  const number = frame.locator('[name="number"], [placeholder*="1234"]').first();
  const card = frame.locator('button, [role="tab"], [role="radio"], input[type="radio"], label').filter({ hasText: /^\s*(Credit or debit )?Card\b/i }).first();
  try {
    await expect.poll(async () => await number.isVisible() || await card.isVisible(), { timeout: 20_000 }).toBe(true);
    if (!await number.isVisible()) await card.click();
    await expect(number).toBeVisible();
  } catch (error) {
    // CI's log is often all there is to go by, and nothing was typed yet.
    const inside = await frames.count() ? await frame.locator('body').innerText({ timeout: 2_000 }).catch(String) : 'no such frame';
    throw new Error(`Stripe's card form didn't open. Page: ${JSON.stringify(await page.getByRole('main').innerText())}. Form: ${JSON.stringify(inside)}`, { cause: error });
  }
  return frame;
}

export async function fillCard(frame: FrameLocator) {
  // Field names/placeholders follow Stripe's Payment Element DOM; the number field is always present,
  // expiry/cvc/zip are filled best-effort because their presence depends on the account's field config.
  await frame.locator('[name="number"], [placeholder*="1234"]').first().fill(TEST_CARD);
  const exp = frame.locator('[name="expiry"], [placeholder*="MM"]').first();
  if (await exp.count()) await exp.fill(TEST_EXP);
  const cvc = frame.locator('[name="cvc"], [placeholder*="CVC"]').first();
  if (await cvc.count()) await cvc.fill(TEST_CVC);
  const zip = frame.locator('[name="postalCode"], [placeholder*="ZIP"], [placeholder*="Postal"]').first();
  if (await zip.count().then(c => c > 0).catch(() => false)) await zip.fill(TEST_ZIP).catch(() => {});
  // Stripe may offer to save the card for other shops. Checked, it asks for a phone number before it lets anyone pay.
  const save = frame.getByRole('checkbox').first();
  if (await save.isVisible() && await save.isChecked()) await save.uncheck({ force: true });
}

/**
 * Clicks a button under the card form. When the page has just scrolled, the browser still sends a press to where
 * Stripe's frame was, and the click is lost. People aren't that fast.
 */
export async function clickBelowCardForm(button: Locator): Promise<void> {
  await button.scrollIntoViewIfNeeded();
  await button.page().waitForTimeout(500);
  await button.click();
}
