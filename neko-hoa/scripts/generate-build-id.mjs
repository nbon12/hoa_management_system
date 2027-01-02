import { writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const adjectives = [
  'octocat', 'fluffy', 'cosmic', 'sneaky', 'sparkly', 'sleepy', 'bouncy',
  'crispy', 'velvet', 'turbo', 'wobbly', 'zesty', 'minty', 'jazzy', 'loopy',
];
const nouns = [
  'gift', 'mochi', 'pancake', 'rocket', 'whisker', 'noodle', 'taco',
  'pigeon', 'donut', 'pickle', 'badger', 'comet', 'scone', 'gizmo', 'sprout',
];

const pick = (items) => items[Math.floor(Math.random() * items.length)];
const buildId = `${pick(adjectives)}-${pick(nouns)}`;

// 046 US3-AS6: only the Production build takes its Stripe key from here; the other environments have theirs in
// their environment file. `npm run build:production` passes --production, which fails without a usable key,
// so a web app that can't take payments is never built. The key is public (pk_…).
const stripeKey = process.env.STRIPE_PUBLISHABLE_KEY ?? '';
if (process.argv.includes('--production') && !/^pk_(live|test)_\w+$/.test(stripeKey)) {
  console.error('build-id: a Production build needs STRIPE_PUBLISHABLE_KEY (pk_live_… or pk_test_…)');
  process.exit(1);
}

const outPath = process.env.BUILD_ID_FILE ?? join(dirname(fileURLToPath(import.meta.url)), '../src/environments/build-id.ts');
// 005 FR-032: the commit that an error report names, and where reports go. Without SENTRY_WEB_DSN none are sent.
// A promotion builds an older commit than the one its workflow runs on, so it says which (046).
const release = process.env.RELEASE_SHA || process.env.GITHUB_SHA || buildId;
const dsn = process.env.SENTRY_WEB_DSN ?? '';
writeFileSync(outPath, [
  `export const BUILD_ID = '${buildId}';`,
  `export const RELEASE = ${JSON.stringify(release)};`,
  `export const SENTRY_DSN = ${JSON.stringify(dsn)};`,
  `export const STRIPE_PUBLISHABLE_KEY = ${JSON.stringify(stripeKey)};`,
  '',
].join('\n'));
console.log(`build-id: ${buildId}`);
