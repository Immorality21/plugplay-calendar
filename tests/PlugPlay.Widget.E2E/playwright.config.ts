import { defineConfig, devices } from '@playwright/test';

export const API = 'http://localhost:5080';
const HARNESS = 'http://localhost:5173';
export const DEMO = 'http://localhost:5090';

/**
 * The widget against the real API, not against fixtures.
 *
 * Intercepting the three endpoints would run in a second and prove that the element's state
 * machine works, which the element could do while the API answers something else entirely.
 * The thing worth knowing is that a visitor on a page can get a row into the Bookings table,
 * so the suite pays for a database and a server to find out.
 */
export default defineConfig({
  testDir: './specs',
  globalSetup: './global-setup.ts',

  // One seeded salon shared by every test, and booking a slot removes it from the next
  // test's view. Serial is not a limitation here, it is the subject.
  workers: 1,
  fullyParallel: false,

  forbidOnly: !!process.env['CI'],
  retries: 0,
  timeout: 30_000,
  expect: { timeout: 10_000 },

  reporter: process.env['CI'] ? [['list']] : [['list'], ['html', { open: 'never' }]],

  use: {
    baseURL: HARNESS,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
  },

  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],

  webServer: [
    {
      // This is the invocation that compiles the API. Playwright has both servers answering
      // before it runs global setup, so the build has to happen here: a build started later
      // cannot replace an assembly that a running server already holds open.
      command: `dotnet run --project src/PlugPlay.Api --urls ${API}`,
      cwd: '../..',
      // Any development-only endpoint would do as a probe. This one is a plain 200 without
      // a publishable key, which the public endpoints are not.
      url: `${API}/openapi/v1.json`,
      env: { ASPNETCORE_ENVIRONMENT: 'Development' },
      reuseExistingServer: !process.env['CI'],
      timeout: 120_000,
      stdout: 'ignore',
      stderr: 'pipe',
    },
    {
      command: 'npm --prefix src/PlugPlay.Widget run dev',
      cwd: '../..',
      url: `${HARNESS}/demo/`,
      reuseExistingServer: !process.env['CI'],
      timeout: 60_000,
      stdout: 'ignore',
      stderr: 'pipe',
    },
    {
      // The phase 5 demo site. It serves the built bundle rather than Vite's module
      // graph, which is the only place two script tags on one page can be exercised:
      // document.currentScript is null for a module script, so the harness can only ever
      // carry one widget.
      command: `dotnet run --project src/PlugPlay.DemoSite --urls ${DEMO}`,
      cwd: '../..',
      url: DEMO,
      env: { ASPNETCORE_ENVIRONMENT: 'Development' },
      reuseExistingServer: !process.env['CI'],
      timeout: 120_000,
      stdout: 'ignore',
      stderr: 'pipe',
    },
  ],
});
