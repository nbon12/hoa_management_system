// 046 US3-AS6: `npm run build:production` fails without a Stripe publishable key, and otherwise the web app gets
// that key. Runs the real package script, with a stub in place of `ng`. Run: node scripts/stripe-key.test.mjs
import { spawnSync } from 'node:child_process';
import { chmodSync, existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const script = JSON.parse(readFileSync(join(root, 'package.json'), 'utf8')).scripts['build:production'];
const tmp = mkdtempSync(join(tmpdir(), 'stripe-key-'));
const buildIdFile = join(tmp, 'build-id.ts');
const built = join(tmp, 'built');
writeFileSync(join(tmp, 'ng'), `#!/bin/sh\necho "$*" > "${built}"\n`);
chmodSync(join(tmp, 'ng'), 0o755);

const failures = [];
const build = (key) => {
  rmSync(built, { force: true });
  const env = { ...process.env, PATH: `${tmp}:${process.env.PATH}`, BUILD_ID_FILE: buildIdFile };
  delete env.STRIPE_PUBLISHABLE_KEY;
  if (key !== undefined) env.STRIPE_PUBLISHABLE_KEY = key;
  return spawnSync('sh', ['-c', script], { cwd: root, env, encoding: 'utf8' });
};

for (const key of [undefined, '', 'sk_live_secret', 'pk_live_']) {
  const { status, stderr } = build(key);
  if (status === 0 || existsSync(built)) failures.push(`key ${JSON.stringify(key)}: the build went on`);
  if (!stderr.includes('needs STRIPE_PUBLISHABLE_KEY')) failures.push(`key ${JSON.stringify(key)}: no reason given`);
  if (stderr.includes('secret')) failures.push('the message shows the key');
}

const { status } = build('pk_live_abc123');
if (status !== 0 || !existsSync(built)) failures.push('a build with a key failed');
else if (readFileSync(built, 'utf8').trim() !== 'build --configuration=production') failures.push('not a Production build');
if (!readFileSync(buildIdFile, 'utf8').includes('STRIPE_PUBLISHABLE_KEY = "pk_live_abc123"')) failures.push('the key is not in build-id.ts');
if (!/stripePublishableKey: STRIPE_PUBLISHABLE_KEY,/.test(readFileSync(join(root, 'src/environments/environment.ts'), 'utf8'))) {
  failures.push('the Production environment does not use the key');
}

rmSync(tmp, { recursive: true });
if (failures.length) {
  console.error('stripe-key.test: FAIL\n - ' + failures.join('\n - '));
  process.exit(1);
}
console.log('stripe-key.test: OK');
