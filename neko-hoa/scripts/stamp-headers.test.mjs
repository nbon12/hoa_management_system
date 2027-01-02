// 020-D T007: assert the stamped _headers is complete — no placeholder, Stripe + API origins
// present, baseline headers intact. Run: node scripts/stamp-headers.test.mjs [headers-file]
// (defaults to stamping a temp copy of the src template with a fixture origin, so it also
// guards the template itself in CI without needing a full build).
import { execFileSync } from 'node:child_process';
import { readFileSync, copyFileSync, mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const FIXTURE_ORIGIN = 'https://api-fixture.nekohoa.test';

let target = process.argv[2];
if (!target) {
  const tmp = mkdtempSync(join(tmpdir(), 'headers-'));
  target = join(tmp, '_headers');
  const stamp = (file, dsn) => {
    copyFileSync(join(root, 'src/_headers'), file);
    execFileSync('node', [join(root, 'scripts/stamp-headers.mjs'), FIXTURE_ORIGIN, file], { env: { ...process.env, SENTRY_WEB_DSN: dsn } });
    return readFileSync(file, 'utf8').match(/connect-src '[^;]*/)[0];
  };
  // 005 FR-032: the host of error reports is allowed only if this deployment sends them.
  const withReports = stamp(join(tmp, '_headers-sentry'), 'https://abc123@o1.ingest.sentry.test/42');
  const without = stamp(target, '');
  if (withReports !== `connect-src 'self' ${FIXTURE_ORIGIN} https://o1.ingest.sentry.test https://api.stripe.com`
    || without !== `connect-src 'self' ${FIXTURE_ORIGIN} https://api.stripe.com`) {
    console.error(`stamp-headers.test: FAIL\n - with a DSN: ${withReports}\n - without: ${without}`);
    process.exit(1);
  }
}

const content = readFileSync(target, 'utf8');
const failures = [];
const expect = (cond, msg) => { if (!cond) failures.push(msg); };

expect(!content.includes('__API_ORIGIN__'), 'placeholder __API_ORIGIN__ was not stamped');
expect(content.includes('Content-Security-Policy:'), 'missing Content-Security-Policy');
expect(/connect-src [^;\n]*https:\/\//.test(content), 'connect-src has no stamped https origin');
expect(content.includes('https://js.stripe.com'), 'missing js.stripe.com (Stripe script/frames)');
expect(content.includes('https://api.stripe.com'), 'missing api.stripe.com (Stripe.js XHR)');
expect(content.includes("object-src 'none'"), "missing object-src 'none'");
expect(content.includes("frame-ancestors 'none'"), "missing frame-ancestors 'none'");
expect(content.includes('X-Content-Type-Options: nosniff'), 'missing nosniff');
expect(content.includes('Referrer-Policy:'), 'missing Referrer-Policy');
expect(content.includes('Permissions-Policy:'), 'missing Permissions-Policy');

// 033: WebAssembly is allowed for the pdf.js worker only, and its rule replaces the app's policy instead of adding to it.
const [site, worker = ''] = content.split('/assets/pdfjs/*');
expect(!site.includes("'wasm-unsafe-eval'"), 'the app policy must not allow WebAssembly');
expect(/^\s*! Content-Security-Policy\n\s*Content-Security-Policy: .*'wasm-unsafe-eval'/.test(worker), 'the pdf.js worker policy must allow WebAssembly');

if (failures.length) {
  console.error('stamp-headers.test: FAIL\n - ' + failures.join('\n - '));
  process.exit(1);
}
console.log(`stamp-headers.test: OK (${target})`);
