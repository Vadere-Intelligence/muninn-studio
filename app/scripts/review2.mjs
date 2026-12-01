// Drives the real app (Playwright + Electron) through the step-2 editing flow and takes the review screenshots.
// Usage: node app/scripts/review2.mjs [--out out/review/app2] [--open project.json] [--folder DIR] [--only a,b] [--iso-out path]
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const repo = path.resolve(appDir, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const outDir = path.resolve(repo, opt('out', 'out/review/app2'));
const media = path.join(os.homedir(), 'projects/photostory-media');
const folder = opt('folder', media);
const songs = readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort().map((f) => path.join(media, 'music', f));
const base = path.join(os.homedir(), '.cache', 'muninn-review2');
mkdirSync(base, { recursive: true });
const userData = mkdtempSync(path.join(base, 'ud-'));
const projectsDir = path.join(base, 'projects');
mkdirSync(projectsDir, { recursive: true });
mkdirSync(outDir, { recursive: true });
const isoOut = opt('iso-out', path.join(repo, 'out', 'disc-app', 'muninn-app-test.iso'));
const mp4Out = path.join(base, 'export-test.mp4');
const only = opt('only', '')?.split(',').filter(Boolean) ?? [];
const want = (name) => only.length === 0 || only.includes(name);

const app = await electron.launch({
  executablePath: require('electron'),
  args: ['--no-sandbox', appDir],
  env: { ...process.env, MUNINN_USER_DATA: userData, MUNINN_PROJECTS: projectsDir },
});
const page = await app.firstWindow();
page.on('console', (m) => (m.text().startsWith('[perf]') && console.log(m.text())) || (m.type() === 'error' || m.type() === 'warning') && console.log(`[ui:${m.type()}] ${m.text().slice(0, 300)}`));
page.on('pageerror', (e) => console.log(`[ui:error] ${e.message}`));
page.setDefaultTimeout(20000);
await page.waitForLoadState('domcontentloaded');
// The first-run check screen (shown on a fresh profile): go through it.
await page.getByRole('button', { name: 'Empezar' }).click({ timeout: 6000 }).catch(() => undefined);

const size = async (w, h) => {
  curSize = `${w}x${h}`;
  await app.evaluate(({ BrowserWindow }, [cw, ch]) => BrowserWindow.getAllWindows()[0].setContentSize(cw, ch), [w, h]);
  await page.waitForTimeout(600);
};
let curSize = '';
const shot = async (name) => {
  const m = name.match(/(\d+)x(\d+)$/);
  if (m && curSize !== m[0]) {
    await size(Number(m[1]), Number(m[2]));
  }
  const file = path.join(outDir, `${name}.png`);
  let b64 = null;
  for (let attempt = 0; attempt < 6 && !b64; attempt++) {
    try {
      b64 = await app.evaluate(async ({ BrowserWindow }) => (await BrowserWindow.getAllWindows()[0].webContents.capturePage()).toPNG().toString('base64'));
    } catch (e) {
      await page.waitForTimeout(800);
    }
  }
  writeFileSync(file, Buffer.from(b64, 'base64'));
  console.log('shot', path.basename(file));
};
const theme = async (t) => {
  await page.evaluate((v) => { document.documentElement.dataset.theme = v; }, t);
  await page.waitForTimeout(250);
};
/** Screenshot at both sizes, dark and light. */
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
  // wait for the "Actualizando…/Guardando…" badge to go back to "Guardado"
  await page.waitForTimeout(400);
  await page.getByRole('status').filter({ hasText: 'Guardado' }).waitFor({ timeout: 240000 });
  await page.waitForTimeout(500);
  if (label) {
    console.log('settled', label);
  }
};
const filmInfo = () => page.evaluate(() => ({ duration: window.__muninn.duration(), time: window.__muninn.time() }));

await app.evaluate(({ dialog }, [dir, songList, mp4, iso]) => {
  dialog.showOpenDialog = async (_w, options) => {
    if (options.properties?.includes('openDirectory')) {
      return { canceled: false, filePaths: [dir] };
    }
    if (options.title?.includes('proyecto')) {
      return { canceled: false, filePaths: [globalThis.__otherProject ?? ''] };
    }
    return { canceled: false, filePaths: songList };
  };
  dialog.showSaveDialog = async (_w, options) => ({ canceled: false, filePath: options.title?.includes('disco') ? iso : mp4 });
}, [folder, songs, mp4Out, isoOut]);

// ---- open or create ----
await size(1280, 720);
await theme('dark');
const openPath = opt('open', null);
const t0 = Date.now();
if (openPath) {
  await app.evaluate(({ dialog }, p) => {
    dialog.showOpenDialog = async () => ({ canceled: false, filePaths: [p] });
  }, path.resolve(openPath));
  await page.keyboard.press('Control+o');
} else {
  await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
  await page.getByText('Arrastra tus canciones aquí').click();
  await page.waitForTimeout(2500);
  await shots4('00-start-ready');
  await page.getByRole('button', { name: /Crear película/ }).click();
}
while ((await page.getByLabel('Vista previa de la película').count()) === 0) {
  if ((Date.now() - t0) / 1000 > 1500) {
    throw new Error('Opening the project took more than 25 minutes');
  }
  await page.waitForTimeout(500);
}
console.log(`editor ready in ${((Date.now() - t0) / 1000).toFixed(1)} s`);
await page.waitForTimeout(1500);
await settle('initial');
const first = await filmInfo();
console.log('FILM LENGTH', first.duration.toFixed(1), 's');

