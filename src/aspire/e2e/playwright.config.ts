import { defineConfig, devices } from '@playwright/test'
import { shop } from './support/shop.ts'

// Browser tests of the whole shop. They don't start it: TypeScriptTests.cs in MicroCommerce.E2ETests does, runs Playwright
// with this file, and removes the passwords and tokens from the evidence of a failed test before it keeps it.
//
// Test files run at the same time against that one shop, so each test makes its own Accounts and Products.
export default defineConfig({
  testDir: 'tests',
  forbidOnly: Boolean(process.env.CI),
  reporter: 'list',
  // A purchase waits for its email, which may take a minute.
  timeout: 120_000,
  expect: { timeout: 10_000 },
  use: {
    ...devices['Desktop Chrome'],
    baseURL: shop.webUrl,
    viewport: { width: 1280, height: 800 },
    actionTimeout: 10_000,
    navigationTimeout: 10_000,
    screenshot: 'only-on-failure',
    trace: 'retain-on-failure',
  },
})
