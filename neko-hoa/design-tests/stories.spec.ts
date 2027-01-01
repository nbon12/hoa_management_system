import { expect, test } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { WIDTHS, expectAccessible, expectNoSidewaysScroll, offline } from './checks';

// 037 FR-006 / SC-002: every "Patterns/…" and "Screens/…" story, read from the Storybook build, so a new story is
// checked without being listed here.
interface Entry { id: string; title: string; name: string; type: string }
const index = JSON.parse(readFileSync(join(__dirname, '../storybook-static/index.json'), 'utf8')) as { entries: Record<string, Entry> };
const stories = Object.values(index.entries).filter(e => e.type === 'story' && /^(Patterns|Screens)\//.test(e.title));

test('each shared component has its stories', () => {
  const states = (title: string) => stories.filter(s => s.title === `Patterns/${title}`).length;
  expect({ state: states('State panel'), list: states('List table'), form: states('Edit form'), confirm: states('Confirm dialog'), import: states('File import') })
    .toEqual({ state: 5, list: 7, form: 4, confirm: 4, import: 6 });
});

for (const story of stories) {
  for (const { name: size, width, height } of WIDTHS) {
    test(`${story.title} › ${story.name} works at ${size} width`, async ({ page }) => {
      await offline(page);
      await page.setViewportSize({ width, height });
      await page.goto(`/iframe.html?id=${story.id}&viewMode=story`);
      await expect(page.locator('#storybook-root > *').first()).toBeAttached();
      await expect(page.locator('body')).toHaveClass(/sb-show-main/);
      await expectNoSidewaysScroll(page);
      await expectAccessible(page, '#storybook-root');
    });
  }
}