if (want('editor')) {
  await shots4('10-editor');
}

// ---- helpers over the storyboard ----
const tiles = () => page.locator('[aria-label^="Escena "][aria-pressed]');
const chips = () => page.locator('button[aria-label^="Transición:"]');

if (want('title')) {
  await page.getByRole('button', { name: /Nombre de la película/ }).click();
  await page.keyboard.press('Control+a');
  await page.keyboard.type('Nuestro viaje de 2026');
  await page.keyboard.press('Enter');
  await settle('title');
  await shot('11-title-renamed-1280x720');
}

if (want('select')) {
  await tiles().nth(2).click();
  await page.waitForTimeout(700);
  await shots4('12-clip-inspector');
  // duration: focus the slider and move it, which locks it
  const slider = page.getByRole('slider', { name: 'Duración' });
  await slider.focus();
  for (let i = 0; i < 4; i++) {
    await page.keyboard.press('ArrowRight');
  }
  await settle('duration');
  await shot('13-clip-duration-locked-1280x720');
  // framing by hand
  await page.getByRole('radio', { name: 'A mano' }).click();
  await settle('framing');
  await page.waitForTimeout(500);
  await shots4('14-clip-framing');
  await page.getByRole('button', { name: /¿Por qué esta foto\?/ }).click();
  await page.waitForTimeout(400);
  await shot('15-clip-why-1280x720');
}

if (want('multi')) {
  await tiles().nth(4).click();
  await tiles().nth(6).click({ modifiers: ['Control'] });
  await page.waitForTimeout(500);
  await shot('16-multi-select-1280x720');
}

if (want('transition')) {
  await chips().nth(3).click();
  await page.waitForTimeout(2500);
  await shots4('17-transition-picker');
  const tilesGrid = page.locator('[aria-label="Transiciones"] button');
  const n = await tilesGrid.count();
  console.log('transition tiles', n);
  await tilesGrid.nth(Math.min(5, n - 1)).hover();
  await page.waitForTimeout(500);
  await shot('18-transition-hover-1280x720');
  await tilesGrid.nth(Math.min(5, n - 1)).click();
  await settle('transition picked');
  await page.waitForTimeout(2500);
  await shot('19-transition-picked-1280x720');
}

if (want('reorder')) {
  await page.keyboard.press('Escape');
  const boxA = await tiles().nth(1).boundingBox();
  const boxB = await tiles().nth(4).boundingBox();
  const before = await tiles().nth(1).getAttribute('aria-label');
  await page.mouse.move(boxA.x + boxA.width / 2, boxA.y + boxA.height / 2);
  await page.mouse.down();
  await page.mouse.move(boxA.x + 60, boxA.y + 4, { steps: 4 });
  await page.mouse.move(boxB.x + boxB.width, boxB.y + boxB.height / 2, { steps: 14 });
  await page.waitForTimeout(250);
  await shot('20-reorder-dragging-1280x720');
  await page.mouse.up();
  await settle('reorder');
  await shot('21-reorder-done-1280x720');
  console.log('reorder: tile 1 was', before, 'now', await tiles().nth(1).getAttribute('aria-label'));
}

if (want('intro')) {
  await page.getByRole('button', { name: 'Portada con el lugar y la fecha' }).click();
  await page.waitForTimeout(500);
  const place = page.getByRole('textbox', { name: 'Lugar' });
  await place.fill('Port Louis');
  await page.getByRole('textbox', { name: 'Fecha' }).fill('Verano de 2026');
  await settle('intro');
  await shots4('22-intro-inspector');
}

if (want('music')) {
  await page.keyboard.press('Escape');
  await page.mouse.click(10, 10);
  await shot('23-music-lane-1280x720');
}

if (want('excluded')) {
  // take a scene out first (Delete): it appears in "Fuera" and can be brought back in its place
  await page.keyboard.press('Escape');
  await tiles().nth(5).click();
  await page.keyboard.press('Delete');
  await settle('removed');
  await shot('23b-removed-toast-1280x720');
  await page.getByRole('button', { name: /Fuera/ }).click();
  await page.waitForTimeout(1800);
  await shots4('24-excluded');
  const before = await tiles().count();
  await page.getByRole('button', { name: /^Añadir .+\.\w+$/ }).first().click();
  await page.getByText(/Añadida a la película/).first().waitFor({ timeout: 60000 });
  await settle('excluded add');
  await shot('24c-excluded-after-add-1280x720');
  await page.keyboard.press('Escape');
  await page.waitForTimeout(500);
  console.log('scenes before/after adding an excluded photo', before, await tiles().count());
  await shot('25-excluded-added-1280x720');
}

