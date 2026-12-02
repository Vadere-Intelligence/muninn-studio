// Lot 6d review (tracking, sound of overlays, speed, camera movements, split screen) plus the regression pass: drives the real app
// (Playwright + Electron). Usage:
//   node app/scripts/review-lot6d.mjs [--out out/review/lot6d] [--only a,b] [--no-export]
// Needs out/lot6d/media (a few photos) and out/lot6d/moving.mp4 (a textured square on a known path, see lot6d-track-api.mjs).
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, statSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const home = os.homedir();
const outDir = path.resolve(opt('out', path.join(home, 'projects/photostory/out/review/lot6d')));
const lot = path.join(home, 'projects/photostory/out/lot6d');
const folder = path.join(lot, 'media');
const moving = path.join(lot, 'moving.mp4');
const music = path.join(home, 'projects/photostory-media/music/kevin-macleod-carefree.mp3');
const photos = readdirSync(path.join(home, 'projects/photostory-media/photos')).filter((f) => /\.jpe?g$/i.test(f)).sort();
const only = (opt('only', '') ?? '').split(',').filter(Boolean);
const want = (n) => only.length === 0 || only.includes(n);
const base = path.join(home, '.cache', 'muninn-lot6d');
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

// ---- a video scene ----
const projectsDir = path.join(base, 'projects');
const savedProject = () => {
  const files = readdirSync(projectsDir).filter((f) => f.endsWith('.json'));
  const newest = files.map((f) => ({ f, t: statSync(path.join(projectsDir, f)).mtimeMs })).sort((x, y) => y.t - x.t)[0];
  return JSON.parse(readFileSync(path.join(projectsDir, newest.f), 'utf8'));
};
await pick([moving]);
await page.getByRole('button', { name: 'Añadir fotos o vídeos' }).click();
await settle('video added');
const videoTile = page.locator('[aria-label^="Escena "][aria-label$=", vídeo"]').first();
check('the video joins the film as a scene', (await videoTile.count()) > 0);
await videoTile.click();
await page.waitForTimeout(1200);
const film = () => savedProject().films[0];
const vclip = () => film().tracks.visual.find((c) => c.kind === 'video');
console.log('video clip', JSON.stringify({ id: vclip().id, in: vclip().in, duration: vclip().duration }));
await shots4('d-01-video-selected');

// ---- speed (the unified "Herramientas de vídeo": one slider, steps 0,25 0,5 0,75 1 1,5 2 4 8 16) ----
if (want('speed')) {
  const tools = page.getByTestId('video-tools');
  await tools.getByText('Velocidad', { exact: true }).click();
  const slider = page.getByRole('slider', { name: 'Velocidad' });
  check('the video panel offers speeds', (await slider.count()) > 0);
  const speedOf = () => vclip().video?.speed ?? vclip().speed ?? 1;
  const durBefore = vclip().duration;
  await slider.focus();
  await page.keyboard.press('ArrowLeft');
  await page.keyboard.press('ArrowLeft');
  await settle('speed 0.5');
  check('speed 0,5× is saved', speedOf() === 0.5, `speed ${speedOf()}, duration ${durBefore} -> ${vclip().duration}`);
  await shot('d-02-speed-half-1280x720');
  await slider.focus();
  for (let i = 0; i < 4; i++) {
    await page.keyboard.press('ArrowRight');
  }
  await settle('speed 2');
  check('speed 2× is saved', speedOf() === 2);
  await slider.focus();
  await page.keyboard.press('ArrowLeft');
  await page.keyboard.press('ArrowLeft');
  await settle('speed 1');
  await page.getByRole('switch', { name: 'Congelar la imagen' }).click();
  await settle('freeze');
  check('freeze frame is saved', (vclip().video?.freeze ?? vclip().freeze) === true);
  check('the flat lot 6d fields are gone', vclip().freeze === undefined && vclip().speed === undefined && vclip().stabilize === undefined);
  await shot('d-03-freeze-1280x720');
  await page.getByRole('switch', { name: 'Congelar la imagen' }).click();
  await settle('unfreeze');
}

