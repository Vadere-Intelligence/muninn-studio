// Drives the real app (Playwright + Electron) on a project with thousands of scenes and measures what the user feels:
// time until the editor is ready, DOM size of the storyboard, scrolling, selection, range selection, drag-and-drop, memory.
// Usage: node app/scripts/perf-scale.mjs --open project.json [--out out/review/perf] [--tag after] [--cache DIR]
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const repo = path.resolve(appDir, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const outDir = path.resolve(repo, opt('out', 'out/review/perf'));
const tag = opt('tag', 'run');
const openPath = path.resolve(opt('open', ''));
const cacheDir = opt('cache', path.join(os.homedir(), '.cache', 'muninn-perf', 'app-cache'));
const base = path.join(os.homedir(), '.cache', 'muninn-perf');
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });
const userData = mkdtempSync(path.join(base, 'ud-'));
const report = { tag, project: openPath };

const t0 = Date.now();
const app = await electron.launch({
  executablePath: require('electron'),
  args: ['--no-sandbox', appDir],
  env: { ...process.env, MUNINN_USER_DATA: userData, MUNINN_APP_CACHE: cacheDir, MUNINN_PROJECTS: path.join(base, 'projects') },
});
const page = await app.firstWindow();
page.on('pageerror', (e) => console.log(`[ui:error] ${e.message}`));
page.setDefaultTimeout(30000);
await page.waitForLoadState('domcontentloaded');
report.windowMs = Date.now() - t0;
await page.getByRole('button', { name: 'Empezar' }).click({ timeout: 6000 }).catch(() => undefined);
report.firstScreenMs = Date.now() - t0;

await app.evaluate(({ BrowserWindow }) => BrowserWindow.getAllWindows()[0].setContentSize(1920, 1080));
await page.evaluate(() => {
  document.documentElement.dataset.theme = 'dark';
  window.__longTasks = [];
  try {
    new PerformanceObserver((list) => {
      for (const e of list.getEntries()) {
        window.__longTasks.push(Math.round(e.duration));
      }
    }).observe({ entryTypes: ['longtask'] });
  } catch {
    // not supported: no long task numbers
  }
});
await app.evaluate(({ dialog }, p) => {
  dialog.showOpenDialog = async () => ({ canceled: false, filePaths: [p] });
}, openPath);

// page.screenshot hangs on this Electron (GPU compositor); capturePage of the window works.
const shot = async (file) => {
  for (let attempt = 0; attempt < 6; attempt++) {
    try {
      const b64 = await app.evaluate(async ({ BrowserWindow }) => (await BrowserWindow.getAllWindows()[0].webContents.capturePage()).toPNG().toString('base64'));
      writeFileSync(file, Buffer.from(b64, 'base64'));
      return;
    } catch {
      await page.waitForTimeout(800);
    }
  }
};
const metrics = () => app.evaluate(({ app: a }) => a.getAppMetrics().map((m) => ({ type: m.type, mb: Math.round(m.memory.workingSetSize / 1024) })));
const sumMb = (list) => list.reduce((a, m) => a + m.mb, 0);

const tOpen = Date.now();
await page.keyboard.press('Control+o');
await page.getByLabel('Vista previa de la película').waitFor({ timeout: 1_800_000 });
report.editorReadyMs = Date.now() - tOpen;
console.log(`editor ready in ${(report.editorReadyMs / 1000).toFixed(1)} s`);
await page.getByRole('status').filter({ hasText: 'Guardado' }).waitFor({ timeout: 600000 }).catch(() => undefined);
await page.waitForTimeout(1500);
report.settledMs = Date.now() - tOpen;
report.film = await page.evaluate(() => ({ duration: window.__muninn.duration() }));
// the window can come back at another size when the editor opens: set the size again before measuring and taking screenshots
await app.evaluate(({ BrowserWindow }) => BrowserWindow.getAllWindows()[0].setContentSize(1920, 1080));
await page.waitForTimeout(800);
const tiles = page.locator('[aria-label^="Escena "][aria-pressed]');
report.mountedTiles = await tiles.count();
report.totalScenes = await page.evaluate(() => {
  const el = document.querySelector('[aria-label="Escenas de la película"]');
  return el ? Math.round(el.scrollWidth / 144) : 0;
});
report.domNodes = await page.evaluate(() => document.querySelectorAll('*').length);
console.log('mounted scene cards', report.mountedTiles, 'of about', report.totalScenes, '; DOM nodes', report.domNodes);
const afterOpen = await metrics();
report.memoryAfterOpenMb = sumMb(afterOpen);
await shot(path.join(outDir, `${tag}-01-editor-1920x1080.png`));

