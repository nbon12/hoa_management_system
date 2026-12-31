// npm run artboards -- <design folder>
// Reads <design folder>/screens.mjs and writes <design folder>/artboards/<file>.html. See kit.mjs.
import { mkdirSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import * as kit from './kit.mjs';
import { appStyles } from './styles.mjs';

const folder = process.argv[2];
if (!folder) {
  console.error('Usage: npm run artboards -- ../specs/<spec>/design');
  process.exit(1);
}
const design = resolve(folder);
const css = appStyles();
const { default: screens } = await import(pathToFileURL(join(design, 'screens.mjs')).href);

mkdirSync(join(design, 'artboards'), { recursive: true });
for (const make of screens(kit)) {
  kit.resetIds(); // each file's ids start at 1, so changing one screen leaves the others as they were
  const screen = make();
  writeFileSync(join(design, 'artboards', `${screen.file}.html`), kit.page(screen, css));
  console.log(`artboards/${screen.file}.html`);
}
