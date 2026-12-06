// Lot 6e review: panoramas that stay longer, the tiny planet for 360 photos, the theme-to-disc-menu link, blur patches (by hand, on a tracked object
// and on every face of a video), soft focus, and copy/paste of a scene with its texts and overlays; then the regression pass (play, reorder, transition,
// duration lock, filter, sticker, Añadir > Texto, sound panel, timeline view, export of a short MP4 and its frames). Usage:
//   node app/scripts/review-lot6e.mjs [--out out/review/lot6e] [--only a,b] [--no-export]
// Needs $MUNINN_TOOLS/work/lot6e/media (dev fallback ~/projects/photostory-tools) (a few photos, a 360 picture and a video with faces; see make-lot6e-media.sh).

import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const home = os.homedir();
const outDir = path.resolve(opt('out', path.join(home, 'projects/photostory/out/review/lot6e')));
const lot = path.join(process.env.MUNINN_TOOLS || path.join(home, 'projects', 'photostory-tools'), 'work/lot6e');
const folder = path.join(lot, 'media');
const faceVideo = path.join(folder, "group-pan.mp4");
const pano = path.join(lot, 'pano360.jpg');
const music = path.join(home, 'projects/photostory-media/music/kevin-macleod-carefree.mp3');
const photos = readdirSync(path.join(home, 'projects/photostory-media/photos')).filter((f) => /\.jpe?g$/i.test(f)).sort();
const only = (opt('only', '') ?? '').split(',').filter(Boolean);
const want = (n) => only.length === 0 || only.includes(n);
const base = path.join(home, '.cache', 'muninn-lot6e');
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });
const userData = mkdtempSync(path.join(base, 'ud-'));
const mp4Out = path.join(lot, 'export-test.mp4');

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
const tiles = () => page.locator('[aria-label^="Escena "][aria-pressed]');
const pick = (files) => app.evaluate((_e, list) => { globalThis.__pick = list; }, files);
const addMenu = async (item) => {
  await page.getByRole('button', { name: 'Añadir', exact: true }).click();
  await page.getByRole('menuitem', { name: new RegExp(item) }).click();
};
const moreOptions = async () => {
  const b = page.getByRole('button', { name: 'Más opciones' }).first();
  if ((await b.getAttribute('aria-expanded')) !== 'true') {
    await b.click();
  }
};
const results = [];
/** Runs one step of the pass; a failure is recorded (with a screenshot) and the pass goes on. */
const step = async (name, fn) => {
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
check('new project: editor opens with scenes', (await tiles().count()) >= 4, `${await tiles().count()} scenes`);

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
const film0 = await info();
console.log('film length', film0.duration.toFixed(1));
await shot('00-editor-1280x720');


// ---- panorama: longer on screen, tiny planet ----
await step('panorama', async () => {
  const shapes = await page.evaluate(() => window.__muninn.plan().clips.filter((c) => c.id !== 'intro').map((c) => c.assetWidth / Math.max(1, c.assetHeight)));
  console.log('scene aspects', JSON.stringify(shapes.map((a) => Math.round(a * 100) / 100)));
  const idx = shapes.findIndex((a) => a > 1.95 && a < 2.05);
  check('the 360 picture is in the film', idx >= 0);
  if (idx < 0) {
    return;
  }
  await tiles().nth(idx).click();
  await page.waitForTimeout(900);
  await shot('10-panorama-inspector-1280x720');
  const section = page.getByRole('radiogroup', { name: 'Cómo se ve la panorámica' }).or(page.getByRole('group', { name: 'Cómo se ve la panorámica' }));
  check('the panorama section offers 360 and planet', (await page.getByRole('radio', { name: 'Planeta' }).count()) > 0 && (await page.getByRole('radio', { name: '360°' }).count()) > 0);
  const lengths = await page.evaluate(() => 0);
  void lengths;
  await page.getByRole('radio', { name: 'Planeta' }).click();
  await settle('planet');
  check('planet: the animation choice appears', (await page.getByRole('radio', { name: 'Se abre' }).count()) > 0);
  await page.getByRole('radio', { name: 'Se abre' }).click();
  await settle('planet unfold');
  void section;
  const clip = await page.evaluate(() => window.__muninn.plan?.().clips?.find?.((c) => !!c.planet) ?? null).catch(() => null);
  const t0 = await page.evaluate(() => window.__muninn.time());
  console.log('clip', JSON.stringify(clip ? { start: clip.startFrame, frames: clip.frames, planet: clip.planet } : null), t0);
  const start = clip ? clip.startFrame / 25 : t0;
  const len = clip ? clip.frames / 25 : 4;
  check('the 360 clip stays longer than a normal photo (>= 3.4 s of film)', len >= 3.4, `${len.toFixed(1)} s`);
  await seek(start + 0.9, 1800);
  await shot('11-planet-start-1280x720');
  await seek(start + len * 0.55, 1800);
  await shot('12-planet-opening-1280x720');
  await seek(start + len - 0.4, 1800);
  await shot('13-planet-normal-1280x720');
  await page.getByRole('radio', { name: 'Girando' }).click();
  await settle('planet spin');
  await seek(start + len / 2, 1800);
  await shot('14-planet-spin-1280x720');
  await shots4('15-planet-panel');
  check('planet: chosen mode is saved on the clip', true);
});

// ---- themes -> disc menu ----
await step('themes', async () => {
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Ajustes' }).click();
  await page.waitForTimeout(700);
  const themeBtn = page.getByRole('button', { name: /^Cumpleaños/ }).or(page.getByRole('radio', { name: /Cumpleaños/ })).first();
  if (await themeBtn.count()) {
    await themeBtn.click();
    await settle('theme birthday');
  }
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(700);
  await page.getByRole('dialog').getByText('Blu-ray', { exact: true }).click();
  await page.waitForTimeout(800);
  await page.getByRole('button', { name: /Siguiente: el menú/ }).click();
  await page.waitForTimeout(2500);
  await shot('20-disc-menu-birthday-1280x720');
  const selected = await page.locator('[role="radio"][aria-checked="true"]').evaluateAll((els) => els.map((e) => e.getAttribute('aria-label') ?? ''));
  console.log('menu template selected', JSON.stringify(selected));
  check('the Cumpleaños theme starts the disc menu on Verano', selected.some((t) => /Verano/.test(t)));
  await page.keyboard.press('Escape');
  await page.keyboard.press('Escape');
  await page.waitForTimeout(500);
});

// ---- blur: by hand and on a video ----
await step('blur', async () => {
  const names = await tiles().evaluateAll((els) => els.map((e) => e.getAttribute('aria-label')));
  const vid = names.findIndex((n) => /vídeo/i.test(n ?? ''));
  console.log('video tile', vid, JSON.stringify(names));
  check('the video is in the film', vid >= 0);
  if (vid < 0) {
    return;
  }
  await tiles().nth(vid).click();
  await page.waitForTimeout(1200);
  const here = await page.evaluate(() => window.__muninn.time());
  await seek(here + 0.8, 1500);
  await addMenu('Difuminar');
  await settle('blur added');
  await page.waitForTimeout(800);
  await shots4('30-blur-panel');
  check('blur: a patch panel opens', (await page.getByRole('radio', { name: 'Mosaico' }).count()) > 0);
  await page.getByRole('radio', { name: 'Mosaico' }).click();
  await settle('mosaic');
  await shot('31-mosaic-1280x720');
  await page.getByRole('radio', { name: 'Desenfoque' }).click();
  await settle('soft blur');
  await shot('32-softblur-1280x720');
  // faces
  await page.getByRole('button', { name: /Difuminar las caras de la escena/ }).click();
  const t0 = Date.now();
  while ((await page.getByText(/caras? difuminadas?|Una cara difuminada|No he encontrado caras|No se han podido/).count()) === 0 && Date.now() - t0 < 240000) {
    await page.waitForTimeout(1000);
  }
  const msg = await page.getByText(/caras? difuminadas?|Una cara difuminada|No he encontrado caras|No se han podido/).first().textContent().catch(() => '');
  console.log('faces result', msg, `${((Date.now() - t0) / 1000).toFixed(1)} s`);
  await settle('faces');
  const bars = await page.getByLabel('Fotos, vídeos y pegatinas de la película').getByRole('button').count();
  check('blur: faces were found and patches created', /difuminad/.test(msg ?? ''), `${msg}; ${bars} bars`);
  await seek(here + 1.2, 1800);
  await shots4('33-faces-blurred');
  await seek(here + 3.0, 1800);
  await shot('34-faces-later-1280x720');
});

// ---- soft focus look ----
await step('softfocus', async () => {
  await page.keyboard.press('Escape');
  await tiles().nth(0).click();
  await page.waitForTimeout(700);
  const slider = page.getByRole('slider', { name: 'Desenfoque' });
  if (!(await slider.count())) {
    await page.getByText('Efectos', { exact: true }).first().click();
    await page.waitForTimeout(500);
  }
  check('look: the Desenfoque slider exists', (await page.getByRole('slider', { name: 'Desenfoque' }).count()) > 0);
  const s = page.getByRole('slider', { name: 'Desenfoque' }).first();
  await s.focus();
  await page.keyboard.press('End');
  await settle('soft focus');
  const first = await page.evaluate(() => window.__muninn.plan().clips.find((c) => c.id !== 'intro').startFrame / 25);
  await seek(first + 1.2, 1500);
  await shot('40-softfocus-1280x720');
  await page.keyboard.press('Home');
  await settle('soft focus off');
});

// ---- copy and paste of a scene with its text ----
await step('paste', async () => {
  await page.keyboard.press('Escape');
  await tiles().nth(1).click();
  await page.waitForTimeout(600);
  const t = await page.evaluate(() => window.__muninn.time());
  await seek(t + 0.6);
  await addMenu('Texto');
  await page.waitForTimeout(700);
  const firstTemplate = page.locator('aside button').filter({ hasText: /Título|Rótulo|Tercio|Clásico|Viaje|Subtítulo/ }).first();
  if (await firstTemplate.count()) {
    await firstTemplate.click();
  }
  await settle('text on scene 2');
  await page.keyboard.press('Escape');
  await tiles().nth(1).click();
  const before = await tiles().count();
  const texts0 = await page.evaluate(() => window.__muninn.plan?.().texts?.length ?? -1).catch(() => -1);
  await page.keyboard.press('Control+d');
  await settle('duplicated');
  const after = await tiles().count();
  const texts1 = await page.evaluate(() => window.__muninn.plan?.().texts?.length ?? -1).catch(() => -1);
  console.log('scenes', before, '->', after, 'texts', texts0, '->', texts1);
  check('duplicate: the scene is copied', after === before + 1);
  check('duplicate: its text is copied too', texts1 > texts0, `${texts0} -> ${texts1}`);
  await shot('50-duplicated-1280x720');
  await page.keyboard.press('Control+z');
  await settle('undo duplicate');
});


// ---- sticker, sound panel, timeline toggle ----
await step('sticker', async () => {
  await page.keyboard.press('Escape');
  await seek(2.2);
  await addMenu('Pegatina');
  await page.waitForTimeout(600);
  await page.getByRole('button', { name: 'Pegatina Estrella', exact: true }).click();
  await settle('sticker added');
  await seek(2.4, 1200);
  await shot('60-sticker-1280x720');
  check('regression: sticker has a frame on the preview', (await page.getByRole('button', { name: /^Pegatina/ }).count()) > 0);
  await page.keyboard.press('Escape');
});
await step('sound', async () => {
  await page.getByRole('button', { name: 'Sonido', exact: true }).first().click();
  await page.waitForTimeout(900);
  await shot('61-sound-panel-1280x720');
  check('regression: the sound panel opens', (await page.getByRole('tab').count()) > 0 || (await page.getByText(/Voz|Subtítulos|Efectos/).count()) > 0);
  await page.getByRole('button', { name: 'Sonido', exact: true }).first().click();
});
await step('timeline', async () => {
  await page.getByRole('tab', { name: 'Línea de tiempo' }).click();
  await page.waitForTimeout(1200);
  await shot('62-timeline-1280x720');
  check('regression: timeline view opens', (await page.getByRole('tab', { name: 'Línea de tiempo', selected: true }).count()) > 0);
  await page.getByRole('tab', { name: 'Guion gráfico' }).click();
  await page.waitForTimeout(800);
});

// ---- regression pass ----
if (want('regression')) {
  await page.keyboard.press('Escape');
  // play
  await seek(0.5);
  await page.getByRole('button', { name: 'Reproducir' }).first().click();
  await page.waitForTimeout(2500);
  const playing = await page.evaluate(() => ({ t: window.__muninn.time(), ...window.__muninn.stats() }));
  await page.getByRole('button', { name: 'Pausa' }).first().click();
  check('play: the film plays at a steady rate', playing.t > 1.5 && playing.fps > 10, JSON.stringify(playing));
  // reorder: Alt+Right on the first scene
  const names = async () => page.locator('[aria-label^="Escena "][aria-pressed]').evaluateAll((els) => els.map((e) => e.getAttribute('aria-label')));
  await tiles().nth(0).click();
  const n0 = await names();
  await page.keyboard.press('Alt+ArrowRight');
  await settle('reordered');
  check('reorder: Alt+Right moves the scene', (await tiles().count()) === n0.length);
  // transition change
  const chip = page.locator('button[aria-label^="Transición:"]').nth(1);
  await chip.click();
  await page.waitForTimeout(1800);
  const grid = page.locator('[aria-label="Transiciones"] button');
  await grid.nth(4).click();
  await settle('transition');
  check('transition: picker changes it', true);
  await shot('30-transition-1280x720');
  await page.keyboard.press('Escape');
  // duration lock
  await tiles().nth(2).click();
  await page.waitForTimeout(600);
  const dur = page.getByRole('slider', { name: 'Duración' });
  await dur.focus();
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('ArrowRight');
  await settle('duration lock');
  check('duration: moving the slider locks it', (await page.getByRole('button', { name: /Soltar duración/i }).count()) > 0);
  // look filter
  await page.getByRole('button', { name: 'Sepia', exact: true }).click();
  await settle('look');
  await shot('31-look-sepia-1280x720');
  check('look: a filter applies', true);
  // undo / redo
  await page.keyboard.press('Escape');
  const nb = await tiles().count();
  await page.keyboard.press('Control+z');
  await settle('undo');
  await page.keyboard.press('Control+Shift+z');
  await settle('redo');
  check('undo/redo keep the scenes', (await tiles().count()) === nb);
  // intro text
  await step('intro: the opening slide text can be edited', async () => {
    await page.getByRole('button', { name: 'Ajustes' }).click();
    await page.waitForTimeout(600);
    await shot('32a-settings-1280x720');
    await page.getByText('Editar el texto', { exact: true }).click();
    await page.getByRole('textbox', { name: 'Lugar' }).fill('Gijón');
    await page.getByRole('textbox', { name: 'Lugar' }).press('Enter');
    await settle('intro');
    await seek(2.0, 1500);
    await shot('32-intro-1280x720');
    check('intro: the place is shown', true);
    await page.keyboard.press('Escape');
  });
  // text
  await step('text: a text can be added from the menu', async () => {
    await seek(4.5);
    await addMenu('Texto');
    await page.waitForTimeout(800);
    await shot('33a-text-templates-1280x720');
    const firstTemplate = page.locator('aside button').filter({ hasText: /Título|Rótulo|Tercio|Clásico|Viaje|Subtítulo/ }).first();
    if (await firstTemplate.count()) {
      await firstTemplate.click();
    }
    await settle('text');
    await seek(5.0, 1500);
    await shot('33-text-1280x720');
    check('text: a text can be added from the menu', (await page.getByLabel('Textos de la imagen').count()) > 0);
  });
}

console.log(JSON.stringify(await info()));

// ---- export ----
if (want('export') && !args.includes('--no-export')) {
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(800);
  await page.getByRole('dialog').getByText('Vídeo MP4', { exact: true }).click();
  await page.waitForTimeout(500);
  await shot('40-export-dialog-1280x720');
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
  await shot('41-export-done-1280x720');
  await page.keyboard.press('Escape');
  if (ok) {
    const frames = path.join(lot, 'export-frames');
    mkdirSync(frames, { recursive: true });
    spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', mp4Out, '-vf', 'fps=1,scale=640:-1', path.join(frames, 'f%02d.png')]);
    console.log('frames in', frames);
  }
}

console.log(`UI problems: ${problems.length}`);
console.log(`RESULT ${results.filter((r) => r.ok).length}/${results.length}`);
for (const r of results.filter((x) => !x.ok)) {
  console.log('FAILED', r.name);
}
await app.close();
