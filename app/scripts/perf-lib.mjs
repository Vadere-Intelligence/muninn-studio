// The real app (Playwright + Electron) with what is needed to measure what a person feels: for each interaction, the time until it shows, long
// tasks of the page, stalls of the main process (a desktop says «not responding» because of those) and how many WebGL previews were built.
// Importing it launches the app. Options of every script: [--open project.json] [--out dir] [--tag name] [--cache dir] [--profile]
// MUNINN_PERF_ELECTRON overrides the Electron binary (a container with its own one); MUNINN_PERF_APP, the app folder to measure.
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { copyFileSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repo = path.resolve(here, '..', '..');
/** The app to measure: this repo's build, or another one (an older build, to compare with the same script). */
const appDir = path.resolve(process.env.MUNINN_PERF_APP ?? path.join(here, '..'));
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
export const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
export const outDir = path.resolve(repo, opt('out', 'out/review/perf'));
export const tag = opt('tag', 'run');
const source = opt('open', null);
const base = process.env.MUNINN_PERF_HOME ?? path.join(os.homedir(), '.cache', 'muninn-perf');
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });
const userData = mkdtempSync(path.join(base, 'ud-'));
// the edits of the run are saved to a copy next to the project (its photos may be relative paths)
// (named after the run's own folder: the process number is the same in every container, and a copy in use is locked)
export const project = source ? path.join(path.dirname(path.resolve(source)), `perf-ui-${path.basename(userData)}.muninn.json`) : null;
if (project) {
  copyFileSync(path.resolve(source), project);
}

export const app = await electron.launch({
  executablePath: process.env.MUNINN_PERF_ELECTRON ?? require('electron'),
  args: ['--no-sandbox', appDir],
  env: { ...process.env, MUNINN_USER_DATA: userData, MUNINN_APP_CACHE: opt('cache', path.join(base, 'app-cache')), MUNINN_PROJECTS: path.join(base, 'projects'), MUNINN_LIBRARY: path.join(userData, 'library.db'), MUNINN_LANG: 'es', MUNINN_DEBUG_HOOKS: '1' },
});
export const page = await app.firstWindow();
page.on('pageerror', (e) => console.log(`[ui:error] ${e.message}`));
page.setDefaultTimeout(60000);
export const perfLines = [];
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
export const report = { tag, gpu: await app.evaluate(({ app: a }) => a.getGPUFeatureStatus()), phases: {} };
/** What the «open» dialogs of the system answer from now on. */
export const answerOpenDialog = (...files) =>
  app.evaluate(({ dialog }, p) => {
    dialog.showOpenDialog = async () => ({ canceled: false, filePaths: p });
  }, files);
if (project) {
  await answerOpenDialog(project);
}

/** Median, 95th percentile and maximum of a list of times. */
export const stat = (list) => {
  const s = [...list].sort((a, b) => a - b);
  const at = (q) => Math.round(s[Math.min(s.length - 1, Math.floor(s.length * q))] ?? 0);
  return { n: s.length, median: at(0.5), p95: at(0.95), max: Math.round(s.at(-1) ?? 0) };
};
const cdp = args.includes('--profile') ? await page.context().newCDPSession(page) : null;
if (cdp) {
  await cdp.send('Profiler.enable');
}
/** Runs one interaction and keeps what it cost. */
export async function phase(name, run) {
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
/** The film is saved (it includes mixing the music again). */
export const saved = async () => {
  await page.waitForTimeout(150);
  await page.getByRole('status').filter({ hasText: /^Guardado$/ }).waitFor({ timeout: 600000 });
};

/** Opens the project of --open from the start screen and waits for its preview. */
export async function openProject() {
  await page.keyboard.press('Control+o');
  await page.getByLabel('Vista previa de la película').waitFor({ timeout: 1_800_000 });
  const readyMs = await page.evaluate(() => Math.round(performance.now()));
  await saved();
  await app.evaluate(({ BrowserWindow }) => BrowserWindow.getAllWindows()[0].setContentSize(1920, 1080));
  return { readyMs };
}

/** Milliseconds from `act` until `there` (a locator) is on screen. */
export async function until(act, there) {
  const t = performance.now();
  await act();
  await there.waitFor();
  return Math.round(performance.now() - t);
}

/** A picture of the window. */
export async function shot(name) {
  await page.evaluate(() => new Promise((r) => requestAnimationFrame(r)));
  const png = await app.evaluate(async ({ BrowserWindow }) => (await BrowserWindow.getAllWindows()[0].webContents.capturePage()).toPNG().toString('base64')).catch(() => null);
  if (png) {
    writeFileSync(path.join(outDir, `${tag}-${name}.png`), Buffer.from(png, 'base64'));
  }
}

/** Writes the numbers (<out>/<tag>-<name>.json), closes the app and removes what the run left behind. */
export async function finish(name) {
  report.server = perfLines;
  writeFileSync(path.join(outDir, `${tag}-${name}.json`), JSON.stringify(report, null, 2));
  await app.close();
  rmSync(userData, { recursive: true, force: true });
  if (project) {
    rmSync(project, { force: true });
  }
}
