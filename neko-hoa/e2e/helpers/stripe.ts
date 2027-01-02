import { expect, type FrameLocator, type Page } from '@playwright/test';

export const TEST_CARD = '4242424242424242';
const TEST_EXP = '12 / 34';
const TEST_CVC = '123';
const TEST_ZIP = '28210';

/** The Payment Element mounts its inputs inside a Stripe iframe; resolve it once the form is ready. */
export async function paymentElementFrame(page: Page): Promise<FrameLocator> {
  const frame = page.frameLocator('iframe[title="Secure payment input frame"]');
  await expect(frame.locator('[name="number"], [placeholder*="1234"]').first())
    .toBeVisible({ timeout: 20_000 });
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
}
