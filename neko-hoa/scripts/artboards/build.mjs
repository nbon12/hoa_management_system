// npm run artboards -- <design folder>
// Reads <design folder>/screens.mjs and writes <design folder>/artboards/<file>.html. See kit.mjs.
import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { compile } from 'sass';
import * as kit from './kit.mjs';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
const folder = process.argv[2];
if (!folder) {
  console.error('Usage: npm run artboards -- ../specs/<spec>/design');
  process.exit(1);
}
const design = resolve(folder);
const css = compile(join(root, 'src/styles.scss'), { style: 'compressed' }).css.replace(/^\uFEFF/, '');
const { default: screens } = await import(pathToFileURL(join(design, 'screens.mjs')).href);

mkdirSync(join(design, 'artboards'), { recursive: true });
for (const make of screens(kit)) {
  kit.resetIds(); // each file's ids start at 1, so changing one screen leaves the others as they were
  const screen = make();
  writeFileSync(join(design, 'artboards', `${screen.file}.html`), kit.page(screen, css));
  console.log(`artboards/${screen.file}.html`);
}
