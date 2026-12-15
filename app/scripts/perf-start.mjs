// How long Muninn takes from its launch until the first screen has the engine's answer. Starts each build several times, in turns.
// Usage: node app/scripts/perf-start.mjs --apps <app folder>[,<another build>] [--times 5] [--out folder] [--tag name]
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const apps = opt('apps', path.resolve(import.meta.dirname, '..')).split(',');
const base = process.env.MUNINN_PERF_HOME ?? os.tmpdir();
const runs = Object.fromEntries(apps.map((a) => [a, []]));
for (let i = 0; i < Number(opt('times', '5')); i++) {
  for (const dir of apps) {
    const userData = mkdtempSync(path.join(base, 'start-'));
    const t0 = performance.now();
    const app = await electron.launch({
      executablePath: process.env.MUNINN_PERF_ELECTRON ?? createRequire(import.meta.url)('electron'),
      args: ['--no-sandbox', dir],
      env: { ...process.env, MUNINN_USER_DATA: userData, MUNINN_APP_CACHE: path.join(base, 'app-cache'), MUNINN_LIBRARY: path.join(userData, 'library.db'), MUNINN_LANG: 'es' },
    });
    const page = await app.firstWindow();
    const windowMs = performance.now() - t0;
    // the check screen has its list, or the start screen is there
    await page.waitForFunction(() => /Ver detalles|Detalles|Crear película/.test(document.body?.textContent ?? ''), null, { polling: 'raf', timeout: 60000 });
    runs[dir].push({ windowMs: Math.round(windowMs), readyMs: Math.round(performance.now() - t0), firstPaintMs: await page.evaluate(() => Math.round(performance.getEntriesByName('first-contentful-paint')[0]?.startTime ?? 0)) });
    await app.close();
    rmSync(userData, { recursive: true, force: true });
  }
}
const median = (list) => [...list].sort((a, b) => a - b)[Math.floor(list.length / 2)];
const result = Object.entries(runs).map(([dir, list]) => ({ app: dir, readyMs: median(list.map((r) => r.readyMs)), windowMs: median(list.map((r) => r.windowMs)), firstPaintMs: median(list.map((r) => r.firstPaintMs)), runs: list }));
console.log(JSON.stringify(result, null, 1));
if (opt('out', null)) {
  writeFileSync(path.join(opt('out'), `${opt('tag', 'run')}-start.json`), JSON.stringify(result, null, 2));
}
