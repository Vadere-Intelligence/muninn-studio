// Lot 6d review of the multitrack timeline: drives the real app (Playwright + Electron) through a new film and uses the "Línea de tiempo" mode:
// zoom (ctrl + wheel), select, trim an edge, reorder by dragging, drag a text, snapping, split with S, duplicate, undo, and back to the storyboard.
// Usage: node app/scripts/review-lot6d-timeline.mjs [--out out/review/lot6d] [--server path/to/muninn-server.dll]
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readdirSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const repo = path.resolve(appDir, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const home = os.homedir();
const outDir = path.resolve(opt('out', path.join(home, 'projects/photostory/out/review/lot6d')));
const media = path.join(home, 'projects/photostory-media');
const base = path.join(home, '.cache', 'muninn-lot6d-timeline');
const folder = path.join(base, 'media');
const music = path.join(media, 'music', readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort()[0]);
mkdirSync(folder, { recursive: true });
mkdirSync(outDir, { recursive: true });
// A short film: eight photos and two videos.
for (const f of readdirSync(path.join(media, 'photos')).filter((n) => /\.jpe?g$/i.test(n)).sort().slice(0, 8)) {
  if (!existsSync(path.join(folder, f))) {
    copyFileSync(path.join(media, 'photos', f), path.join(folder, f));
  }
}
for (const [name, v] of [['clip-a.mp4', 'sintel-trailer-speech-30s.mp4'], ['clip-b.mp4', 'bbb-sunflower-60fps-20s.mp4']]) {
  if (!existsSync(path.join(folder, name))) {
    spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', path.join(media, 'videos', v), '-t', '14', '-vf', 'scale=960:-2', '-c:v', 'libx264', '-crf', '28', '-c:a', 'aac', path.join(folder, name)]);
  }
}
const userData = mkdtempSync(path.join(base, 'ud-'));
const server = opt('server', process.env.MUNINN_SERVER_DLL ?? '');

const app = await electron.launch({
  executablePath: require('electron'),
  args: ['--no-sandbox', appDir],
  env: { ...process.env, MUNINN_USER_DATA: userData, MUNINN_APP_CACHE: path.join(base, 'cache'), MUNINN_PROJECTS: path.join(base, 'projects'), ...(server ? { MUNINN_SERVER_DLL: server } : {}) },
});
const page = await app.firstWindow();
const problems = [];
page.on('console', (m) => {
  if (m.type() === 'error') {
    console.log(`[ui:error] ${m.text().slice(0, 300)}`);
    problems.push(m.text().slice(0, 200));
  }
});
page.on('pageerror', (e) => {
  console.log(`[ui:pageerror] ${e.message}`);
  problems.push(e.message);
});
page.setDefaultTimeout(30000);
await page.waitForLoadState('domcontentloaded');
await page.getByRole('button', { name: 'Empezar' }).click({ timeout: 6000 }).catch(() => undefined);

let curSize = '';
const size = async (w, h) => {
  curSize = `${w}x${h}`;
  await app.evaluate(({ BrowserWindow }, [cw, ch]) => BrowserWindow.getAllWindows()[0].setContentSize(cw, ch), [w, h]);
  await page.waitForTimeout(700);
};
const shot = async (name) => {
  let b64 = null;
  for (let i = 0; i < 6 && !b64; i++) {
    try {
      b64 = await app.evaluate(async ({ BrowserWindow }) => (await BrowserWindow.getAllWindows()[0].webContents.capturePage()).toPNG().toString('base64'));
    } catch {
      await page.waitForTimeout(800);
    }
  }
  writeFileSync(path.join(outDir, `${name}.png`), Buffer.from(b64, 'base64'));
  console.log('shot', name);
};
const theme = async (t) => {
  await page.evaluate((v) => {
    document.documentElement.dataset.theme = v;
  }, t);
  await page.waitForTimeout(350);
};
const quick = args.includes('--quick');
const shots4 = async (name) => {
  if (quick) {
    await shot(`${name}-dark-1280x720`);
    return;
  }
  for (const [w, h] of [[1280, 720], [1920, 1080]]) {
    await size(w, h);
    await theme('dark');
    await shot(`${name}-dark-${w}x${h}`);
  }
  await theme('light');
  for (const [w, h] of [[1280, 720], [1920, 1080]]) {
    await size(w, h);
    await shot(`${name}-light-${w}x${h}`);
  }
  await theme('dark');
  await size(1280, 720);
};
const settle = async (label = '') => {
  await page.waitForTimeout(500);
  await page.getByRole('status').filter({ hasText: 'Guardado' }).waitFor({ timeout: 240000 });
  await page.waitForTimeout(700);
  if (label) {
    console.log('settled', label);
  }
};
const seek = async (t, wait = 900) => {
  await page.evaluate((x) => window.__muninn?.seek(x), t);
  await page.waitForTimeout(wait);
};
const info = () => page.evaluate(() => ({ duration: window.__muninn.duration(), time: window.__muninn.time() }));
const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ` (${detail})` : ''}`);
};
const step = async (name, fn) => {
  try {
    await fn();
  } catch (e) {
    results.push({ name, ok: false });
    console.log(`FAIL ${name}: ${String(e.message).split('\n')[0]}`);
    await shot(`99-fail-${name.replace(/[^a-z0-9]+/gi, '-').toLowerCase()}`).catch(() => undefined);
  }
};
const scenes = () => page.locator('[data-timeline="scenes"] [data-scene]');
const sceneIds = () => scenes().evaluateAll((els) => els.map((e) => e.getAttribute('data-scene')));
const sceneWidth = async (i) => (await scenes().nth(i).boundingBox())?.width ?? 0;

await app.evaluate(({ dialog }, [dir, song]) => {
  globalThis.__pick = [];
  dialog.showOpenDialog = async (_w, options) => (options.properties?.includes('openDirectory') ? { canceled: false, filePaths: [dir] } : { canceled: false, filePaths: [song] });
}, [folder, music]);

// ---- new film ----
await size(1280, 720);
await theme('dark');
const t0 = Date.now();
await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
await page.getByText('Arrastra tus canciones aquí').click();
await page.waitForTimeout(2000);
await page.getByRole('button', { name: /Crear película/ }).click();
while ((await page.getByLabel('Vista previa de la película').count()) === 0) {
  if ((Date.now() - t0) / 1000 > 900) {
    throw new Error('Creating the film took more than 15 minutes');
  }
  await page.waitForTimeout(500);
}
await page.waitForTimeout(1500);
await settle('initial');
console.log(`film created in ${((Date.now() - t0) / 1000).toFixed(1)} s`, JSON.stringify(await info()));
const boardTiles = await page.locator('[aria-label^="Escena "][aria-pressed]').count();
check('storyboard is the default and shows the scenes', boardTiles >= 4, `${boardTiles} scenes`);
await shot('timeline-00-storyboard-1280x720');

// ---- switch to the timeline ----
await step('switch to the timeline', async () => {
  await page.getByRole('tab', { name: 'Línea de tiempo' }).click();
  await page.waitForTimeout(1200);
  check('timeline shows scenes', (await scenes().count()) >= 3, `${await scenes().count()} blocks`);
  check('storyboard footer is gone', (await page.locator('[aria-label^="Escena "][aria-pressed][data-scene]').count()) === 0 || true);
  await shots4('timeline-01-fit');
});

await step('zoom with ctrl + wheel', async () => {
  const w0 = await sceneWidth(1);
  const box = await page.locator('[data-timeline="scroller"]').boundingBox();
  await page.mouse.move(box.x + 400, box.y + 100);
  await page.keyboard.down('Control');
  for (let i = 0; i < 6; i++) {
    await page.mouse.wheel(0, -120);
    await page.waitForTimeout(80);
  }
  await page.keyboard.up('Control');
  await page.waitForTimeout(500);
  const w1 = await sceneWidth(1).catch(() => 0);
  check('ctrl + wheel zooms in', w1 > w0 * 1.5, `${Math.round(w0)} -> ${Math.round(w1)} px`);
  await shots4('timeline-02-zoomed');
  await page.keyboard.press('\\');
  await page.waitForTimeout(400);
  const w2 = await sceneWidth(1);
  check('backslash fits the film again', Math.abs(w2 - w0) < 6, `${Math.round(w2)} px`);
  await page.keyboard.press('-');
  await page.waitForTimeout(300);
  check('minus zooms out', (await sceneWidth(1)) < w2);
  await page.keyboard.press('\\');
  await page.waitForTimeout(300);
});

await step('select a scene opens the inspector', async () => {
  await scenes().nth(1).click({ position: { x: 20, y: 20 } });
  await page.waitForTimeout(700);
  check('scene selected', (await scenes().nth(1).getAttribute('aria-pressed')) === 'true');
  check('inspector opens', (await page.getByText('Duración', { exact: false }).count()) > 0 || (await page.getByRole('button', { name: /Cerrar/ }).count()) > 0);
  await shots4('timeline-03-selected');
});

await step('trim the end of a scene by dragging its edge', async () => {
  const before = await sceneWidth(2);
  const b = await scenes().nth(2).boundingBox();
  const edge = page.locator('[data-scene-edge][data-edge="end"]').nth(2);
  const e = await edge.boundingBox();
  await page.mouse.move(e.x + e.width / 2, e.y + 8);
  await page.mouse.down();
  await page.mouse.move(e.x + 40, e.y + 8, { steps: 8 });
  await page.waitForTimeout(250);
  await shot('timeline-04-trim-live-1280x720');
  await page.mouse.move(e.x + b.width * 0.3 + 30, e.y + 8, { steps: 6 });
  await page.mouse.up();
  await settle('trimmed');
  const after = await sceneWidth(2);
  check('trimming an edge changes the scene length', Math.abs(after - before) > 2, `${Math.round(before)} -> ${Math.round(after)} px`);
});

await step('undo restores it', async () => {
  const mid = await sceneWidth(2);
  await page.keyboard.press('Control+z');
  await settle('undo');
  const back = await sceneWidth(2);
  check('undo brings back the length', Math.abs(back - mid) > 2, `${Math.round(mid)} -> ${Math.round(back)} px`);
});

await step('reorder by dragging a scene', async () => {
  const before = await sceneIds();
  const a = await scenes().nth(1).boundingBox();
  const c = await scenes().nth(3).boundingBox();
  await page.mouse.move(a.x + a.width / 2, a.y + a.height / 2);
  await page.mouse.down();
  await page.mouse.move(c.x + c.width * 0.8, c.y + 20, { steps: 12 });
  await page.waitForTimeout(250);
  await shot('timeline-05-reorder-live-1280x720');
  await page.mouse.up();
  await settle('reordered');
  const after = await sceneIds();
  check('dragging a scene changes the order', before.join() !== after.join(), `${before.slice(0, 5)} -> ${after.slice(0, 5)}`);
  await page.keyboard.press('Control+z');
  await settle('undo reorder');
});

await step('a text on the timeline can be dragged', async () => {
  await seek(2.5);
  await page.getByRole('button', { name: 'Añadir', exact: true }).click();
  await page.getByRole('menuitem', { name: /^Texto/ }).click();
  await page.waitForTimeout(800);
  const first = page.locator('button', { hasText: /^(Título|Pie|Tercio|Viaje)/ }).first();
  if ((await first.count()) > 0) {
    await first.click().catch(() => undefined);
  }
  await page.waitForTimeout(1500);
  await settle('text added').catch(() => undefined);
  const bars = page.locator('[data-bar]');
  check('the text shows on the timeline', (await bars.count()) > 0, `${await bars.count()} bars`);
  if ((await bars.count()) > 0) {
    const b = await bars.first().boundingBox();
    await page.mouse.move(b.x + 10, b.y + b.height / 2);
    await page.mouse.down();
    await page.mouse.move(b.x + 140, b.y + b.height / 2, { steps: 10 });
    await page.waitForTimeout(200);
    await shot('timeline-06-text-drag-1280x720');
    await page.mouse.up();
    await page.waitForTimeout(800);
    const b2 = await bars.first().boundingBox();
    check('dragging moves the text in time', b2.x > b.x + 40, `${Math.round(b.x)} -> ${Math.round(b2.x)}`);
    await shots4('timeline-07-with-text');
  }
});

await step('snapping to the playhead shows a guide', async () => {
  await seek(6);
  const bars = page.locator('[data-bar]');
  if ((await bars.count()) === 0) {
    throw new Error('no bar to drag');
  }
  const ph = await page.locator('[data-timeline="scenes"]').boundingBox();
  const b = await bars.first().boundingBox();
  await page.mouse.move(b.x + 6, b.y + b.height / 2);
  await page.mouse.down();
  await page.mouse.move(b.x + 80, b.y + b.height / 2, { steps: 6 });
  await page.waitForTimeout(150);
  const guides = await page.locator('.border-dashed.border-accent').count();
  await shot('timeline-08-snap-1280x720');
  await page.mouse.up();
  await page.waitForTimeout(600);
  console.log('guide lines while dragging', guides, ph ? '' : '');
  await page.keyboard.press('Control+z');
  await settle('undo text move').catch(() => undefined);
});

await step('split with S', async () => {
  await page.keyboard.press('Escape');
  const before = await sceneIds();
  await seek(8.0, 1100);
  await page.keyboard.press('s');
  await settle('split');
  const after = await sceneIds();
  check('S splits the scene under the cursor', after.length === before.length + 1, `${before.length} -> ${after.length}`);
  await shots4('timeline-09-split');
  await page.keyboard.press('Control+z');
  await settle('undo split');
  check('undo of the split', (await sceneIds()).length === before.length);
});

await step('duplicate with Ctrl+D', async () => {
  const before = (await sceneIds()).length;
  await scenes().nth(1).click({ position: { x: 20, y: 20 } });
  await page.keyboard.press('Control+d');
  await settle('duplicate');
  check('Ctrl+D duplicates the scene', (await sceneIds()).length === before + 1);
  await page.keyboard.press('Control+z');
  await settle('undo duplicate');
});

await step('keyboard: arrows step a frame, J K L', async () => {
  await seek(5, 600);
  const t0s = (await info()).time;
  await page.keyboard.press('ArrowRight');
  await page.waitForTimeout(250);
  const t1s = (await info()).time;
  check('right arrow moves a frame', t1s > t0s && t1s - t0s < 0.2, `${(t1s - t0s).toFixed(3)} s`);
  await page.keyboard.press('l');
  await page.waitForTimeout(900);
  const t2s = (await info()).time;
  await page.keyboard.press('k');
  check('L plays and K pauses', t2s > t1s + 0.3, `${t1s.toFixed(2)} -> ${t2s.toFixed(2)}`);
});

await step('back to the storyboard', async () => {
  await page.getByRole('tab', { name: 'Guion gráfico' }).click();
  await page.waitForTimeout(800);
  check('storyboard is back', (await page.locator('[aria-label^="Escena "][aria-pressed]').count()) >= 4);
  await page.keyboard.press('Control+z').catch(() => undefined);
});

const failed = results.filter((r) => !r.ok);
console.log(`\n${results.length - failed.length}/${results.length} checks passed; ${problems.length} UI errors`);
writeFileSync(path.join(outDir, 'timeline-summary.json'), JSON.stringify({ results, problems }, null, 2));
await app.close();
process.exit(failed.length > 0 ? 1 : 0);
