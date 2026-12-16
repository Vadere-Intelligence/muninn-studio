// A very big photo in the big photo editor and in «Borrar objetos»: how much of its real detail is seen at 100 %, how long it takes, how smooth zooming,
// moving and painting are meanwhile, and the memory of every process.
// Usage: node app/scripts/perf-big-photo.mjs --photo photo.jpg --cache dir [--host electron|chromium] [--out dir] [--tag name] [--keep]
// The photo is one of make-big-photo.mjs (the detail is told by its lines of one pixel). MUNINN_PERF_APP is the app folder to measure (as in
// perf-lib.mjs); `chromium` is the page without Electron, with the graphics card of a Mac (perf-bridge.mjs). It works on older builds too.
// --settle ms is how long it waits after opening the editor and after the first zoom (3000; without a graphics card give it some more).
// The cache is emptied first (unless --keep): the first zoom into a photo is the slow one.
import { execFile, spawn } from 'node:child_process';
import { copyFileSync, mkdirSync, mkdtempSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { PATCHES, CELL } from './make-big-photo.mjs';

const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const host = opt('host', 'electron');
const root = path.resolve(process.env.MUNINN_PERF_APP ?? path.join(import.meta.dirname, '..'), '..');
const cache = path.resolve(opt('cache'));
const outDir = path.resolve(opt('out', 'out/review/perf'));
const tag = opt('tag', 'run');
const photo = path.resolve(opt('photo'));
if (!args.includes('--keep')) {
  rmSync(cache, { recursive: true, force: true });
}
mkdirSync(cache, { recursive: true });
mkdirSync(outDir, { recursive: true });
const work = mkdtempSync(path.join(os.tmpdir(), 'muninn-big-photo-'));
const media = path.join(work, 'photos');
mkdirSync(media);
const inside = path.join(media, path.basename(photo));
try {
  symlinkSync(photo, inside);
} catch {
  copyFileSync(photo, inside);
}

/** A film with the photo alone, made by the server of the build being measured. */
async function makeProject() {
  const child = spawn(process.env.MUNINN_DOTNET ?? 'dotnet', [path.join(root, 'src/Muninn.Server/bin/Release/net10.0/muninn-server.dll'), '--cache', cache], { stdio: ['pipe', 'pipe', 'ignore'], env: { ...process.env, MUNINN_APP_CACHE: cache } });
  const waiting = new Map();
  let rest = '';
  child.stdout.setEncoding('utf8').on('data', (text) => {
    const lines = (rest + text).split('\n');
    rest = lines.pop();
    for (const m of lines.filter(Boolean).map((l) => JSON.parse(l))) {
      waiting.get(m.id)?.(m);
    }
  });
  let id = 0;
  const call = (method, params) =>
    new Promise((resolve, reject) => {
      waiting.set(++id, (m) => (m.error ? reject(new Error(m.error.message)) : resolve(m.result)));
      child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n');
    });
  const { project } = await call('project.blank', { mediaFolder: media, name: 'Foto grande', useAi: false });
  const file = path.join(work, 'foto.muninn.json');
  await call('project.save', { path: file, project });
  child.kill();
  return file;
}
const project = await makeProject();

async function electronHost() {
  process.argv.push('--open', project);
  const lib = await import('./perf-lib.mjs');
  await lib.app.evaluate(({ ipcMain }) => {
    const real = ipcMain._invokeHandlers.get('rpc:call');
    ipcMain.removeHandler('rpc:call');
    ipcMain.handle('rpc:call', (event, method, params, id) => (method === 'erase.info' ? { fill: true, select: true, high: false, people: false } : real(event, method, params, id)));
  });
  return {
    page: lib.page,
    open: lib.openProject,
    root: process.pid,
    picture: (clip) => lib.app.evaluate(async ({ BrowserWindow }, r) => (await BrowserWindow.getAllWindows()[0].webContents.capturePage(r)).toPNG().toString('base64'), clip),
    close: () => lib.finish('big-photo-lib'),
  };
}

async function chromiumHost() {
  const { launchBridge } = await import('./perf-bridge.mjs');
  const bridge = await launchBridge({ root, cache, project });
  const { page } = bridge;
  page.setDefaultTimeout(60000);
  page.on('pageerror', (e) => console.log(`[ui:error] ${e.message}`));
  await page.evaluate(() => {
    const real = window.muninn.call;
    window.muninn.call = (method, params, id) => (method === 'erase.info' ? Promise.resolve({ fill: true, select: true, high: false, people: false }) : real(method, params, id));
  });
  return {
    page,
    open: async () => {
      await page.getByRole('button', { name: 'Empezar' }).click({ timeout: 3000 }).catch(() => undefined);
      await page.keyboard.press('Control+o');
      await page.getByLabel('Vista previa de la película').waitFor({ timeout: 1_800_000 });
    },
    root: process.pid,
    picture: async (clip) => (await page.screenshot({ clip })).toString('base64'),
    close: bridge.close,
  };
}

// ---- memory: the most every kind of process of this run has taken, asked five times a second ----
const peak = {};
let now = {};
const kindOf = (command) => (/--type=renderer/.test(command) ? 'page' : /--type=gpu-process/.test(command) ? 'card' : /muninn-server/.test(command) ? 'engine' : null);
const sample = () =>
  new Promise((resolve) => {
    execFile('ps', ['-axww', '-o', 'pid=,ppid=,rss=,command='], { maxBuffer: 1e8 }, (error, text) => {
      if (!error) {
        const rows = text.split('\n').map((l) => /^\s*(\d+)\s+(\d+)\s+(\d+)\s+(.*)$/.exec(l)).filter(Boolean).map((m) => ({ pid: +m[1], ppid: +m[2], rss: +m[3], command: m[4] }));
        const mine = new Set([process.pid]);
        for (let more = true; more; ) {
          more = false;
          for (const r of rows) {
            if (!mine.has(r.pid) && mine.has(r.ppid)) {
              mine.add(r.pid);
              more = true;
            }
          }
        }
        now = {};
        for (const r of rows) {
          const kind = mine.has(r.pid) ? kindOf(r.command) : null;
          if (kind) {
            now[kind] = (now[kind] ?? 0) + r.rss / 1024;
          }
        }
        for (const [kind, mb] of Object.entries(now)) {
          peak[kind] = Math.max(peak[kind] ?? 0, Math.round(mb));
        }
      }
      resolve();
    });
  });
let sampling = true;
const watching = (async () => {
  while (sampling) {
    await sample();
    await new Promise((r) => setTimeout(r, 200));
  }
})();
const memory = async () => {
  await sample();
  const at = Object.fromEntries(Object.entries(now).map(([k, v]) => [k, Math.round(v)]));
  const most = { ...peak };
  Object.keys(peak).forEach((k) => delete peak[k]);
  return { atEndMb: at, peakMb: most };
};

const { page, open, picture, close } = await (host === 'chromium' ? chromiumHost() : electronHost());
const report = { tag, host, photo: path.basename(photo), cores: os.cpus().length };
report.card = await page.evaluate(() => {
  const gl = document.createElement('canvas').getContext('webgl2');
  const info = gl.getExtension('WEBGL_debug_renderer_info');
  const name = `${gl.getParameter(info.UNMASKED_RENDERER_WEBGL)}, textures up to ${gl.getParameter(gl.MAX_TEXTURE_SIZE)}`;
  gl.getExtension('WEBGL_lose_context').loseContext();
  return name;
});
const note = (name, value) => {
  report[name] = value;
  console.log(name, JSON.stringify(value));
};
await page.evaluate(() => {
  window.__long = [];
  new PerformanceObserver((list) => list.getEntries().forEach((e) => window.__long.push(e.duration))).observe({ entryTypes: ['longtask'] });
});

/** Runs `act` and tells how the window went on meanwhile: frames per second, the slowest one, the stops a person notices (over 250 ms) and the long tasks of the page. */
async function smooth(act) {
  await page.evaluate(() => {
    window.__long.length = 0;
    const f = (window.__frames = { list: [], on: true });
    let last = performance.now();
    const step = (t) => {
      f.list.push(t - last);
      last = t;
      if (f.on) {
        requestAnimationFrame(step);
      }
    };
    requestAnimationFrame((t) => {
      last = t;
      requestAnimationFrame(step);
    });
  });
  await act();
  const list = await page.evaluate(() => {
    window.__frames.on = false;
    return window.__frames.list;
  });
  await page.waitForTimeout(120);
  const long = await page.evaluate(() => window.__long.splice(0));
  const sum = list.reduce((a, b) => a + b, 0);
  const stops = list.filter((ms) => ms > 250);
  return { fps: Math.round((list.length * 1000) / sum), slowestFrameMs: Math.round(Math.max(...list)), stops: stops.length, stoppedMs: Math.round(stops.reduce((a, b) => a + b, 0)), longTasks: long.length, blockedMs: Math.round(long.reduce((a, b) => a + b, 0)) };
}
const stat = (list) => {
  const s = [...list].sort((a, b) => a - b);
  return { median: Math.round(s[s.length >> 1]), p95: Math.round(s[Math.floor(s.length * 0.95)]), max: Math.round(s.at(-1)) };
};
/** Milliseconds from each step of a gesture to the second frame after it. */
async function gesture(steps) {
  const times = [];
  for (const step of steps) {
    const t = performance.now();
    await step();
    await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
    times.push(performance.now() - t);
  }
  return stat(times);
}

/**
 * How much is left of the lines of one pixel next to the middle of `viewport` (1 = all of it, 0 = flat grey). `box` is where the whole photo is on
 * the screen. Only means something near 100 %.
 */
async function detail(viewport, box, size) {
  const k = box.width / size.width;
  const mid = { x: (viewport.x + viewport.width / 2 - box.x) / k, y: (viewport.y + viewport.height / 2 - box.y) / k };
  let best = null;
  for (const [name, at] of [['upright', PATCHES.upright], ['lying', PATCHES.lying]]) {
    for (let c = -1; c <= 1; c++) {
      for (let r = -1; r <= 1; r++) {
        const x = (Math.floor(mid.x / CELL) + c) * CELL + at[0];
        const y = (Math.floor(mid.y / CELL) + r) * CELL + at[1];
        const rect = { x: Math.round(box.x + (x + 32) * k), y: Math.round(box.y + (y + 32) * k), width: Math.round(128 * k), height: Math.round(128 * k) };
        const far = Math.hypot(x - mid.x, y - mid.y);
        if (rect.x >= viewport.x && rect.y >= viewport.y && rect.x + rect.width <= viewport.x + viewport.width - 8 && rect.y + rect.height <= viewport.y + viewport.height - 8 && !(rect.x + rect.width > viewport.x + viewport.width - 290 && rect.y + rect.height > viewport.y + viewport.height - 70) && (!best || far < best.far)) {
          best = { rect, far, name };
        }
      }
    }
  }
  if (!best) {
    return null;
  }
  const png = await picture(best.rect);
  return page.evaluate(
    async ([data, upright]) => {
      const img = new Image();
      img.src = `data:image/png;base64,${data}`;
      await img.decode();
      const c = new OffscreenCanvas(img.width, img.height);
      const ctx = c.getContext('2d');
      ctx.drawImage(img, 0, 0);
      const d = ctx.getImageData(0, 0, img.width, img.height).data;
      let sum = 0;
      let n = 0;
      for (let y = 0; y < img.height - 1; y++) {
        for (let x = 0; x < img.width - 1; x++) {
          const i = (y * img.width + x) * 4;
          sum += Math.abs(d[i + 1] - d[i + 1 + (upright ? 4 : img.width * 4)]);
          n++;
        }
      }
      return Math.round((sum / n / 255) * 100) / 100;
    },
    [png, best.name === 'upright'],
  );
}

/** Waits until the detail is there (or, in a build that never gets it, until it stops growing for five seconds). */
/** A picture of the window (--shots). */
const shot = async (name) => {
  if (args.includes('--shots')) {
    writeFileSync(path.join(outDir, `${tag}-${name}.png`), Buffer.from(await picture({ x: 0, y: 0, width: 1920, height: 1080 }), 'base64'));
  }
};

async function untilSharp(measure) {
  const t0 = performance.now();
  let last = -1;
  let changed = 0;
  let value = 0;
  while (performance.now() - t0 < 60000) {
    value = (await measure()) ?? 0;
    const t = performance.now() - t0;
    if (value > last + 0.02) {
      last = value;
      changed = t;
    }
    if (value >= 0.8 || t - changed > 5000) {
      break;
    }
  }
  return { detail: value, ms: value >= 0.3 ? Math.round(changed) : null };
}

await open();
await page.waitForTimeout(4000);
note('memoryEditor', await memory());
const info = await page.evaluate(() => {
  const plan = window.__muninn.plan();
  const c = plan.clips.find((k) => k.kind === 'photo');
  return { fit: c.fit, frame: plan.width / plan.height, photo: c.assetWidth / c.assetHeight };
});
const size = { width: Number(opt('width', info.photo > 1 ? '16320' : '12240')) };
size.height = Math.round(size.width / info.photo);

// ---- the big photo editor ----
await page.locator('[aria-label^="Escena "][aria-pressed]').first().click();
await page.waitForTimeout(800);
note('editorOpen', await smooth(async () => {
  await page.getByTestId('photo-editor-open').click();
  await page.getByTestId('photo-editor').waitFor();
  await page.waitForTimeout(Number(opt('settle', '3000')));
}));
const canvas = page.locator('canvas[aria-label="Vista previa de la película"]');
const viewportOf = (locator) => locator.evaluate((el) => {
  const r = el.getBoundingClientRect();
  return { x: r.x, y: r.y, width: r.width, height: r.height };
});
const photoViewport = () => viewportOf(page.getByTestId('zoom-bar').locator('xpath=..'));
/** Where the whole photo is on the screen: inside the frame, which is the box of the canvas. */
const photoBox = async () => {
  const zoomed = page.getByTestId('photo-zoomed');
  const f = await viewportOf((await zoomed.count()) > 0 ? zoomed : canvas.locator('xpath=..'));
  const wide = info.fit === 'cover' ? info.photo < info.frame : info.photo > info.frame;
  const width = wide ? f.width : f.height * info.photo;
  const height = width / info.photo;
  return { x: f.x + (f.width - width) / 2, y: f.y + (f.height - height) / 2, width, height };
};
const middle = async () => {
  const v = await photoViewport();
  return { x: v.x + v.width / 2, y: v.y + v.height / 2 };
};
const wheel = async (delta, times) => {
  const at = await middle();
  await page.mouse.move(at.x, at.y);
  for (let i = 0; i < times; i++) {
    await page.mouse.wheel(0, delta);
    await page.waitForTimeout(25);
  }
};
// the first zoom ever, and what comes after it while the hand rests: without a graphics card this is where shaders are compiled
note('editorFirstZoom', await smooth(async () => {
  await wheel(-40, 50);
  await page.waitForTimeout(Number(opt('settle', '3000')));
  await wheel(40, 50);
}));
await page.getByTestId('zoom-fit').click();
const button = await page.getByTestId('zoom-100').textContent();
await page.getByTestId('zoom-100').click();
note('editor100', { button: button.trim(), percent: (await page.getByTestId('zoom-percent').textContent()).trim() });
note('editorSharp', await untilSharp(async () => detail(await photoViewport(), await photoBox(), size)));
// the real 100 %, also in a build whose button stops before
for (let i = 0; i < 12 && parseInt(await page.getByTestId('zoom-percent').textContent(), 10) < 98; i++) {
  const p = parseInt(await page.getByTestId('zoom-percent').textContent(), 10);
  const at = await middle();
  await page.mouse.move(at.x, at.y);
  await page.mouse.wheel(0, -Math.min(240, Math.log(100 / p) / 0.0015));
  await page.waitForTimeout(60);
}
note('editorSharpAt100', { percent: (await page.getByTestId('zoom-percent').textContent()).trim(), ...(await untilSharp(async () => detail(await photoViewport(), await photoBox(), size))), canvas: await canvas.evaluate((c) => `${c.width}x${c.height}`) });
await shot('editor-100');
note('memoryEditorAt100', await memory());

/** Drags the picture there and back, moving the pointer every few milliseconds as a hand does. */
const pan = async (dx, dy, steps = 60) => {
  const at = await middle();
  await page.mouse.move(at.x, at.y);
  await page.mouse.down();
  for (let i = 1; i <= steps; i++) {
    await page.mouse.move(at.x + (dx * i) / steps, at.y + (dy * i) / steps);
    await page.waitForTimeout(8);
  }
  await page.mouse.up();
};
note('editorPan', await smooth(async () => {
  await pan(-500, -250);
  await pan(-500, 250);
  await pan(500, 250);
}));
note('editorSharpAfterPan', await untilSharp(async () => detail(await photoViewport(), await photoBox(), size)));
note('editorPanLatency', await (async () => {
  const at = await middle();
  await page.mouse.move(at.x, at.y);
  await page.mouse.down();
  const r = await gesture(Array.from({ length: 20 }, (_, i) => () => page.mouse.move(at.x - i * 12, at.y - i * 6)));
  await page.mouse.up();
  return r;
})());
await shot('editor-pan');
await page.getByTestId('zoom-fit').click();
await page.waitForTimeout(1500);
await shot('editor-fit');
note('editorZoom', await smooth(async () => {
  await wheel(-40, 50);
  await wheel(40, 50);
}));
note('memoryEditorEnd', await memory());
await page.keyboard.press('Escape');
await page.getByTestId('photo-editor').waitFor({ state: 'hidden' });

// ---- «Borrar objetos» ----
await page.locator('aside').last().getByRole('tab', { name: 'Más', exact: true }).click();
await page.waitForTimeout(1500);
await page.evaluate(() => [...document.querySelectorAll('aside button[data-state="closed"]')].find((e) => e.textContent.trim() === 'Borrar objetos').click());
await page.waitForFunction(() => document.querySelector('[data-testid="erase-open"]')?.disabled === false);
await page.getByTestId('erase-open').click();
await page.waitForFunction(() => document.querySelector('[data-testid="erase-stage"] img')?.naturalWidth > 0, null, { polling: 16 });
await page.waitForTimeout(1500);
const eraseViewport = () => viewportOf(page.getByTestId('erase-viewport'));
const eraseBox = () => viewportOf(page.getByTestId('erase-stage'));
note('erasePicture', await page.locator('[data-testid="erase-stage"] img').first().evaluate((i) => `${i.naturalWidth}x${i.naturalHeight}`));
await page.getByTestId('zoom-100').click();
// up to one pixel of the photo per pixel of the screen, whatever the number of the toolbar counts in this build
for (let i = 0; i < 20 && (await eraseBox()).width < size.width * 0.99; i++) {
  const v = await eraseViewport();
  await page.mouse.move(v.x + v.width / 2, v.y + v.height / 2);
  await page.mouse.wheel(0, -Math.min(240, Math.log(size.width / (await eraseBox()).width) / 0.0015));
  await page.waitForTimeout(60);
}
note('eraseSharp', { percent: (await page.getByTestId('zoom-percent').textContent()).trim(), screenPerPixel: Math.round(((await eraseBox()).width / size.width) * 100) / 100, ...(await untilSharp(async () => detail(await eraseViewport(), await eraseBox(), size))) });
note('erasePan', await smooth(async () => {
  const v = await eraseViewport();
  const at = { x: v.x + v.width / 2, y: v.y + v.height / 2 };
  await page.mouse.move(at.x, at.y);
  for (const dir of [-1, 1]) {
    await page.keyboard.down('Space');
    await page.mouse.down();
    for (let i = 1; i <= 60; i++) {
      await page.mouse.move(at.x + dir * i * 8, at.y + dir * i * 4);
      await page.waitForTimeout(8);
    }
    await page.mouse.up();
    await page.keyboard.up('Space');
    await page.mouse.move(at.x, at.y);
  }
}));
await page.getByRole('dialog').getByText('Pincel', { exact: true }).click();
await page.waitForTimeout(300);
{
  const v = await eraseViewport();
  const at = { x: v.x + v.width * 0.3, y: v.y + v.height * 0.4 };
  await page.mouse.move(at.x, at.y);
  await page.mouse.down();
  note('eraseBrushLatency', await gesture(Array.from({ length: 60 }, (_, i) => () => page.mouse.move(at.x + i * 7, at.y + 40 * Math.sin(i / 6)))));
  note('eraseBrush', await smooth(async () => {
    for (let i = 0; i < 120; i++) {
      await page.mouse.move(at.x + 420 - i * 3, at.y + 60 + 60 * Math.sin(i / 9));
      await page.waitForTimeout(8);
    }
  }));
  await page.mouse.up();
}
await page.waitForTimeout(1500);
await shot('erase');
note('memoryErase', await memory());
sampling = false;
await watching;
writeFileSync(path.join(outDir, `${tag}-big-photo.json`), JSON.stringify(report, null, 2));
await close();
rmSync(work, { recursive: true, force: true });
process.exit(0);