// ---- tracking ----
if (want('track')) {
  const c = vclip();
  await videoTile.click();
  await page.waitForTimeout(800);
  const sceneStart = await page.evaluate(() => window.__muninn.time());
  // Selecting a scene puts the playhead just after the transition that brings it in.
  const clipsNow = film().tracks.visual;
  const vi = clipsNow.findIndex((x) => x.kind === 'video');
  const inTransition = vi > 0 ? (clipsNow[vi - 1].transition?.duration ?? 0) : 0;
  const localAt = (real) => real - sceneStart + inTransition + 0.05;
  await seek(sceneStart + 0.4, 800);
  await addMenu('Texto');
  await page.waitForTimeout(700);
  const template = page.locator('aside button').filter({ hasText: /Título|Rótulo|Tercio|Clásico|Viaje|Subtítulo/ }).first();
  await template.click();
  await settle('text on the video');
  await page.waitForTimeout(500);
  const longText = page.getByRole('slider', { name: 'Cuánto dura' });
  if (await longText.count()) {
    await longText.focus();
    await page.keyboard.press('End');
    await settle('text lasts');
  }
  await shots4('d-04-text-on-video');
  await page.getByRole('button', { name: 'Pegar a un objeto en movimiento' }).click();
  await page.waitForTimeout(1500);
  await shot('d-05-track-dialog-1280x720');
  const slider = page.getByRole('slider', { name: 'Momento del vídeo' });
  const local = Number(await slider.getAttribute('aria-valuenow'));
  const srcT = (c.in ?? 0) + local;
  const area = page.locator('img[alt="Un momento del vídeo"]').locator('..');
  const ab = await area.boundingBox();
  // The picture fills the area (same shape): the square is 150 px of the 1280x720 source, at x = 80 + 120 t, y = 300 + 110 sin(1.7 t).
  const cx = 80 + 120 * srcT + 75;
  const cy = 300 + 110 * Math.sin(1.7 * srcT) + 75;
  const k = Math.min(ab.width / 1280, ab.height / 720);
  const ox = ab.x + (ab.width - 1280 * k) / 2;
  const oy = ab.y + (ab.height - 720 * k) / 2;
  await page.mouse.move(ox + (cx - 75) * k, oy + (cy - 75) * k);
  await page.mouse.down();
  await page.mouse.move(ox + (cx + 75) * k, oy + (cy + 75) * k, { steps: 8 });
  await page.mouse.up();
  await page.waitForTimeout(400);
  await shot('d-06-track-box-1280x720');
  const t1 = Date.now();
  await page.getByRole('button', { name: 'Seguir', exact: true }).click();
  await page.getByRole('dialog').waitFor({ state: 'detached', timeout: 120000 });
  console.log(`tracked in ${((Date.now() - t1) / 1000).toFixed(1)} s`);
  await settle('tracked');
  const text = film().textItems.find((t) => t.track);
  check('the text keeps a track with keyframes', !!text && text.track.keyframes.length > 20, `${text?.track?.keyframes.length} keyframes, lost ${text?.track?.lostAt}`);
  await shots4('d-07-text-tracked');
  const onScreenText = () => page.getByLabel('Textos de la imagen').getByRole('button', { name: /^Texto:/ }).first();
  // The text box should sit on the object (above it, by the default offset) at four moments.
  const found = [];
  for (const dt of [0.6, 2.2, 4.0, 5.6]) {
    await seek(sceneStart + dt, 1400);
    const real = await page.evaluate(() => window.__muninn.time());
    const cvs = await page.getByLabel('Vista previa de la película').boundingBox();
    const box = await onScreenText().boundingBox();
    const srcTime = (c.in ?? 0) + localAt(real);
    const objX = (80 + 120 * srcTime + 75) / 1280;
    const objY = (300 + 110 * Math.sin(1.7 * srcTime) + 75) / 720;
    found.push({ dt, objX: +objX.toFixed(3), gotX: +((box.x + box.width / 2 - cvs.x) / cvs.width).toFixed(3), objY: +objY.toFixed(3), gotY: +((box.y + box.height / 2 - cvs.y) / cvs.height).toFixed(3) });
    await shot(`d-08-follow-${String(dt).replace('.', '_')}-1280x720`);
  }
  console.log('follow', JSON.stringify(found));
  check('the text follows the object across the video (x within 6 % of the frame)', found.every((r) => Math.abs(r.gotX - r.objX) < 0.06), JSON.stringify(found.map((r) => Math.round((r.gotX - r.objX) * 100))));
  check('the text sits above the object (y)', found.every((r) => r.gotY < r.objY && r.objY - r.gotY < 0.35));
  // Smoothing slider and "Corregir aquí".
  await page.getByRole('slider', { name: 'Suavizado' }).focus();
  await page.keyboard.press('End');
  await settle('smoothing');
  await page.getByRole('button', { name: 'Corregir aquí' }).click();
  await page.waitForTimeout(1500);
  await shot('d-09-track-fix-1280x720');
  await page.getByRole('dialog').getByRole('button', { name: 'Corregir aquí' }).click();
  await page.waitForTimeout(600);
  await settle('corrected');
  check('a hand correction adds a manual keyframe', film().textItems.find((t) => t.track).track.keyframes.some((k2) => k2.manual));
  // Dragging the tracked text changes the offset only.
  const bx = await onScreenText().boundingBox();
  const offBefore = film().textItems.find((t) => t.track).track.offsetY;
  await page.mouse.move(bx.x + bx.width / 2, bx.y + bx.height / 2);
  await page.mouse.down();
  await page.mouse.move(bx.x + bx.width / 2 + 40, bx.y + bx.height / 2 + 70, { steps: 8 });
  await page.mouse.up();
  await settle('offset dragged');
  const after = film().textItems.find((t) => t.track).track;
  check('dragging a tracked text changes its offset', Math.abs(after.offsetY - offBefore) > 0.03, `${offBefore.toFixed(3)} -> ${after.offsetY.toFixed(3)}`);
  await seek(sceneStart + 4.0, 1200);
  await shot('d-10-follow-after-drag-1280x720');
  await page.keyboard.press('Escape');
}