// ---- scrolling the storyboard: frame times while it is scrolled across the whole film ----
report.scroll = await page.evaluate(async () => {
  const el = document.querySelector('[aria-label="Escenas de la película"]');
  const total = el.scrollWidth - el.clientWidth;
  const frames = [];
  let last = performance.now();
  const steps = 120;
  for (let i = 1; i <= steps; i++) {
    el.scrollLeft = (total * i) / steps;
    await new Promise((r) => requestAnimationFrame(r));
    const now = performance.now();
    frames.push(now - last);
    last = now;
  }
  frames.sort((a, b) => a - b);
  return { frames: frames.length, medianMs: +frames[Math.floor(frames.length / 2)].toFixed(1), p95Ms: +frames[Math.floor(frames.length * 0.95)].toFixed(1), maxMs: +frames[frames.length - 1].toFixed(1), mountedAtEnd: document.querySelectorAll('[aria-label^="Escena "][aria-pressed]').length };
});
console.log('scroll', JSON.stringify(report.scroll));
await page.waitForTimeout(800);
await shot(path.join(outDir, `${tag}-02-scrolled-end-1920x1080.png`));
await page.evaluate(() => {
  const el = document.querySelector('[aria-label="Escenas de la película"]');
  el.scrollLeft = el.scrollWidth / 2;
});
await page.waitForTimeout(800);
await shot(path.join(outDir, `${tag}-03-scrolled-middle-1920x1080.png`));

// ---- selection ----
const timeAction = async (label, fn) => {
  const start = performance.now();
  await fn();
  await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
  const ms = Math.round(performance.now() - start);
  report[label] = ms;
  console.log(label, ms, 'ms');
};
await timeAction('selectOneMs', async () => {
  await tiles.nth(Math.floor(report.mountedTiles / 2)).click();
});
await page.waitForTimeout(500);
await shot(path.join(outDir, `${tag}-04-selected-1920x1080.png`));
await timeAction('ctrlSelectMs', async () => {
  await tiles.nth(Math.floor(report.mountedTiles / 2) + 3).click({ modifiers: ['Control'] });
});
await timeAction('shiftRangeMs', async () => {
  await tiles.nth(Math.floor(report.mountedTiles / 2) + 12).click({ modifiers: ['Shift'] });
});

// ---- drag one card two places to the right and check the order really changed ----
const orderOf = () => page.evaluate(() => [...document.querySelectorAll('[aria-label^="Escena "][aria-pressed] img')].slice(0, 16).map((e) => e.getAttribute('src') ?? ''));
const before = await orderOf();
const card = tiles.nth(Math.floor(report.mountedTiles / 2) + 1);
const box = await card.boundingBox();
if (box) {
  const startMs = Date.now();
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  for (let i = 1; i <= 12; i++) {
    await page.mouse.move(box.x + box.width / 2 + i * 24, box.y + box.height / 2, { steps: 2 });
  }
  await page.mouse.up();
  report.dragMs = Date.now() - startMs;
  await page.waitForTimeout(600);
  report.dragChangedOrder = JSON.stringify(before) !== JSON.stringify(await orderOf());
  console.log('drag', report.dragMs, 'ms, order changed:', report.dragChangedOrder);
}
await page.getByRole('status').filter({ hasText: 'Guardado' }).waitFor({ timeout: 600000 }).catch(() => undefined);
report.afterDragSettledMs = Date.now() - tOpen;

// ---- undo / redo ----
await timeAction('undoMs', async () => {
  await page.keyboard.press('Control+z');
});
await page.getByRole('status').filter({ hasText: 'Guardado' }).waitFor({ timeout: 600000 }).catch(() => undefined);
report.afterUndoSettledMs = Date.now() - tOpen;

report.longTasksMs = await page.evaluate(() => window.__longTasks.slice().sort((a, b) => b - a).slice(0, 10));
report.memoryFinalMb = sumMb(await metrics());
report.processes = await metrics();
console.log('memory', report.memoryAfterOpenMb, '->', report.memoryFinalMb, 'MB; longest tasks', report.longTasksMs.join(', '));
writeFileSync(path.join(outDir, `${tag}-report.json`), JSON.stringify(report, null, 2));
await app.close();
