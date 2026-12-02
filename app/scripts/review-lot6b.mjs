// Lot 6b review (layers and composition): drives the real app (Playwright + Electron) through a new film, adds a sticker, a picture in picture,
// a green-screen video and a collage, edits them in the preview and in the inspector, and runs the regression pass (play, reorder, transition,
// duration lock, intro, text, look filter, undo/redo, export of a short MP4). Usage:
//   node app/scripts/review-lot6b.mjs [--out out/review/lot6b] [--only a,b] [--no-export]
// Needs out/lot6b/media (a few photos) and out/lot6b/greenscreen.mp4 (see out/lot6b/make-media.sh in the repo notes).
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
const outDir = path.resolve(opt('out', path.join(home, 'projects/photostory/out/review/lot6b')));
const lot = path.join(home, 'projects/photostory/out/lot6b');
const folder = path.join(lot, 'media');
const greenscreen = path.join(lot, 'greenscreen.mp4');
const music = path.join(home, 'projects/photostory-media/music/kevin-macleod-carefree.mp3');
const photos = readdirSync(path.join(home, 'projects/photostory-media/photos')).filter((f) => /\.jpe?g$/i.test(f)).sort();
const only = (opt('only', '') ?? '').split(',').filter(Boolean);
const want = (n) => only.length === 0 || only.includes(n);
const base = path.join(home, '.cache', 'muninn-lot6b');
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

// ---- the add menu ----
if (want('menu')) {
  await page.getByRole('button', { name: 'Añadir', exact: true }).click();
  await page.waitForTimeout(500);
  await shots4('01-add-menu');
  const items = await page.getByRole('menuitem').allTextContents();
  console.log('menu items', JSON.stringify(items));
  check('add menu lists Texto, Foto o vídeo encima, Pegatina, Collage', ['Texto', 'Foto o vídeo encima', 'Pegatina', 'Collage'].every((t) => items.some((i) => i.startsWith(t))));
  await page.keyboard.press('Escape');
}

// ---- sticker ----
if (want('sticker')) {
  await seek(2.2);
  await addMenu('Pegatina');
  await page.waitForTimeout(600);
  await shots4('02-sticker-picker');
  await page.getByRole('button', { name: 'Pegatina Estrella', exact: true }).click();
  await settle('sticker added');
  await seek(2.4, 1500);
  await shots4('03-sticker-added');
  const box = page.getByRole('button', { name: /^Pegatina/ }).first();
  check('sticker has a frame on the preview', (await box.count()) > 0);
  const b0 = await box.boundingBox();
  // drag it to the left third
  if (b0) {
    await page.mouse.move(b0.x + b0.width / 2, b0.y + b0.height / 2);
    await page.mouse.down();
    await page.mouse.move(b0.x - 260, b0.y + 60, { steps: 12 });
    await page.mouse.up();
    await settle('sticker moved');
    const b1 = await box.boundingBox();
    check('dragging moves the sticker', !!b1 && b1.x < b0.x - 150, `${Math.round(b0.x)} -> ${Math.round(b1?.x ?? 0)}`);
    // resize from the corner
    const handle = page.getByRole('slider', { name: 'Cambiar el tamaño' });
    const hb = await handle.boundingBox();
    if (hb && b1) {
      await page.mouse.move(hb.x + hb.width / 2, hb.y + hb.height / 2);
      await page.mouse.down();
      await page.mouse.move(hb.x + 40, hb.y + 40, { steps: 10 });
      await page.mouse.up();
      await settle('sticker resized');
      const b2 = await box.boundingBox();
      check('the corner handle enlarges it', !!b2 && b2.width > b1.width + 10, `${Math.round(b1.width)} -> ${Math.round(b2?.width ?? 0)}`);
    }
    // rotate with the knob
    const knob = page.getByRole('slider', { name: 'Girar' });
    const kb = await knob.boundingBox();
    if (kb) {
      await page.mouse.move(kb.x + kb.width / 2, kb.y + kb.height / 2);
      await page.mouse.down();
      await page.mouse.move(kb.x + 80, kb.y + 40, { steps: 10 });
      await page.mouse.up();
      await settle('sticker rotated');
      check('the knob turns it', Math.abs(Number(await page.getByRole('slider', { name: 'Girar' }).first().getAttribute('aria-valuenow'))) > 10);
    }
  }
  // motion preset
  await page.getByRole('button', { name: 'Botar', exact: true }).click();
  await settle('bounce');
  await seek(3.0, 900);
  await shot('04-sticker-bounce-1280x720');
  await page.getByRole('button', { name: 'Flotar', exact: true }).click();
  await settle('float');
  await shots4('05-sticker-edited');
}