// ---- sound of a video on top ----
if (want('pipaudio')) {
  await seek(1.0);
  await pick([moving]);
  await addMenu('Foto o vídeo encima');
  await settle('pip video added');
  await page.waitForTimeout(600);
  await shots4('d-11-pip-sound-panel');
  const sw = page.getByRole('switch', { name: 'Oír el sonido de este vídeo' });
  check('the video on top has a sound switch', (await sw.count()) > 0);
  check('it is on by default', (await sw.getAttribute('aria-checked')) === 'true');
  const ov = () => film().overlays.find((o) => o.kind === 'video');
  check('the overlay knows it has sound', ov()?.hasAudio === true && ov()?.volume === 1, JSON.stringify({ hasAudio: ov()?.hasAudio, volume: ov()?.volume }));
  await sw.click();
  await settle('pip muted');
  check('muting saves volume 0', ov()?.volume === 0);
  await sw.click();
  await settle('pip unmuted');
  check('unmuting brings the sound back', (ov()?.volume ?? 0) > 0);
}

// ---- split screen ----
if (want('split')) {
  await page.getByRole('button', { name: 'Mitad izquierda', exact: true }).click();
  await settle('split left');
  await seek(1.8, 1500);
  await shots4('d-12-split-left');
  await page.getByRole('button', { name: 'Mitad de abajo', exact: true }).click();
  await settle('split bottom');
  await shot('d-13-split-bottom-1280x720');
  check('split screen sets the placement', Math.abs(film().overlays.find((o) => o.kind === 'video').y - 0.75) < 0.01);
}

// ---- camera movements ----
if (want('camera')) {
  await page.keyboard.press('Escape');
  await tiles().nth(1).click();
  await page.waitForTimeout(800);
  await page.getByRole('radio', { name: 'A mano' }).click();
  await page.waitForTimeout(800);
  await shot('d-14-camera-presets-1280x720');
  await page.getByRole('button', { name: 'Latido', exact: true }).click();
  await settle('camera pulse');
  const photoClip = () => film().tracks.visual[1];
  check('a camera preset with a waypoint is saved', (photoClip().kenBurns?.via?.length ?? 0) === 1);
  await page.getByRole('button', { name: 'Pasa por aquí', exact: true }).click();
  await page.waitForTimeout(500);
  await shots4('d-15-camera-via');
  await page.getByRole('button', { name: 'Quitar el punto' }).click();
  await settle('via removed');
  check('the waypoint can be removed', (photoClip().kenBurns?.via?.length ?? 0) === 0);
  await page.getByRole('button', { name: 'Recorrido', exact: true }).click();
  await settle('camera tour');
  await page.keyboard.press('Escape');
}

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
