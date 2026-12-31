import { expect, test } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, readdirSync, writeFileSync } from 'node:fs';
import { basename, join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { REPO, WIDTHS, expectAccessible, expectNoSidewaysScroll, offline } from './checks';
import { allScreens } from './design-map';

// US1-AS3, AS4 and AS5: every artboard of every spec, found on disk rather than listed here.
/** Every `specs/<spec>/design/artboards/*.html` under a folder. */
function findArtboards(root: string): string[] {
  return readdirSync(join(root, 'specs'))
    .map(spec => join('specs', spec, 'design', 'artboards'))
    .filter(folder => existsSync(join(root, folder)))
    .flatMap(folder => readdirSync(join(root, folder)).filter(f => f.endsWith('.html')).map(f => join(folder, f)));
}

const artboards = findArtboards(REPO);

test("US1-AS5: a new spec's artboards are found with no change to the checks", ({}, info) => {
  const later = info.outputPath('repo', 'specs', '099-later-chunk', 'design', 'artboards');
  mkdirSync(later, { recursive: true });
  writeFileSync(join(later, 'new-screen.html'), '');
  expect(findArtboards(info.outputPath('repo'))).toEqual([join('specs', '099-later-chunk', 'design', 'artboards', 'new-screen.html')]);
  // …and this run really covers the ones in the repository.
  expect(artboards).toEqual(expect.arrayContaining(allScreens.map(s => join(s.artboard))));
});

// An artboard keeps the styles of the day it was drawn, and rebuilding every spec's files on each style
// change would make parallel branches conflict. So the checks put the app's current styles in instead.
let currentStyles = '';
test.beforeAll(() => {
  currentStyles = execFileSync('node', ['--input-type=module', '-e', "import { appStyles } from './scripts/artboards/styles.mjs'; process.stdout.write(appStyles())"], { cwd: join(__dirname, '..'), encoding: 'utf8' });
});

for (const artboard of artboards) {
  const name = `${artboard.split(/[\\/]/)[1].slice(0, 3)} ${basename(artboard, '.html')}`;
  const states = allScreens.find(s => s.artboard === artboard)?.states ?? [];
  for (const { name: size, width, height } of WIDTHS) {
    test(`${name} works at ${size} width`, async ({ page }) => {
      await offline(page);
      await page.setViewportSize({ width, height });
      await page.goto(pathToFileURL(join(REPO, artboard)).href);
      await page.locator('#app-styles').evaluate((style, css) => { style.textContent = css; }, currentStyles);
      for (const state of states) await expect(page.locator(`[data-state="${state}"]`), `state "${state}"`).toBeVisible();
      await expectNoSidewaysScroll(page);
      await expectAccessible(page);
    });
  }
}
