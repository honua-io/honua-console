import { defineConfig, devices } from '@playwright/test';

// Consume an installed stack (HONUA_GATE_STACK_URL); never boot a checkout or substitute a backend.
export default defineConfig({
  testDir: './installed',
  testMatch: 'journey.spec.ts',
  workers: 1,
  retries: 0,
  timeout: 20 * 60_000,
  expect: { timeout: 30_000 },
  forbidOnly: !!process.env.CI,
  reporter: [['list']],
  use: {
    ...devices['Desktop Chrome'],
    viewport: { width: 1280, height: 900 },
    actionTimeout: 30_000,
    // The journey types the operator's password and holds an API key. Never record transport, video or pixels.
    trace: 'off', video: 'off', screenshot: 'off',
  },
});
