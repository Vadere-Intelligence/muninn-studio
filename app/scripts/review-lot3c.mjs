// Lot 3c review (colourising black and white photos, processed photos in the preview): drives the real app (Playwright + Electron) over a small album
// built from out/lot3c/src (grey and sepia copies made by hand), then a short regression pass (new project, play, edit, filter, export a short MP4).
// Usage: node app/scripts/review-lot3c.mjs [--out out/review/lot3c] [--skip-export]
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const home = os.homedir();
const outDir = opt('out', path.join(home, 'projects/photostory/out/review/lot3c'));
const data = path.join(home, 'projects/photostory/out/lot3c/src');
const media = path.join(home, 'projects/photostory-media');
const base = path.join(home, '.cache', 'muninn-lot3c');
rmSync(base, { recursive: true, force: true });
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });

const album = path.join(base, 'album');
mkdirSync(album, { recursive: true });
const picks = [
  [path.join(data, 'Fishmonger_smiling.bw.jpg'), 'a-bw-fishmonger.jpg'],
  [path.join(data, 'Laotian_man_at_the_temple.sepia.jpg'), 'b-sepia-laotian.jpg'],
  [path.join(data, 'ALPINE_MEADOW_-_NARA_-_54488.bw.jpg'), 'c-bw-alpine.jpg'],
  [path.join(data, 'Smiling_woman_pink_shirt.bw.jpg'), 'd-bw-pink.jpg'],
  [path.join(media, 'photos', 'Bennett_Lake.jpg'), 'e-colour-lake.jpg'],
  [path.join(media, 'photos', 'Pizza_12.jpg'), 'f-colour-pizza.jpg'],
];
for (const [src, name] of picks) {
  copyFileSync(src, path.join(album, name));
}
const song = path.join(media, 'music', readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort()[0]);
const mp4 = path.join(outDir, 'lot3c-export.mp4');
const cache = path.join(base, 'cache');

