import AxeBuilder from '@axe-core/playwright';
import { Page, expect } from '@playwright/test';
import { resolve } from 'node:path';

export const REPO = resolve(__dirname, '../..');

/** The widths every screen must work at: phone and desktop (037 FR-006). */
export const WIDTHS = [
  { name: 'phone', width: 390, height: 844 },
  { name: 'desktop', width: 1360, height: 900 },
] as const;

/** Nothing outside localhost: web fonts would make the result depend on the network. */
export async function offline(page: Page): Promise<void> {
  await page.route(/^https?:\/\/(?!127\.0\.0\.1)/, route => route.abort());
}

export async function expectNoSidewaysScroll(page: Page): Promise<void> {
  const { scroll, client } = await page.evaluate(() => ({ scroll: document.documentElement.scrollWidth, client: document.documentElement.clientWidth }));
  expect(scroll, 'the page is wider than the screen').toBeLessThanOrEqual(client);
}

/** WCAG 2.1 A and AA rules, reported as "rule: element" so that a failure says what to fix. */
export async function expectAccessible(page: Page, include?: string): Promise<void> {
  let axe = new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']);
  if (include) axe = axe.include(include);
  const { violations } = await axe.analyze();
  expect(violations.flatMap(v => v.nodes.map(n => `${v.id}: ${n.html.slice(0, 160)} — ${n.any[0]?.message ?? v.help}`))).toEqual([]);
}
