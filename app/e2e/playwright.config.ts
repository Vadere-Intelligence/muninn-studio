import { defineConfig } from '@playwright/test';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { runDir, runName } from './lib/env';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
runName();
const run = runDir();
/** Specs that keep big models on the graphics card for minutes. */
const GPU_HEAVY = /specs\/(26-erase|29-face-blur|32-video-erase)\.spec\.ts$/;

/**
 * One Playwright "project" per stage: `create` builds the base film (and tests the start screen and the analysis), then everything else
 * runs in parallel workers, each with its own profile, projects folder and app instance (the analysis cache is shared).
 */
export default defineConfig({
  testDir: path.join(__dirname, 'specs'),
  outputDir: path.join(run, '_pw'),
  timeout: 30 * 60 * 1000,
  expect: { timeout: 20000 },
  retries: 0,
  workers: Number(process.env.E2E_WORKERS ?? 3),
  fullyParallel: false,
  globalSetup: path.join(__dirname, 'global-setup.ts'),
  reporter: [['list'], ['html', { outputFolder: path.join(run, 'report'), open: 'never' }], ['json', { outputFile: path.join(run, 'results.json') }]],
  projects: [
    { name: 'create', testMatch: /specs\/00-.*\.spec\.ts$/ },
    { name: 'journeys', testMatch: /specs\/(?!00-)\d\d-.*\.spec\.ts$/, testIgnore: GPU_HEAVY, dependencies: ['create'] },
    // The journeys that load the big models (erase with Stable Diffusion, video erase, face blur) run one at a time: on an 8 GB card two of them
    // together run out of graphics memory, which says nothing about the app.
    { name: 'gpu', testMatch: GPU_HEAVY, dependencies: ['create'], workers: 1 },
  ],
});
