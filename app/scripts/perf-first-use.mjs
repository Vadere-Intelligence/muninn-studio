// The first use of what the graphics card has to prepare (issue #45), in an app just opened: the first drag of a slider and the 27 small pictures of the
// transitions; and, with them, the two times that must not be lost: the length of 20 photos and the «Aspecto» tab of the big photo editor.
// Usage: node app/scripts/perf-first-use.mjs --open project.json [--host electron|chromium] [--out dir] [--tag name] [--part drag|transitions]
// MUNINN_PERF_APP is the app folder to measure (as in perf-lib.mjs). `chromium` is the page without Electron: see perf-bridge.mjs.
// One run opens the app once and measures one part, so nothing is compiled beforehand. To compare versions: perf-compare.mjs.
import { copyFileSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';

const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const part = opt('part', 'drag');
const host = opt('host', 'electron');

/** The app in its own window, through perf-lib.mjs (which reads the same options). */
async function electronHost() {
  const lib = await import('./perf-lib.mjs');
  const version = await lib.app.evaluate(() => process.versions.chrome);
  return { page: lib.page, version, open: lib.openProject, close: () => lib.finish(`first-use-${part}`) };
}

/** The same page in a Chromium without a window. */
async function chromiumHost() {
  const { launchBridge } = await import('./perf-bridge.mjs');
  const root = path.resolve(process.env.MUNINN_PERF_APP ?? path.join(import.meta.dirname, '..'), '..');
  const source = path.resolve(opt('open'));
  const copy = path.join(path.dirname(source), `${path.basename(mkdtempSync(path.join(path.dirname(source), 'perf-first-')))}`);
  const project = `${copy}.muninn.json`;
  copyFileSync(source, project);
  const bridge = await launchBridge({ root, cache: path.resolve(opt('cache')), project });
  bridge.page.setDefaultTimeout(60000);
  bridge.page.on('pageerror', (e) => console.error(`[ui:error] ${e.message}`));
  return {
    page: bridge.page,
    version: bridge.version,
    open: async () => {
      await bridge.page.getByRole('button', { name: 'Empezar' }).click({ timeout: 3000 }).catch(() => undefined);
      await bridge.page.keyboard.press('Control+o');
      await bridge.page.getByLabel('Vista previa de la película').waitFor({ timeout: 1_800_000 });
      await bridge.page.waitForTimeout(150);
      await bridge.page.getByRole('status').filter({ hasText: /^Guardado$/ }).waitFor({ timeout: 600000 });
    },
    close: async () => {
      await bridge.close();
      rmSync(project, { force: true });
      rmSync(copy, { recursive: true, force: true });
    },
  };
}

const { page, version, open, close } = await (host === 'chromium' ? chromiumHost() : electronHost());
const report = { tag: opt('tag', 'run'), part, host, chromium: version };
const at = (list, q) => {
  const s = [...list].sort((a, b) => a - b);
  return Math.round(s[Math.min(s.length - 1, Math.floor(s.length * q))] ?? 0);
};

await page.evaluate(() => {
  window.__longTasks = [];
  new PerformanceObserver((list) => list.getEntries().forEach((e) => window.__longTasks.push(e.duration))).observe({ entryTypes: ['longtask'] });
  // when each small canvas got its first picture, without reading it back (reading stops the page until the card is done, and would be measured too)
  window.__painted = new Map();
  const draw = CanvasRenderingContext2D.prototype.drawImage;
  CanvasRenderingContext2D.prototype.drawImage = function (...rest) {
    draw.apply(this, rest);
    if (this.canvas instanceof HTMLCanvasElement && this.canvas.isConnected && !window.__painted.has(this.canvas)) {
      window.__painted.set(this.canvas, performance.now());
    }
  };
});
report.gpu = await page.evaluate(() => {
  const gl = document.createElement('canvas').getContext('webgl2');
  const info = gl.getExtension('WEBGL_debug_renderer_info');
  const name = gl.getParameter(info.UNMASKED_RENDERER_WEBGL);
  gl.getExtension('WEBGL_lose_context').loseContext();
  return name;
});
/** Long tasks since the last call. */
const blocked = async () => {
  await page.waitForTimeout(120);
  const list = await page.evaluate(() => window.__longTasks.splice(0));
  return { blockedMs: Math.round(list.reduce((a, b) => a + b, 0)), longestTaskMs: Math.round(Math.max(0, ...list)) };
};

await open();
await page.waitForTimeout(4000);
// opening has its own stop without a graphics card (the first picture compiles the shader of the photos): it is over once the window has drawn for two
// seconds without a pause
await page.evaluate(async () => {
  let last = performance.now();
  let quiet = last;
  while (last - quiet < 2000) {
    await new Promise((r) => requestAnimationFrame(r));
    const now = performance.now();
    quiet = now - last > 250 ? now : quiet;
    last = now;
  }
});
const tiles = page.locator('[aria-label^="Escena "][aria-pressed]');

/** Drags the length thumb in 40 steps; each is timed from the event to the second frame after it. */
async function drag(share) {
  const slider = page.getByRole('slider', { name: 'Duración' }).first();
  const track = await slider.evaluate((el) => {
    const r = el.parentElement.parentElement.getBoundingClientRect();
    const b = el.getBoundingClientRect();
    return { x: r.x, w: r.width, tx: b.x + b.width / 2, y: b.y + b.height / 2 };
  });
  await page.mouse.move(track.tx, track.y);
  await page.mouse.down();
  const steps = [];
  for (let i = 1; i <= 40; i++) {
    const t = performance.now();
    await page.mouse.move(track.tx + ((track.x + track.w * share - track.tx) * i) / 40, track.y);
    await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
    steps.push(performance.now() - t);
  }
  return { median: at(steps, 0.5), p95: at(steps, 0.95), max: Math.round(Math.max(...steps)), total: Math.round(steps.reduce((a, b) => a + b, 0)) };
}
/** From letting go of the thumb to the film with the change being drawn. */
async function release() {
  const before = await page.evaluate(() => window.__muninn.duration());
  const t = performance.now();
  await page.mouse.up();
  await page.waitForFunction((d) => window.__muninn && window.__muninn.duration() !== d && window.__muninn.stats().framesDrawn > 0, before, { polling: 16 });
  const ms = Math.round(performance.now() - t);
  await page.waitForTimeout(150);
  await page.getByRole('status').filter({ hasText: /^Guardado$/ }).waitFor({ timeout: 600000 });
  return ms;
}

if (part === 'drag') {
  await tiles.nth(0).click();
  await page.waitForTimeout(800);
  await blocked();
  // until every filter of the panel has its picture, timed in the page while the drag goes on
  const filters = page.evaluate(async () => {
    const t0 = performance.now();
    window.__painted.clear();
    const list = () => [...document.querySelectorAll('aside button[aria-pressed] canvas')];
    while ((list().length < 5 || list().some((c) => !window.__painted.has(c))) && performance.now() - t0 < 90000) {
      await new Promise((r) => setTimeout(r, 30));
    }
    return { count: list().length, ms: Math.round(performance.now() - t0) };
  });
  const t = performance.now();
  await tiles.nth(19).click({ modifiers: ['Shift'] });
  report.selectMs = Math.round(performance.now() - t);
  report.firstDrag = await drag(0.6);
  // from choosing the photos to the last step of the drag: a window that stops before the drag is not a faster drag
  report.selectAndDragMs = Math.round(performance.now() - t);
  Object.assign(report.firstDrag, await blocked());
  await release();
  report.filters = await filters;
  await page.waitForTimeout(1000);
  report.secondDrag = await drag(0.15);
  report.lengthAppliedMs = await release();
  // ---- the tab of the filters in the big photo editor ----
  await page.keyboard.press('Escape');
  await tiles.nth(2).click();
  await page.waitForTimeout(800);
  await page.getByTestId('photo-editor-open').click();
  await page.getByTestId('photo-editor').waitFor();
  await page.waitForTimeout(3000);
  report.lookTabMs = await page.evaluate(async () => {
    const el = [...document.querySelectorAll('[data-testid="photo-editor"] [role="tab"]')].find((e) => e.textContent.trim() === 'Aspecto');
    const t0 = performance.now();
    el.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, button: 0 }));
    el.focus();
    await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
    return Math.round(performance.now() - t0);
  });
} else {
  const chip = page.locator('[data-stop^="chip:c"]').first();
  await chip.scrollIntoViewIfNeeded();
  await blocked();
  // the watch starts in the page, with the press itself (Playwright takes its time before it presses)
  const watch = chip.evaluate(async (el) => {
    await new Promise((r) => el.addEventListener('pointerup', r, { once: true, capture: true }));
    const frame = () => new Promise((r) => requestAnimationFrame(r));
    window.__painted.clear();
    const t0 = performance.now();
    let last = t0;
    let longestFrameMs = 0;
    const tick = async () => {
      await frame();
      longestFrameMs = Math.max(longestFrameMs, performance.now() - last);
      last = performance.now();
    };
    while (!document.querySelector('[data-transition]')) {
      await tick();
    }
    const listMs = performance.now() - t0;
    const canvases = () => [...document.querySelectorAll('[data-transition] canvas')];
    while (canvases().some((c) => !window.__painted.has(c)) && performance.now() - t0 < 60000) {
      await tick();
    }
    const list = canvases();
    const times = list.map((c) => (window.__painted.get(c) ?? Infinity) - t0);
    // the older build copies pictures the card has not drawn yet: they are there once they can be read
    list.at(-1)?.getContext('2d').getImageData(0, 0, 1, 1);
    const allMs = performance.now() - t0;
    await tick();
    return { tiles: list.length, listMs: Math.round(listMs), firstMs: Math.round(Math.min(...times)), allMs: Math.round(allMs), longestFrameMs: Math.round(longestFrameMs), missing: times.filter((x) => x === Infinity).length };
  });
  await page.waitForTimeout(200);
  await chip.click();
  report.transitions = await watch;
  Object.assign(report.transitions, await blocked());
}
const out = path.resolve(opt('out', 'out/review/perf'));
mkdirSync(out, { recursive: true });
writeFileSync(path.join(out, `${report.tag}-first-use-${part}-result.json`), JSON.stringify(report, null, 2));
console.log(JSON.stringify(report));
await close();
