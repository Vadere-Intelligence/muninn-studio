// What a person feels while editing, measured on the real app (Playwright + Electron): the length slider with several photos selected, and the
// tabs of the big photo editor. For each interaction: time to the next frame, long tasks of the page, stalls of the main process (a desktop
// says «not responding» because of those) and how many WebGL previews were built.
// Usage: node app/scripts/perf-ui.mjs --open project.json [--out out/review/perf] [--tag after] [--select 12] [--profile]
// MUNINN_PERF_ELECTRON overrides the Electron binary (a container with its own one).
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { copyFileSync, mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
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
const selectCount = Number(opt('select', '12'));
const source = path.resolve(opt('open', ''));
const base = process.env.MUNINN_PERF_HOME ?? path.join(os.homedir(), '.cache', 'muninn-perf');
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });
const userData = mkdtempSync(path.join(base, 'ud-'));
// the edits of the run are saved to a copy next to the project (its photos may be relative paths)
const project = path.join(path.dirname(source), `perf-ui-${process.pid}.muninn.json`);
copyFileSync(source, project);

const app = await electron.launch({
  executablePath: process.env.MUNINN_PERF_ELECTRON ?? require('electron'),
  args: ['--no-sandbox', appDir],
  env: { ...process.env, MUNINN_USER_DATA: userData, MUNINN_APP_CACHE: opt('cache', path.join(base, 'app-cache')), MUNINN_PROJECTS: path.join(base, 'projects'), MUNINN_LIBRARY: path.join(userData, 'library.db'), MUNINN_LANG: 'es', MUNINN_DEBUG_HOOKS: '1' },
});
const page = await app.firstWindow();
page.on('pageerror', (e) => console.log(`[ui:error] ${e.message}`));
page.setDefaultTimeout(60000);
const perfLines = [];
page.on('console', (m) => m.text().startsWith('[perf]') && perfLines.push(m.text()));
await page.waitForLoadState('domcontentloaded');
await page.getByRole('button', { name: 'Empezar' }).click({ timeout: 6000 }).catch(() => undefined);
await app.evaluate(({ BrowserWindow }) => BrowserWindow.getAllWindows()[0].setContentSize(1920, 1080));
await app.evaluate(() => {
  // how late a 10 ms timer of the main process fires: while it is late the window does not answer the desktop
  globalThis.__stalls = [];
  let last = performance.now();
  setInterval(() => {
    const now = performance.now();
    globalThis.__stalls.push(now - last - 10);
    last = now;
  }, 10);
});
await page.evaluate(() => {
  window.__long = [];
  window.__contexts = 0;
  new PerformanceObserver((list) => list.getEntries().forEach((e) => window.__long.push(e.duration))).observe({ entryTypes: ['longtask'] });
  const get = HTMLCanvasElement.prototype.getContext;
  const seen = new WeakSet();
  HTMLCanvasElement.prototype.getContext = function (type, ...rest) {
    const c = get.call(this, type, ...rest);
    if (type === 'webgl2' && c && !seen.has(c)) {
      seen.add(c);
      window.__contexts++;
    }
    return c;
  };
});
const report = { tag, gpu: await app.evaluate(({ app: a }) => a.getGPUFeatureStatus()), phases: {} };
await app.evaluate(({ dialog }, p) => {
  dialog.showOpenDialog = async () => ({ canceled: false, filePaths: [p] });
}, project);

const stat = (list) => {
  const s = [...list].sort((a, b) => a - b);
  const at = (q) => Math.round(s[Math.min(s.length - 1, Math.floor(s.length * q))] ?? 0);
  return { n: s.length, median: at(0.5), p95: at(0.95), max: Math.round(s.at(-1) ?? 0) };
};
const cdp = args.includes('--profile') ? await page.context().newCDPSession(page) : null;
if (cdp) {
  await cdp.send('Profiler.enable');
}
/** Runs one interaction and keeps what it cost. */
async function phase(name, run) {
  await page.evaluate(() => {
    window.__long.length = 0;
    window.__contexts = 0;
  });
  await app.evaluate(() => {
    globalThis.__stalls.length = 0;
  });
  if (cdp) {
    await cdp.send('Profiler.start');
  }
  const t0 = performance.now();
  const extra = (await run()) ?? {};
  const wallMs = Math.round(performance.now() - t0);
  if (cdp) {
    const { profile } = await cdp.send('Profiler.stop');
    writeFileSync(path.join(outDir, `${tag}-${name}.cpuprofile`), JSON.stringify(profile));
  }
  // the browser tells about a long task a moment after it ends
  await page.waitForTimeout(120);
  const ui = await page.evaluate(() => ({ long: window.__long.slice(), contexts: window.__contexts }));
  const stalls = await app.evaluate(() => globalThis.__stalls.slice());
  report.phases[name] = { wallMs, ...extra, longTasks: ui.long.length, longestTaskMs: Math.round(Math.max(0, ...ui.long)), blockedMs: Math.round(ui.long.reduce((a, b) => a + b, 0)), webglPreviews: ui.contexts, mainStallMs: Math.round(Math.max(0, ...stalls)) };
  console.log(name, JSON.stringify(report.phases[name]));
}
const saved = async () => {
  await page.waitForTimeout(150);
  await page.getByRole('status').filter({ hasText: /^Guardado$/ }).waitFor({ timeout: 600000 });
};

