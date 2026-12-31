// The app's global styles as CSS. The artboard builder and the design checks both use this.
import { fileURLToPath } from 'node:url';
import { compile } from 'sass';

export const appStyles = () =>
  compile(fileURLToPath(new URL('../../src/styles.scss', import.meta.url)), { style: 'compressed' }).css.replace(/^\uFEFF/, '');
