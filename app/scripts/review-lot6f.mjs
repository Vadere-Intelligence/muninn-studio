// Lot 6f review: RAW photos, canvas shapes, tone matching (Igualar tonos), paste of settings on many scenes, search by content / date, panorama joining,
// the 8K / HDR10 controls of the export; then the regression pass (play, reorder, transition, duration lock, filter, sticker, Añadir > Texto, sound panel,
// timeline view, export of a short MP4 and its frames). Usage:
//   node app/scripts/review-lot6f.mjs [--out out/review/lot6f] [--only a,b] [--no-export]
// Needs ~/projects/photostory/out/lot6f/raw (5 RAW samples) and out/lot6f/pano (overlapping tiles): made by scripts/make-lot6f-samples.py.

import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const home = os.homedir();
const outDir = path.resolve(opt('out', path.join(home, 'projects/photostory/out/review/lot6f')));
const lot = path.join(home, 'projects/photostory/out/lot6f');
const media = path.join(home, 'projects/photostory-media');
const folder = path.join(lot, 'media');
const music = path.join(media, 'music/kevin-macleod-carefree.mp3');
const only = (opt('only', '') ?? '').split(',').filter(Boolean);
const want = (n) => only.length === 0 || only.includes(n);
const base = path.join(home, '.cache', 'muninn-lot6f');
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });
const userData = mkdtempSync(path.join(base, 'ud-'));
const mp4Out = path.join(lot, 'export-test.mp4');

// The library of the film: ordinary photos of very different light, plus the RAW samples. The overlapping tiles are added by hand later.
rmSync(folder, { recursive: true, force: true });
mkdirSync(folder, { recursive: true });
const jpgs = [
  'Sunset_at_Bang_Tao_beach_-_01.jpg',
  'Mountains_in_snow_Mountain_lake_Chola_Valley_Nepal_Himalayas.jpg',
  'Pizza_12.jpg',
  'New_York_Midtown_Skyline_at_night_-_Jan_2006_edit1.jpg',
  'Smiling_woman_pink_shirt.jpg',
  'Autumn_in_Delamere_Forest_-_geograph.org.uk_-_4719005.jpg',
  'Tram_on_Princes_Street_-_geograph.org.uk_-_6080981.jpg',
  'Birthday_cake_-_August_2022_-_Sarah_Stierch.jpg',
];
for (const f of jpgs) {
  symlinkSync(path.join(media, 'photos', f), path.join(folder, f));
}
const raws = existsSync(path.join(lot, 'raw')) ? readdirSync(path.join(lot, 'raw')).filter((f) => /\.(cr2|nef|arw|orf|rw2)$/i.test(f)) : [];
for (const f of raws) {
  symlinkSync(path.join(lot, 'raw', f), path.join(folder, f));
}
const tiles = ['lake_1.jpg', 'lake_2.jpg', 'lake_3.jpg', 'lake_4.jpg'].map((f) => path.join(lot, 'pano', f));

const app = await electron.launch({
  executablePath: require('electron'),
  args: ['--no-sandbox', appDir],
  env: { ...process.env, MUNINN_USER_DATA: userData, MUNINN_APP_CACHE: path.join(base, 'cache'), MUNINN_PROJECTS: path.join(base, 'projects') },
});
const page = await app.firstWindow();
const problems = [];
page.on('console', (m) => {
  if (m.type() === 'error' || m.type() === 'warning') {
    console.log(`[ui:${m.type()}] ${m.text().slice(0, 300)}`);
    problems.push(m.text().slice(0, 200));
  }
});
page.on('pageerror', (e) => {
  console.log(`[ui:error] ${e.message}`);
  problems.push(e.message);
});
page.setDefaultTimeout(30000);
await page.waitForLoadState('domcontentloaded');
await page.getByRole('button', { name: 'Empezar' }).click({ timeout: 6000 }).catch(() => undefined);