const userData = mkdtempSync(path.join(base, 'ud-'));
const app = await electron.launch({
  executablePath: require('electron'),
  args: ['--no-sandbox', appDir],
  env: { ...process.env, MUNINN_USER_DATA: userData, MUNINN_APP_CACHE: cache, MUNINN_PROJECTS: path.join(base, 'projects') },
});
const page = await app.firstWindow();
const problems = [];
page.on('console', (m) => {
  if (m.type() === 'error') {
    problems.push(m.text().slice(0, 300));
    console.log(`[ui:error] ${m.text().slice(0, 300)}`);
  }
});
page.on('pageerror', (e) => {
  problems.push(e.message);
  console.log(`[ui:pageerror] ${e.message}`);
});
page.setDefaultTimeout(90000);
await page.waitForLoadState('domcontentloaded');
const checks = [];
const check = (name, ok, extra = '') => {
  checks.push([name, ok]);
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name} ${extra}`);
};

const size = async (w, h) => {
  await app.evaluate(({ BrowserWindow }, [cw, ch]) => BrowserWindow.getAllWindows()[0].setContentSize(cw, ch), [w, h]);
  await page.waitForTimeout(600);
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
  await page.waitForTimeout(250);
};
const settle = async () => {
  await page.waitForTimeout(500);
  await page.getByRole('status').filter({ hasText: 'Guardado' }).waitFor({ timeout: 180000 });
  await page.waitForTimeout(500);
};
const projectFile = () => {
  const dir = path.join(base, 'projects');
  const f = readdirSync(dir).filter((x) => x.endsWith('.json')).sort((x, y) => statSync(path.join(dir, y)).mtimeMs - statSync(path.join(dir, x)).mtimeMs)[0];
  return path.join(dir, f);
};
const readProject = () => JSON.parse(readFileSync(projectFile(), 'utf8'));
const clipOf = (name) => readProject().films[0].tracks.visual.find((c) => c.source.endsWith(name));
const processed = () => {
  const dir = path.join(cache, 'photos-preview');
  return existsSync(dir) ? readdirSync(dir).filter((f) => f.endsWith('.path')).length : 0;
};
const waitProcessed = async (n) => {
  for (let i = 0; i < 240 && processed() < n; i++) {
    await page.waitForTimeout(500);
  }
  await page.getByTestId('photos-processing').waitFor({ state: 'detached', timeout: 120000 }).catch(() => undefined);
  // The preview is asked for again once the job is done (a second or two for the new proxy).
  await page.waitForTimeout(4500);
};

// ---- new project ----
await page.getByRole('button', { name: 'Empezar' }).click({ timeout: 6000 }).catch(() => undefined);
await app.evaluate(({ dialog }, [folder, songs, out]) => {
  dialog.showOpenDialog = async (_w, options) => ({ canceled: false, filePaths: options.properties?.includes('openDirectory') ? [folder] : songs });
  dialog.showSaveDialog = async () => ({ canceled: false, filePath: out });
}, [album, [song], mp4]);
await size(1280, 720);
await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
await page.getByText('Arrastra tus canciones aquí').click();
await page.waitForTimeout(2000);
await page.getByRole('button', { name: /Crear película/ }).click();
await page.getByLabel('Vista previa de la película').waitFor({ timeout: 900000 });
await page.waitForTimeout(2500);
await settle().catch(() => undefined);
const tiles = page.locator('[aria-label^="Escena "][aria-pressed]');
check('project created with the 6 photos', (await tiles.count()) >= 6, `tiles ${await tiles.count()}`);
const order = readProject().films[0].tracks.visual.map((c) => path.basename(c.source));
console.log('order', order.join(', '));
const select = async (name) => {
  await tiles.nth(order.indexOf(name)).click();
  await page.waitForTimeout(1200);
};

// ---- colourise: suggestion on a grey photo, none on a colour photo ----
await select('e-colour-lake.jpg');
await page.getByTestId('look-editor').waitFor();
await page.waitForTimeout(1500);
check('no suggestion on a colour photo', (await page.getByTestId('colorize-suggestion').count()) === 0);
await select('a-bw-fishmonger.jpg');
const suggestion = page.getByTestId('colorize-suggestion');
await suggestion.waitFor({ timeout: 30000 });
check('black and white photo gets the suggestion', (await suggestion.innerText()).includes('blanco y negro'));
await shot('01-suggestion-1280x720');
await page.getByTestId('colorize-auto').click();
await page.getByTestId('photos-processing').waitFor({ timeout: 15000 }).catch(() => console.log('(badge too quick to catch)'));
await shot('02-processing-badge-1280x720');
await settle();
check('Colorear stored on the clip', clipOf('a-bw-fishmonger.jpg')?.look?.colorize === true);
check('suggestion disappears once applied', (await suggestion.count()) === 0);
await waitProcessed(1);
check('the preview now uses the processed photo', processed() >= 1, `markers ${processed()}`);
await shot('03-colourised-in-preview-1280x720');

// ---- the panel: before / after and strength ----
await page.getByRole('button', { name: /^Colorear foto/ }).click();
await page.waitForTimeout(500);
const t0 = Date.now();
await page.getByTestId('colorize-preview').click();
await page.getByTestId('colorize-compare').waitFor({ timeout: 300000 });
console.log(`colour preview took ${((Date.now() - t0) / 1000).toFixed(1)} s`);
await page.waitForTimeout(1200);
await page.getByTestId('colorize-compare').scrollIntoViewIfNeeded();
await page.waitForTimeout(400);
await shot('04-compare-panel-1280x720');
const cbox = await page.getByTestId('colorize-compare').getByTestId('restore-compare').boundingBox();
await page.mouse.click(cbox.x + cbox.width * 0.3, cbox.y + cbox.height / 2);
await page.waitForTimeout(300);
await shot('05-compare-left-1280x720');
const slider = page.getByRole('slider', { name: 'Intensidad del color' });
await slider.focus();
await page.keyboard.press('ArrowLeft');
await page.keyboard.press('ArrowLeft');
await page.keyboard.press('ArrowLeft');
await settle();
const amount = clipOf('a-bw-fishmonger.jpg')?.look?.colorizeAmount;
check('strength slider stores colorizeAmount', typeof amount === 'number' && amount < 0.8, String(amount));
await waitProcessed(2);
await shot('06-weaker-colour-1280x720');
for (let i = 0; i < 4; i++) {
  await page.keyboard.press('Control+z');
  await page.waitForTimeout(1200);
  await settle().catch(() => undefined);
}
check('undo walks back to no colourising', !clipOf('a-bw-fishmonger.jpg')?.look?.colorize, JSON.stringify(clipOf('a-bw-fishmonger.jpg')?.look));
await page.keyboard.press('Control+Shift+z');
await page.waitForTimeout(1000);
await settle().catch(() => undefined);
check('redo brings it back', clipOf('a-bw-fishmonger.jpg')?.look?.colorize === true);

// ---- sepia ----
await select('b-sepia-laotian.jpg');
await suggestion.waitFor({ timeout: 30000 });
check('sepia photo gets the suggestion', (await suggestion.innerText()).includes('sepia'));
await page.getByTestId('colorize-auto').click();
await settle();
await waitProcessed(3);
await shot('07-sepia-colourised-1280x720');

// ---- combined with "Foto antigua" ----
await select('d-bw-pink.jpg');
await page.getByRole('button', { name: 'Restaurar foto', exact: true }).click();
await page.getByRole('radio', { name: 'Foto antigua' }).click();
await settle();
await page.getByTestId('colorize-auto').click();
await settle();
check('restore and colour stored together', clipOf('d-bw-pink.jpg')?.look?.restore === 'old' && clipOf('d-bw-pink.jpg')?.look?.colorize === true);
await waitProcessed(4);
await shot('08-old-plus-colour-in-preview-1280x720');
await page.getByRole('button', { name: /^Colorear foto/ }).click().catch(() => undefined);
await page.getByTestId('colorize-preview').click();
await page.getByTestId('colorize-compare').waitFor({ timeout: 300000 });
await page.waitForTimeout(1200);
await page.getByTestId('colorize-compare').scrollIntoViewIfNeeded();
await page.waitForTimeout(400);
await shot('09-old-plus-colour-compare-1280x720');

// ---- the other photo is left alone ----
await select('c-bw-alpine.jpg');
check('an untouched grey photo keeps its suggestion', await suggestion.waitFor({ timeout: 30000 }).then(() => true, () => false));

// ---- regression: filter, play, screenshots ----
await select('e-colour-lake.jpg');
await page.getByRole('button', { name: 'Sepia', exact: true }).click();
await settle();
check('a look filter still applies', clipOf('e-colour-lake.jpg')?.look?.preset === 'sepia');
await page.keyboard.press('Control+z');
await page.waitForTimeout(800);
const play = page.getByRole('button', { name: /Reproducir|Pausa/ }).first();
if (await play.count()) {
  await play.click();
  await page.waitForTimeout(2500);
  await shot('10-playing-1280x720');
  await play.click();
}
await select('a-bw-fishmonger.jpg');
await page.getByRole('button', { name: /^Colorear foto/ }).click().catch(() => undefined);
for (const [w, h] of [[1280, 720], [1920, 1080]]) {
  await size(w, h);
  await theme('dark');
  await shot(`20-final-dark-${w}x${h}`);
}
await theme('light');
for (const [w, h] of [[1280, 720], [1920, 1080]]) {
  await size(w, h);
  await shot(`21-final-light-${w}x${h}`);
}
await theme('dark');
await size(1280, 720);

// ---- export a short MP4 (colour goes through the real pipeline) ----
if (!args.includes('--skip-export')) {
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(600);
  await page.getByRole('radio', { name: /Borrador|Rápido|Alta calidad/ }).first().click().catch(() => undefined);
  const t1 = Date.now();
  await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
  await page.getByText('Tu película está lista').waitFor({ timeout: 1800000 });
  console.log(`export took ${((Date.now() - t1) / 1000).toFixed(1)} s`);
  const probe = spawnSync('ffprobe', ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=codec_name,width,height:format=duration', '-of', 'default=nw=1', mp4], { encoding: 'utf8' });
  console.log(probe.stdout.replace(/\n/g, ' '));
  check('exported MP4 exists', existsSync(mp4) && statSync(mp4).size > 100000);
  await page.getByRole('button', { name: 'Cerrar' }).first().click();
  const frames = readProject().films[0].tracks.visual;
  const plan = await page.evaluate(async (f) => window.muninn.call('project.open', { path: f }, 9301), projectFile());
  const fps = plan.plan.fps.num / plan.plan.fps.den;
  for (const name of ['a-bw-fishmonger.jpg', 'b-sepia-laotian.jpg', 'c-bw-alpine.jpg', 'd-bw-pink.jpg']) {
    const c = frames.find((x) => x.source.endsWith(name));
    const planned = plan.plan.clips.find((x) => x.id === c.id);
    const at = (planned.startFrame + planned.frames / 2) / fps;
    spawnSync('ffmpeg', ['-v', 'error', '-y', '-ss', String(at), '-i', mp4, '-frames:v', '1', path.join(outDir, `export-${name.replace('.jpg', '')}.png`)]);
  }
}
await app.close();
const failed = checks.filter(([, ok]) => !ok);
console.log(`checks ${checks.length - failed.length}/${checks.length} passed; ui errors ${problems.length}`);
process.exit(failed.length > 0 ? 1 : 0);
