import { randomBytes } from 'node:crypto';
import path from 'node:path';
import { defineConfig, devices } from '@playwright/test';
import {
  apiOrigin,
  connectionString,
  dotnetBuildEnvironment,
  dotnetRun,
  outputFolder,
  pageOrigin,
  pagePort,
  root,
} from './run.ts';

// The database's password, made once per run and kept in memory: the global setup reads it from this process's
// environment, and a worker that loads this file again inherits it. It is made here, and not in the global setup,
// because the API's environment below is read when this file loads. Upper, lower, digit and symbol, as SQL Server's
// password policy asks; 128 random bits.
process.env.E2E_SA_PASSWORD ??= `Pp1!${randomBytes(16).toString('hex')}`;

export default defineConfig({
  testDir: './tests',
  outputDir: outputFolder,
  // One worker, one test at a time: every request comes from this machine's address, which SPEC.md's rule R5 limits.
  workers: 1,
  fullyParallel: false,
  forbidOnly: !!process.env.CI,
  // The list names each test's steps too: a walk's views, and each one's check at 360 pixels.
  reporter: [['list', { printSteps: true }], ...(process.env.CI ? [['html', { open: 'never' }] as const] : [])],
  globalSetup: './global-setup.ts',
  globalTeardown: './global-teardown.ts',
  use: {
    baseURL: pageOrigin,
    trace: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: devices['Desktop Chrome'] }],
  // Playwright starts these before the global setup and stops them after the global teardown, so the API is up before
  // its database exists. The API connects only when a data route is read, and /health reads no database.
  webServer: [
    {
      name: 'api',
      command: `dotnet ${dotnetRun('src/PpaSettlement.Api').join(' ')} -- --urls ${apiOrigin}`,
      cwd: root,
      env: {
        ...dotnetBuildEnvironment,
        ASPNETCORE_ENVIRONMENT: 'Development',
        ConnectionStrings__Settlement: connectionString(process.env.E2E_SA_PASSWORD),
        Cors__PageOrigin: pageOrigin,
        // Playwright adds this process's environment to each server's. The API has its connection string, and the
        // page's server needs no password.
        E2E_SA_PASSWORD: '',
      },
      url: `${apiOrigin}/health`,
      // Long enough for a first build.
      timeout: 300_000,
      reuseExistingServer: false,
    },
    {
      name: 'page',
      command: `npm run build && npm run preview -- --port ${pagePort} --strictPort --host 127.0.0.1`,
      cwd: path.join(root, 'src', 'PpaSettlement.Web'),
      env: { VITE_API_ORIGIN: apiOrigin, E2E_SA_PASSWORD: '' },
      url: pageOrigin,
      timeout: 180_000,
      reuseExistingServer: false,
    },
  ],
});
