import { defineConfig } from '@playwright/test';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { runDir, runName } from '../lib/env';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
runName();

/**
 * UX walk: one long first-time journey through the app that only takes screenshots (light and dark, 1280×720 and 1920×1080) for a
 * design review. Not part of `npm run e2e`. Run: `npx playwright test -c e2e/walk/walk.config.ts` with `UX_WALK_OUT=<folder>`.
 */
export default defineConfig({
  testDir: __dirname,
  testMatch: /.*\.walk\.ts$/,
  outputDir: path.join(runDir(), '_pw-walk'),
  timeout: 90 * 60 * 1000,
  expect: { timeout: 20000 },
  retries: 0,
  workers: 1,
  globalSetup: path.join(__dirname, '..', 'global-setup.ts'),
  reporter: [['list']],
});