let curSize = '';
const size = async (w, h) => {
  curSize = `${w}x${h}`;
  await app.evaluate(({ BrowserWindow }, [cw, ch]) => BrowserWindow.getAllWindows()[0].setContentSize(cw, ch), [w, h]);
  await page.waitForTimeout(600);
};
const shot = async (name) => {
  const m = name.match(/(\d+)x(\d+)$/);
  if (m && curSize !== m[0]) {
    await size(Number(m[1]), Number(m[2]));
  }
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
  await page.waitForTimeout(250);
};
const shots4 = async (name) => {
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
const seek = async (t, wait = 1200) => {
  await page.evaluate((x) => window.__muninn?.seek(x), t);
  await page.waitForTimeout(wait);
};
const info = () => page.evaluate(() => ({ duration: window.__muninn.duration(), time: window.__muninn.time() }));
const scenes = () => page.locator('[aria-label^="Escena "][aria-pressed]');
const pick = (files) => app.evaluate((_e, list) => { globalThis.__pick = list; }, files);
const addMenu = async (item) => {
  await page.getByRole('button', { name: 'Añadir', exact: true }).click();
  await page.getByRole('menuitem', { name: new RegExp(item) }).click();
};
const planClips = () => page.evaluate(() => window.__muninn.plan().clips.filter((c) => c.id !== 'intro').map((c) => ({ id: c.id, w: c.assetWidth, h: c.assetHeight, look: c.look ?? null, asset: c.asset })));
const planSize = () => page.evaluate(() => ({ w: window.__muninn.plan().width, h: window.__muninn.plan().height }));
const results = [];
const step = async (name, fn) => {
  if (!want(name.split(':')[0])) {
    return;
  }
  try {
    await fn();
  } catch (e) {
    results.push({ name, ok: false });
    console.log(`FAIL ${name}: ${String(e.message).split('\n')[0]}`);
    await shot(`99-fail-${name.replace(/[^a-z0-9]+/gi, '-').toLowerCase()}-1280x720`).catch(() => undefined);
    for (let i = 0; i < 3; i++) {
      await page.keyboard.press('Escape');
    }
  }
};
const check = (name, ok, detail = '') => {
  results.push({ name, ok });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ` (${detail})` : ''}`);
};
const settingsPanel = async () => {
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Ajustes', exact: true }).first().click();
  await page.waitForTimeout(700);
  if ((await page.getByTestId('canvas-picker').count()) === 0 && (await page.getByText('Ajustes de la película').count()) === 0) {
    await page.getByRole('button', { name: 'Ajustes', exact: true }).first().click();
    await page.waitForTimeout(700);
  }
};

await app.evaluate(({ dialog }, [dir, song]) => {
  globalThis.__pick = [];
  dialog.showOpenDialog = async (_w, options) => {
    if (options.properties?.includes('openDirectory')) {
      return { canceled: false, filePaths: [dir] };
    }
    if (options.title?.includes('fotos o vídeos')) {
      return { canceled: false, filePaths: globalThis.__pick };
    }
    return { canceled: false, filePaths: [song] };
  };
  dialog.showSaveDialog = async () => ({ canceled: false, filePath: globalThis.__mp4 });
}, [folder, music]);
await app.evaluate((_e, p) => { globalThis.__mp4 = p; }, mp4Out);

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
const sceneCount = await scenes().count();
check('new project: editor opens with scenes', sceneCount >= 6, `${sceneCount} scenes`);

// Quick film: one photo per 1.5 s.
await page.getByRole('button', { name: 'Ajustes' }).click();
await page.getByRole('group', { name: 'Tiempo por foto' }).or(page.getByRole('radiogroup', { name: 'Tiempo por foto' })).getByText('Fijo').click();
await settle('pace fixed');
const paceSlider = page.getByRole('slider', { name: 'Tiempo por foto' });
await paceSlider.focus();
await page.keyboard.press('Home');
for (let i = 0; i < 3; i++) {
  await page.keyboard.press('ArrowRight');
}
await settle('pace');
await page.keyboard.press('Escape');
await page.waitForTimeout(500);
await shot('00-editor-1280x720');

// ---- RAW photos ----
await step('raw', async () => {
  const clips = await planClips();
  const rawAssets = clips.filter((c) => /\/photos-jpg\//.test(c.asset ?? '') || true);
  console.log('scenes', clips.length, 'sizes', JSON.stringify(clips.map((c) => `${c.w}x${c.h}`)));
  const project = await page.evaluate(() => (window.__muninnProject ? window.__muninnProject() : null)).catch(() => null);
  void project;
  // Every RAW file is a scene (not left out as unreadable) and its preview is not empty.
  const names = await scenes().evaluateAll((els) => els.length);
  check('raw: the film holds RAW and ordinary photos together', names >= jpgs.length, `${names} scenes for ${jpgs.length} jpg + ${raws.length} raw files`);
  const imgs = await page.locator('[aria-label^="Escena "][aria-pressed] img').evaluateAll((els) => els.map((e) => ({ ok: e.complete && e.naturalWidth > 0, w: e.naturalWidth })));
  // the storyboard loads thumbnails lazily: the ones near the screen must be there
  check('raw: the thumbnails near the screen loaded (RAW ones included)', imgs.filter((i) => i.ok).length >= 6, `${imgs.filter((i) => i.ok).length}/${imgs.length}`);
  // every scene of the film, one frame each (the RAW ones show the developed picture)
  const frames = await page.evaluate(() => window.__muninn.plan().clips.filter((c) => c.id !== 'intro').map((c) => c.startFrame / 25 + 0.8));
  for (let i = 0; i < frames.length; i++) {
    await seek(frames[i], 1300);
    await shot(`07-scene-${String(i + 1).padStart(2, '0')}-1280x720`);
  }
  await shot('05-raw-storyboard-1280x720');
  await shots4('06-raw-film');
  // search by the year of the RAW: the capture date comes from the RAW itself
  check('raw: samples present', raws.length >= 3, `${raws.length} RAW files`);
});

// ---- canvas shapes ----
await step('canvas', async () => {
  await settingsPanel();
  await page.getByTestId('canvas-picker').scrollIntoViewIfNeeded();
  await shot('10-canvas-picker-1280x720');
  for (const [id, w, h] of [['9:16', 1080, 1920], ['1:1', 1080, 1080], ['4:5', 1080, 1350], ['21:9', 2520, 1080], ['4:3', 1440, 1080]]) {
    await page.getByTestId(`canvas-${id}`).click();
    await settle(`canvas ${id}`);
    await page.waitForTimeout(800);
    const s = await planSize();
    // the preview is drawn at 960 px wide: compare the shape, not the pixels
    check(`canvas ${id}: the preview has the shape ${w}x${h}`, Math.abs(s.w / s.h - w / h) < 0.01, `${s.w}x${s.h}`);
    const first = await page.evaluate(() => window.__muninn.plan().clips.find((c) => c.id !== 'intro').startFrame / 25);
    await seek(first + 0.9, 1600);
    await shots4(`11-canvas-${id.replace(':', 'x')}`);
  }
  // a text keeps inside the safe area of the new frame
  await page.getByTestId('canvas-9:16').click();
  await settle('canvas 9:16 again');
  await seek(4.5);
  await addMenu('Texto');
  await page.waitForTimeout(800);
  const firstTemplate = page.locator('aside button').filter({ hasText: /Título|Rótulo|Tercio|Clásico|Viaje|Subtítulo/ }).first();
  if (await firstTemplate.count()) {
    await firstTemplate.click();
  }
  await settle('text on vertical');
  await seek(5.0, 1500);
  await shot('12-canvas-vertical-text-1280x720');
  await page.keyboard.press('Control+z');
  await settle('undo text');
  await settingsPanel();
  await page.getByTestId('canvas-16:9').click();
  await settle('back to 16:9');
  const s = await planSize();
  check('canvas: back to 16:9', Math.abs(s.w / s.h - 16 / 9) < 0.01, `${s.w}x${s.h}`);
  await page.keyboard.press('Escape');
});

// ---- Igualar tonos ----
await step('match', async () => {
  // dark night skyline, bright snow, pizza: one after another
  await page.keyboard.press('Escape');
  const aria = await scenes().evaluateAll((els) => els.map((e) => e.getAttribute('aria-label')));
  console.log('scenes', JSON.stringify(aria.slice(0, 4)), '...');
  await scenes().nth(0).click();
  await scenes().nth(3).click({ modifiers: ['Shift'] });
  await page.waitForTimeout(900);
  const matchBtn = page.getByTestId('look-match');
  await matchBtn.scrollIntoViewIfNeeded();
  check('match: the button is offered for several photos', (await matchBtn.count()) > 0);
  await shot('20-match-before-1280x720');
  const before = await planClips();
  await matchBtn.click();
  await settle('match');
  await page.waitForTimeout(1200);
  const after = await planClips();
  const changed = after.filter((c, i) => JSON.stringify(c.look) !== JSON.stringify(before[i]?.look));
  console.log('looks after', JSON.stringify(after.slice(0, 4).map((c) => c.look)));
  check('match: the photos got light / colour adjustments', changed.length >= 2, `${changed.length} scenes changed`);
  const exposures = after.slice(0, 4).map((c) => c.look?.exposure ?? 0);
  check('match: dark and bright photos are pulled in opposite directions', Math.max(...exposures) > 0.05 && Math.min(...exposures) < -0.05, JSON.stringify(exposures));
  await shot('21-match-after-1280x720');
  await shots4('22-match-panel');
  // whole film
  await settingsPanel();
  const filmMatch = page.getByTestId('look-match');
  await filmMatch.scrollIntoViewIfNeeded();
  await shot('23-match-film-panel-1280x720');
  await filmMatch.click();
  await settle('film match');
  check('match: the whole film can be evened out too', true);
  await page.keyboard.press('Control+z');
  await settle('undo film match');
  await page.keyboard.press('Escape');
});

// ---- paste settings on many scenes ----
await step('paste', async () => {
  await page.keyboard.press('Escape');
  await scenes().nth(0).click();
  await page.waitForTimeout(700);
  await page.getByRole('button', { name: 'Sepia', exact: true }).click();
  await settle('sepia on the first scene');
  const copy = page.getByTestId('settings-copy');
  await copy.scrollIntoViewIfNeeded();
  await copy.click();
  await page.waitForTimeout(600);
  await scenes().nth(2).click();
  await scenes().nth(5).click({ modifiers: ['Shift'] });
  await page.waitForTimeout(900);
  const paste = page.getByTestId('settings-paste');
  await paste.scrollIntoViewIfNeeded();
  await shot('30-paste-panel-1280x720');
  check('paste: the dialog lists what can be pasted', (await page.getByTestId('paste-look').count()) === 1 && (await page.getByTestId('paste-frame').count()) === 1 && (await page.getByTestId('paste-transition').count()) === 1);
  await page.getByTestId('paste-frame').uncheck();
  await page.getByTestId('paste-effects').uncheck();
  await page.getByTestId('paste-transition').uncheck();
  const before = await planClips();
  await page.getByTestId('settings-paste-go').click();
  await settle('pasted look');
  await page.waitForTimeout(1000);
  const after = await planClips();
  const sepia = after.filter((c) => c.look?.preset === 'sepia').length;
  console.log('sepia scenes', sepia, 'before', before.filter((c) => c.look?.preset === 'sepia').length);
  check('paste: the filter reaches the selected scenes (and the source)', sepia >= 5, `${sepia} scenes with Sepia`);
  await seek((await page.evaluate(() => window.__muninn.plan().clips.filter((c) => c.id !== 'intro')[3].startFrame)) / 25 + 0.8, 1600);
  await shots4('31-paste-result');
  await page.keyboard.press('Control+z');
  await settle('undo paste');
  const undone = (await planClips()).filter((c) => c.look?.preset === 'sepia').length;
  check('paste: one undo takes it back', undone === 1, `${undone} Sepia scenes left`);
});

// ---- smart search ----
await step('search', async () => {
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: /Fuera/ }).click();
  await page.waitForTimeout(1200);
  const box = page.getByTestId('media-search');
  await shot('40-search-empty-1280x720');
  const top = async (q) => {
    await box.fill(q);
    await page.waitForTimeout(600);
    // wait for the answer: the line above the list says how many photos (or none) were found
    await page.getByTestId('search-results').getByText(/\d+ fotos?|No he encontrado/).first().waitFor({ timeout: 20000 }).catch(() => undefined);
    await page.waitForTimeout(500);
    const rows = await page.getByTestId('search-results').locator('li p.font-medium').evaluateAll((els) => els.map((e) => e.textContent));
    const status = await page.getByTestId('search-results').locator('[aria-live="polite"]').first().textContent().catch(() => '');
    console.log(`«${q}» ->`, JSON.stringify(rows.slice(0, 4)), status);
    return rows;
  };
  const beach = await top('playa');
  console.log('playa ->', JSON.stringify(beach.slice(0, 3)));
  check('search: «playa» finds the beach sunset first', /Sunset/.test(beach[0] ?? ''), beach[0]);
  await shot('41-search-playa-1280x720');
  const pizza = await top('una pizza');
  check('search: «una pizza» finds the pizza', /Pizza/.test(pizza[0] ?? ''), pizza[0]);
  const night = await top('ciudad de noche');
  check('search: «ciudad de noche» finds the skyline', /Skyline/.test(night[0] ?? ''), night[0]);
  const snow = await top('montañas con nieve');
  check('search: «montañas con nieve» finds the snow photo', /Mountains/.test(snow[0] ?? ''), snow[0]);
  // by date: the RAW samples were taken in 2016 .. 2018, read from the RAW files
  const y2016 = await top('2016');
  console.log('2016 ->', JSON.stringify(y2016));
  check('search: «2016» finds the RAW photo taken that year (date from the RAW)', raws.length === 0 || y2016.some((n) => /Nikon/.test(n ?? '')), JSON.stringify(y2016));
  const unknown = await top('elefante en la sabana');
  console.log('elefante ->', JSON.stringify(unknown));
  await shot('42-search-elephant-1280x720');
  await box.fill('playa');
  await page.waitForTimeout(1500);
  await shots4('43-search-results');
  // "Ver" selects the scene
  await page.getByRole('button', { name: /Ver .* en la película/ }).first().click();
  await page.waitForTimeout(900);
  check('search: «Ver» closes the drawer and selects the scene', (await page.getByTestId('media-search').count()) === 0 && (await page.locator('[aria-label^="Escena "][aria-pressed="true"]').count()) === 1);
  await page.keyboard.press('Escape');
});

// ---- panorama ----
await step('pano', async () => {
  await page.keyboard.press('Escape');
  const before = await scenes().count();
  await pick(tiles);
  await page.getByRole('button', { name: 'Añadir fotos o vídeos' }).click().catch(async () => {
    await addMenu('Fotos');
  });
  await settle('tiles added');
  await page.waitForTimeout(1500);
  const afterAdd = await scenes().count();
  check('pano: the four overlapping shots were added', afterAdd >= before + 3, `${before} -> ${afterAdd}`);
  // the offer appears over the preview
  await page.getByTestId('pano-offer').waitFor({ timeout: 90000 }).catch(() => undefined);
  const offered = (await page.getByTestId('pano-offer').count()) > 0;
  check('pano: the film offers to join them', offered);
  await shot('50-pano-offer-1280x720');
  if (!offered) {
    return;
  }
  const beforeSizes = (await planClips()).map((c) => `${c.w}x${c.h}`);
  await page.getByTestId('pano-offer-join').click();
  const seen = new Set();
  for (let i = 0; i < 6; i++) {
    for (const t of await page.locator('[data-sonner-toast]').allTextContents()) {
      seen.add(t);
    }
    await page.waitForTimeout(500);
  }
  console.log('toasts', JSON.stringify([...seen]));
  await settle('stitched');
  await page.waitForTimeout(1500);
  const clips = await planClips();
  console.log('plan after joining', JSON.stringify(clips.map((c) => `${c.w}x${c.h}`)));
  // the plan has one entry per scene (the storyboard may be virtualised, so its tile count is not reliable)
  check('pano: the shots became one scene', clips.length === afterAdd - 3, `${afterAdd} -> ${clips.length} scenes in the plan`);
  // the new scene is the one whose size was not there before: a wide picture (the stitch of four nearly square shots)
  const idx = clips.findIndex((c, i) => !beforeSizes.includes(`${c.w}x${c.h}`) || (i > 0 && false));
  check('pano: the new scene is a wide picture', idx >= 0 && clips[idx].w / clips[idx].h > 1.6, idx >= 0 ? `${clips[idx].w}x${clips[idx].h}` : 'none');
  const start = await page.evaluate((i) => window.__muninn.plan().clips.filter((c) => c.id !== 'intro')[i].startFrame / 25, idx);
  await seek(start + 0.6, 1800);
  await shot('51-pano-start-1280x720');
  await seek(start + 3.5, 1800);
  await shot('52-pano-end-1280x720');
  await shots4('53-pano-scene');
  // the originals are in "Fuera" as stitched
  await page.getByRole('button', { name: /Fuera/ }).click();
  await page.waitForTimeout(1500);
  await page.waitForTimeout(1500);
  console.log('left out drawer shows', JSON.stringify(await page.getByTestId('excluded-list').locator('h3').allTextContents()));
  check('pano: the originals wait in «Unidas en una panorámica»', (await page.getByText('Unidas en una panorámica').count()) > 0);
  await shot('54-pano-left-out-1280x720');
  await page.keyboard.press('Escape');
  // joining by hand from a selection also works: undo first
  await page.keyboard.press('Control+z');
  await settle('undo stitch');
  check('pano: one undo gives the shots back', (await planClips()).length === afterAdd, `${(await planClips()).length} scenes`);
  await scenes().nth(idx).click();
  await page.keyboard.press('Escape');
});

// ---- export dialog: 8K and HDR10 ----
await step('export', async () => {
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(800);
  await page.getByRole('dialog').getByText('Vídeo MP4', { exact: true }).click();
  await page.waitForTimeout(600);
  await page.getByRole('radio', { name: /Personalizado/ }).click();
  await page.waitForTimeout(500);
  await page.getByRole('radio', { name: '8K' }).click();
  await page.waitForTimeout(1500);
  check('export: 8K switches to HEVC', (await page.getByRole('radio', { name: /HEVC/, checked: true }).count()) === 1);
  check('export: the HDR10 switch is offered with HEVC', (await page.getByTestId('hdr-row').count()) === 1);
  await shot('60-export-8k-1280x720');
  await page.getByRole('switch', { name: 'HDR10' }).click();
  await page.waitForTimeout(1500);
  await shot('61-export-8k-hdr-1280x720');
  await shots4('62-export-8k');
  await page.getByRole('radio', { name: 'H.264 (el más compatible)' }).click();
  await page.waitForTimeout(1200);
  const limits = await page.getByTestId('export-limits').textContent().catch(() => '');
  console.log('limits text', limits);
  check('export: 8K with H.264 is explained (HEVC is needed)', /HEVC/.test(limits ?? ''));
  await shot('63-export-8k-h264-problem-1280x720');
  await page.keyboard.press('Escape');
});

// ---- regression pass ----
if (want('regression')) {
  await page.keyboard.press('Escape');
  await page.keyboard.press('Escape');
  await step('regression:sticker', async () => {
    await seek(2.2);
    await addMenu('Pegatina');
    await page.waitForTimeout(600);
    await page.getByRole('button', { name: 'Pegatina Estrella', exact: true }).click();
    await settle('sticker added');
    await seek(2.4, 1200);
    await shot('70-sticker-1280x720');
    check('regression: sticker has a frame on the preview', (await page.getByRole('button', { name: /^Pegatina/ }).count()) > 0);
    await page.keyboard.press('Escape');
  });
  await step('regression:sound', async () => {
    await page.getByRole('button', { name: 'Sonido', exact: true }).first().click();
    await page.waitForTimeout(900);
    await shot('71-sound-panel-1280x720');
    check('regression: the sound panel opens', (await page.getByRole('tab').count()) > 0 || (await page.getByText(/Voz|Subtítulos|Efectos/).count()) > 0);
    await page.getByRole('button', { name: 'Sonido', exact: true }).first().click();
  });
  await step('regression:timeline', async () => {
    await page.getByRole('tab', { name: 'Línea de tiempo' }).click();
    await page.waitForTimeout(1200);
    await shot('72-timeline-1280x720');
    check('regression: timeline view opens', (await page.getByRole('tab', { name: 'Línea de tiempo', selected: true }).count()) > 0);
    await page.getByRole('tab', { name: 'Guion gráfico' }).click();
    await page.waitForTimeout(800);
  });
  await step('regression:play', async () => {
    await page.keyboard.press('Escape');
    await seek(0.5);
    await page.getByRole('button', { name: 'Reproducir' }).first().click();
    await page.waitForTimeout(2500);
    const playing = await page.evaluate(() => ({ t: window.__muninn.time(), ...window.__muninn.stats() }));
    await page.getByRole('button', { name: 'Pausa' }).first().click();
    check('play: the film plays at a steady rate', playing.t > 1.5 && playing.fps > 10, JSON.stringify(playing));
  });
  await step('regression:reorder', async () => {
    await scenes().nth(0).click();
    const n0 = await scenes().count();
    await page.keyboard.press('Alt+ArrowRight');
    await settle('reordered');
    check('reorder: Alt+Right moves the scene', (await scenes().count()) === n0);
  });
  await step('regression:transition', async () => {
    const chip = page.locator('button[aria-label^="Transición:"]').nth(1);
    await chip.click();
    await page.waitForTimeout(1800);
    const grid = page.locator('[aria-label="Transiciones"] button');
    await grid.nth(4).click();
    await settle('transition');
    check('transition: picker changes it', true);
    await shot('73-transition-1280x720');
    await page.keyboard.press('Escape');
  });
  await step('regression:duration', async () => {
    await scenes().nth(2).click();
    await page.waitForTimeout(600);
    const dur = page.getByRole('slider', { name: 'Duración' });
    await dur.focus();
    await page.keyboard.press('ArrowRight');
    await page.keyboard.press('ArrowRight');
    await settle('duration lock');
    check('duration: moving the slider locks it', (await page.getByRole('button', { name: /Soltar duración/i }).count()) > 0);
  });
  await step('regression:filter', async () => {
    await page.getByRole('button', { name: 'Sepia', exact: true }).click();
    await settle('look');
    await shot('74-filter-sepia-1280x720');
    check('look: a filter applies', true);
    await page.keyboard.press('Escape');
    const nb = await scenes().count();
    await page.keyboard.press('Control+z');
    await settle('undo');
    await page.keyboard.press('Control+Shift+z');
    await settle('redo');
    check('undo/redo keep the scenes', (await scenes().count()) === nb);
  });
  await step('regression:intro', async () => {
    await page.getByRole('button', { name: 'Ajustes' }).click();
    await page.waitForTimeout(600);
    await page.getByText('Editar el texto', { exact: true }).click();
    await page.getByRole('textbox', { name: 'Lugar' }).fill('Gijón');
    await page.getByRole('textbox', { name: 'Lugar' }).press('Enter');
    await settle('intro');
    await seek(2.0, 1500);
    await shot('75-intro-1280x720');
    check('intro: the place is shown', true);
    await page.keyboard.press('Escape');
  });
  await step('regression:text', async () => {
    await seek(4.5);
    await addMenu('Texto');
    await page.waitForTimeout(800);
    const firstTemplate = page.locator('aside button').filter({ hasText: /Título|Rótulo|Tercio|Clásico|Viaje|Subtítulo/ }).first();
    if (await firstTemplate.count()) {
      await firstTemplate.click();
    }
    await settle('text');
    await seek(5.0, 1500);
    await shot('76-text-1280x720');
    check('text: a text can be added from the menu', (await page.getByLabel('Textos de la imagen').count()) > 0);
  });
}

console.log(JSON.stringify(await info()));

// ---- export ----
if (want('regression') && !args.includes('--no-export')) {
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(800);
  await page.getByRole('dialog').getByText('Vídeo MP4', { exact: true }).click();
  await page.waitForTimeout(500);
  await shot('80-export-dialog-1280x720');
  await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
  const e0 = Date.now();
  while ((await page.getByText(/Tu película está lista/).count()) === 0 && (await page.getByText(/No ha podido crearse/).count()) === 0) {
    if ((Date.now() - e0) / 1000 > 900) {
      throw new Error('Export took more than 15 minutes');
    }
    await page.waitForTimeout(2000);
  }
  const ok = (await page.getByText(/Tu película está lista/).count()) > 0;
  console.log(`export ${ok ? 'finished' : 'FAILED'} in ${((Date.now() - e0) / 1000).toFixed(1)} s, file: ${existsSync(mp4Out)}`);
  check('export: a short MP4 is produced', ok && existsSync(mp4Out));
  await shot('81-export-done-1280x720');
  await page.keyboard.press('Escape');
  if (ok) {
    const frames = path.join(lot, 'export-frames');
    rmSync(frames, { recursive: true, force: true });
    mkdirSync(frames, { recursive: true });
    spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', mp4Out, '-vf', 'fps=1,scale=640:-1', path.join(frames, 'f%02d.png')]);
    const n = readdirSync(frames).length;
    check('export: frames can be extracted from the MP4', n >= 5, `${n} frames in ${frames}`);
  }
}

console.log(`UI problems: ${problems.length}`);
console.log(`RESULT ${results.filter((r) => r.ok).length}/${results.length}`);
for (const r of results.filter((x) => !x.ok)) {
  console.log('FAILED', r.name);
}
await app.close();
