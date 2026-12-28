import { defineConfig, devices } from '@playwright/test'

// The app under test: the production Docker image in CI (see the "E2E" job in ci.yml), or any
// running copy locally, e.g. BASE_URL=http://localhost:5173 for the Vite dev server.
const baseURL = process.env.BASE_URL ?? 'http://127.0.0.1:18080'

export default defineConfig({
  testDir: './tests',
  // One worker: every browser shares one IP, like a family on one Wi-Fi, and the app's real rate
  // limits (10 new parties or logins a minute, 60 wrong room codes) apply. Keep the suite inside them.
  workers: 1,
  fullyParallel: false,
  retries: process.env.CI ? 1 : 0,
  forbidOnly: !!process.env.CI,
  timeout: 90_000,
  expect: { timeout: 15_000 },
  reporter: process.env.CI ? [['list'], ['html', { open: 'never' }], ['github']] : [['list']],
  use: {
    baseURL,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
})