if (want('undo')) {
  const n0 = await tiles().count();
  await page.keyboard.press('Control+z');
  await settle('undo');
  const n1 = await tiles().count();
  await page.keyboard.press('Control+Shift+z');
  await settle('redo');
  const n2 = await tiles().count();
  console.log('undo/redo scene counts', n0, n1, n2);
  await shot('26-after-undo-redo-1280x720');
}

if (want('settings')) {
  await page.getByRole('button', { name: 'Ajustes' }).click();
  await page.waitForTimeout(500);
  await shots4('27-settings');
  // fixed pace: 1 s per photo so the exports are quick
  await page.getByRole('group', { name: 'Tiempo por foto' }).or(page.getByRole('radiogroup', { name: 'Tiempo por foto' })).getByText('Fijo').click();
  await settle('pace fixed');
  const slider = page.getByRole('slider', { name: 'Tiempo por foto' });
  await slider.focus();
  await page.keyboard.press('Home');
  await settle('pace 1s');
  console.log('film after pace 1 s', JSON.stringify(await filmInfo()));
  await shot('28-settings-pace-1280x720');
  await page.getByRole('button', { name: 'Variar las transiciones' }).click();
  await settle('vary');
  await page.keyboard.press('Escape');
}

if (want('video')) {
  const videoTile = page.locator('[aria-label$=", vídeo"]').first();
  if ((await videoTile.count()) > 0) {
    await videoTile.click();
    await page.evaluate(() => window.__muninn.seek(window.__muninn.time() + 2.5));
    await page.waitForTimeout(3000);
    console.log('video stats', JSON.stringify(await page.evaluate(() => ({ t: window.__muninn.time(), ...window.__muninn.stats() }))));
    await shots4('29-video-inspector');
  } else {
    console.log('no video tile');
  }
}

if (want('dbg')) {
  await page.evaluate(() => window.__muninn.seek(221));
  for (let i = 0; i < 6; i++) {
    await page.waitForTimeout(1000);
    console.log('dbg', JSON.stringify(await page.evaluate(() => ({ t: window.__muninn.time(), ...window.__muninn.stats(), d: window.__muninn.debug() }))));
  }
  await page.evaluate(() => window.__muninn.play());
  for (let i = 0; i < 4; i++) {
    await page.waitForTimeout(1000);
    console.log('dbg play', JSON.stringify(await page.evaluate(() => ({ t: window.__muninn.time(), ...window.__muninn.stats() }))));
  }
  await shot('98-dbg-1280x720');
}

if (want('export')) {
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(600);
  await shots4('30-export-mp4');
  await page.getByRole('radio', { name: 'Disco Blu-ray' }).or(page.getByText('Disco Blu-ray')).first().click();
  await page.waitForTimeout(2500);
  await shots4('31-export-bluray');
  await page.getByRole('radio', { name: '4K Ultra HD' }).or(page.getByText('4K Ultra HD')).first().click();
  await page.waitForTimeout(2000);
  await shot('32-export-bluray-uhd-1280x720');
  // back to MP4 and export
  await page.getByText('Vídeo MP4').first().click();
  await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
  const e0 = Date.now();
  let k = 0;
  while ((await page.getByText(/Tu película está lista|Tu disco está listo/).count()) === 0 && (await page.getByText(/No ha podido crearse/).count()) === 0) {
    if (k % 3 === 0) {
      await shot(`33-mp4-running-${String(k).padStart(2, '0')}`);
    }
    k++;
    if ((Date.now() - e0) / 1000 > 900) {
      throw new Error('MP4 export took more than 15 minutes');
    }
    await page.waitForTimeout(2000);
  }
  console.log(`mp4 export finished in ${((Date.now() - e0) / 1000).toFixed(1)} s, exists: ${existsSync(mp4Out)}`);
  await shot('34-mp4-done-1280x720');
  await page.keyboard.press('Escape');
}

if (want('disc')) {
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.getByText('Disco Blu-ray').first().click();
  await page.waitForTimeout(1500);
  mkdirSync(path.dirname(isoOut), { recursive: true });
  await page.getByRole('button', { name: 'Crear el disco' }).click();
  const d0 = Date.now();
  let k = 0;
  while ((await page.getByText(/Tu película está lista|Tu disco está listo/).count()) === 0 && (await page.getByText(/No ha podido crearse/).count()) === 0) {
    if (k % 4 === 0) {
      await shot(`35-disc-running-${String(k).padStart(3, '0')}`);
    }
    k++;
    if ((Date.now() - d0) / 1000 > 2400) {
      throw new Error('Disc took more than 40 minutes');
    }
    await page.waitForTimeout(3000);
  }
  console.log(`disc finished in ${((Date.now() - d0) / 1000).toFixed(1)} s, exists: ${existsSync(isoOut)}`);
  await shot('36-disc-done-1280x720');
  await page.keyboard.press('Escape');
}

await shot('99-final-1280x720');
await app.close();