await phase('open', async () => {
  await page.keyboard.press('Control+o');
  await page.getByLabel('Vista previa de la película').waitFor({ timeout: 1_800_000 });
  const readyMs = await page.evaluate(() => Math.round(performance.now()));
  await saved();
  return { readyMs };
});
await app.evaluate(({ BrowserWindow }) => BrowserWindow.getAllWindows()[0].setContentSize(1920, 1080));
await page.waitForTimeout(4000);

// ---- nothing happens: the editor at rest should cost nothing ----
await phase('idle', async () => {
  const frames = await page.evaluate(async () => {
    const t0 = performance.now();
    let n = 0;
    while (performance.now() - t0 < 2000) {
      await new Promise((r) => requestAnimationFrame(r));
      n++;
    }
    return n / 2;
  });
  return { fps: Math.round(frames) };
});

// ---- several photos, the length slider ----
const tiles = page.locator('[aria-label^="Escena "][aria-pressed]');
await tiles.nth(0).click();
await page.waitForTimeout(800);
await phase('selectRange', async () => {
  await tiles.nth(Math.min(selectCount, await tiles.count()) - 1).click({ modifiers: ['Shift'] });
});
const slider = page.getByRole('slider', { name: 'Duración' }).first();
/** Drags the thumb step by step and times each step from the event to the second frame after it. */
async function drag(fromEnd = false) {
  const track = await slider.evaluate((el) => {
    const r = el.parentElement.parentElement.getBoundingClientRect();
    const b = el.getBoundingClientRect();
    return { x: r.x, w: r.width, tx: b.x + b.width / 2, y: b.y + b.height / 2 };
  });
  await page.mouse.move(track.tx, track.y);
  await page.mouse.down();
  const steps = [];
  const shown = new Set();
  const goal = fromEnd ? track.x + track.w * 0.15 : track.x + track.w * 0.6;
  for (let i = 1; i <= 40; i++) {
    const t = performance.now();
    await page.mouse.move(track.tx + ((goal - track.tx) * i) / 40, track.y);
    shown.add(await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(() => r(document.querySelector('[role="slider"][aria-label="Duración"]')?.getAttribute('aria-valuenow')))))));
    steps.push(performance.now() - t);
  }
  const before = await slider.getAttribute('aria-valuenow');
  await page.mouse.up();
  await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
  const after = await slider.getAttribute('aria-valuenow');
  return { step: stat(steps), positions: shown.size, releasedAt: before, rightAfterRelease: after };
}
await phase('sliderDrag', () => drag());
await phase('sliderSettle', saved);
/** From letting go of the thumb to the film with the change being drawn. */
await phase('sliderApplied', async () => {
  const before = await page.evaluate(() => window.__muninn.duration());
  await drag(true);
  const t = performance.now();
  await page.waitForFunction((d) => window.__muninn && window.__muninn.duration() !== d && window.__muninn.stats().framesDrawn > 0, before, { polling: 16 });
  const appliedMs = Math.round(performance.now() - t);
  const noticed = (await page.getByTestId('working-overlay').count()) > 0;
  await saved();
  return { appliedMs, noticed };
});
await phase('sliderTwoDrags', async () => {
  await drag(true);
  const second = await drag();
  await saved();
  return second;
});
await phase('sliderKeys', async () => {
  await slider.focus();
  for (let i = 0; i < 10; i++) {
    await page.keyboard.press('ArrowRight');
    await page.waitForTimeout(60);
  }
  await saved();
});

// ---- the big photo editor ----
await page.keyboard.press('Escape');
await tiles.nth(2).click();
await page.waitForTimeout(800);
await phase('photoEditorOpen', async () => {
  await page.getByTestId('photo-editor-open').click();
  await page.getByTestId('photo-editor').waitFor();
  await page.waitForTimeout(3000);
});
const tab = async (name) => {
  const ms = await page.evaluate(async (label) => {
    const el = [...document.querySelectorAll('[data-testid="photo-editor"] [role="tab"]')].find((e) => e.textContent.trim() === label);
    const t0 = performance.now();
    el.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, button: 0 }));
    el.focus();
    await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
    return performance.now() - t0;
  }, name);
  await page.waitForTimeout(700);
  return ms;
};
/** Until every filter of the panel has its picture (nothing to wait for in builds without skeletons). */
const filled = () => page.waitForFunction(() => document.querySelectorAll('[data-testid="photo-editor"] [data-testid="skeleton"]').length === 0, null, { polling: 16, timeout: 60000 });
const tabs = await page.locator('[data-testid="photo-editor"] [role="tab"]').allTextContents();
for (const name of tabs.slice(1).concat(tabs[0])) {
  await phase(`tab:${name.trim()}`, async () => {
    const t = performance.now();
    const firstMs = Math.round(await tab(name.trim()));
    await filled();
    return { firstMs, filledWithinMs: Math.round(performance.now() - t) };
  });
}
await phase('tabRounds', async () => {
  const times = [];
  for (let round = 0; round < 3; round++) {
    for (const name of tabs.slice(1).concat(tabs[0])) {
      times.push(await tab(name.trim()));
    }
  }
  return { change: stat(times) };
});
await page.evaluate(() => new Promise((r) => requestAnimationFrame(r)));
const png = await app.evaluate(async ({ BrowserWindow }) => (await BrowserWindow.getAllWindows()[0].webContents.capturePage()).toPNG().toString('base64')).catch(() => null);
if (png) {
  writeFileSync(path.join(outDir, `${tag}-photo-editor.png`), Buffer.from(png, 'base64'));
}
report.server = perfLines;
writeFileSync(path.join(outDir, `${tag}-ui.json`), JSON.stringify(report, null, 2));
await app.close();