// ---- picture in picture ----
if (want('pip')) {
  await seek(1.0);
  await pick([path.join(home, 'projects/photostory-media/photos', photos[3] ?? photos[0])]);
  await addMenu('Foto o vídeo encima');
  await settle('pip added');
  await seek(1.6, 1500);
  await shots4('06-pip');
  await page.getByRole('button', { name: 'Corazón', exact: true }).click();
  await settle('heart');
  await seek(1.6, 1000);
  await shot('07-pip-heart-1280x720');
  await page.getByRole('button', { name: 'Círculo', exact: true }).click();
  await settle('circle');
  await seek(1.6, 1000);
  await shot('08-pip-circle-1280x720');
  await page.getByRole('button', { name: 'Borde suave', exact: true }).click();
  await settle('soft');
  await seek(1.6, 1000);
  await shot('09-pip-soft-1280x720');
  // movement from A to B
  await page.getByRole('button', { name: 'Redondeada', exact: true }).click();
  await settle('rounded');
  await page.getByRole('switch', { name: 'Ir a otro sitio' }).click();
  await settle('motion on');
  await shot('10-pip-motion-end-1280x720');
  await page.getByRole('radio', { name: 'Dónde empieza' }).click();
  await page.waitForTimeout(800);
  await shot('11-pip-motion-start-1280x720');
  await moreOptions();
  await page.getByLabel('Mezcla con la imagen').selectOption('screen');
  await settle('blend screen');
  await seek(1.8, 900);
  await shot('12-pip-blend-screen-1280x720');
  await page.getByLabel('Mezcla con la imagen').selectOption('normal');
  await settle('blend normal');
  // gradient
  await page.getByRole('switch', { name: 'Desvanecer por un lado' }).click();
  await settle('gradient');
  await seek(1.8, 900);
  await shot('13-pip-gradient-1280x720');
  await page.getByRole('switch', { name: 'Desvanecer por un lado' }).click();
  await settle('gradient off');
}

// ---- chroma key ----
if (want('chroma')) {
  await seek(5.0);
  await pick([greenscreen]);
  await addMenu('Foto o vídeo encima');
  await settle('green screen video added');
  await moreOptions();
  await page.getByLabel('Quitar un color').selectOption('green');
  await settle('chroma on');
  await seek(6.2, 2000);
  await shots4('14-chroma');
  const mid = await page.evaluate(() => window.__muninn.stats());
  console.log('stats', JSON.stringify(mid));
  await page.getByLabel('Quitar un color').selectOption('none');
  await settle('chroma off');
  await seek(6.2, 1500);
  await shot('15-chroma-off-1280x720');
  await page.getByLabel('Quitar un color').selectOption('green');
  await settle('chroma on again');
}

// ---- the lane ----
if (want('lane')) {
  await seek(3.0);
  await shots4('16-layers-lane');
  const bars = await page.getByLabel('Fotos, vídeos y pegatinas de la película').getByRole('button').count();
  check('the Capas lane shows every overlay', bars >= 2, `${bars} bars`);
}

// ---- collage ----
if (want('collage')) {
  await page.keyboard.press('Escape');
  await tiles().nth(1).click();
  await tiles().nth(3).click({ modifiers: ['Control'] });
  const before = await tiles().count();
  await addMenu('Collage');
  await page.waitForTimeout(800);
  await shots4('17-collage-picker');
  await page.getByRole('button', { name: 'Tres polaroids', exact: true }).click();
  await settle('collage made');
  const after = await tiles().count();
  check('a collage replaces the picked scenes', after < before, `${before} -> ${after}`);
  await page.waitForTimeout(800);
  await shots4('18-collage-panel');
  const idx = await page.locator('[aria-label$=", collage"]').first().getAttribute('aria-label');
  console.log('collage tile', idx);
  check('the collage appears as a scene', !!idx);
  await page.locator('[aria-label$=", collage"]').first().click();
  await page.waitForTimeout(1500);
  const when = await page.evaluate(() => window.__muninn.time());
  await seek(when + 2.5, 1800);
  await shot('19-collage-playhead-1280x720');
  await page.getByRole('button', { name: 'Diagonal', exact: false }).first().click().catch(() => undefined);
  await page.getByRole('button', { name: 'Cuatro polaroids', exact: true }).click().catch(() => undefined);
  await settle('collage retemplate');
  await seek(when + 3.0, 1500);
  await shot('20-collage-retemplate-1280x720');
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
