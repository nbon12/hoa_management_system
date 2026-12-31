import { defineConfig, devices } from '@playwright/test';

// 037 FR-006: design checks. They need no backend: they open the artboards from disk and the
// Storybook build (run `npm run build-storybook` first) through a small static server.
// Uses the installed Chrome, as the unit tests do, so CI downloads no browser.
const executablePath = process.env['CHROME_BIN'];

export default defineConfig({
  testDir: './design-tests',
  outputDir: './test-results/design',
  fullyParallel: true,
  workers: process.env['CI'] ? 4 : undefined,
  forbidOnly: !!process.env['CI'],
  timeout: 30_000,
  reporter: [['list']],
  use: {
    ...devices['Desktop Chrome'],
    baseURL: 'http://127.0.0.1:6107',
    launchOptions: executablePath ? { executablePath } : {},
    channel: executablePath ? undefined : 'chrome',
  },
  webServer: {
    command: 'node design-tests/serve.mjs storybook-static 6107',
    url: 'http://127.0.0.1:6107/index.json',
    reuseExistingServer: false,
  },
});
