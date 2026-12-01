// Lot 3b review (red eyes and photo restoration): drives the real app (Playwright + Electron) over a small album of degraded and red-eye
// photos built by scripts/make-lot3b-testdata.py, then runs a short regression pass (new project, play, edit, export a short MP4).
// Usage: node app/scripts/review-lot3b.mjs [--out out/review/lot3b] [--skip-export]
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
const outDir = opt('out', path.join(home, 'projects/photostory/out/review/lot3b'));
const data = path.join(home, 'projects/photostory/out/lot3b');
const media = path.join(home, 'projects/photostory-media');
const base = path.join(home, '.cache', 'muninn-lot3b');
rmSync(base, { recursive: true, force: true });
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });

// The album: red-eye portraits, old portraits and two ordinary photos.
const album = path.join(base, 'album');
mkdirSync(album, { recursive: true });
const picks = [
  [path.join(data, 'Laotian_man_at_the_temple.redeye.jpg'), 'a-redeye-laotian.jpg'],
  [path.join(data, 'Fishmonger_smiling.redeye.jpg'), 'b-redeye-fishmonger.jpg'],
  [path.join(data, 'Smiling_woman_pink_shirt.old.jpg'), 'c-old-pink.jpg'],
  [path.join(data, 'Smiling_woman_The_Gambia_March_2005_.old.jpg'), 'd-old-gambia.jpg'],
  [path.join(media, 'photos', 'Bennett_Lake.jpg'), 'e-lake.jpg'],
  [path.join(media, 'photos', 'Pizza_12.jpg'), 'f-pizza.jpg'],
];
for (const [src, name] of picks) {
  copyFileSync(src, path.join(album, name));
}
const song = path.join(media, 'music', readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort()[0]);
const mp4 = path.join(outDir, 'lot3b-export.mp4');

const userData = mkdtempSync(path.join(base, 'ud-'));
const app = await electron.launch({
  executablePath: require('electron'),
  args: ['--no-sandbox', appDir],
  env: { ...process.env, MUNINN_USER_DATA: userData, MUNINN_APP_CACHE: path.join(base, 'cache'), MUNINN_PROJECTS: path.join(base, 'projects') },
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
  await page.getByRole('status').filter({ hasText: 'Guardado' }).waitFor({ timeout: 120000 });
  await page.waitForTimeout(500);
};
const projectFile = () => {
  const dir = path.join(base, 'projects');
  const f = readdirSync(dir).filter((x) => x.endsWith('.json')).sort((x, y) => statSync(path.join(dir, y)).mtimeMs - statSync(path.join(dir, x)).mtimeMs)[0];
  return path.join(dir, f);
};
const readProject = () => JSON.parse(readFileSync(projectFile(), 'utf8'));
const clipOf = (name) => readProject().films[0].tracks.visual.find((c) => c.source.endsWith(name));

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
  const i = order.indexOf(name);
  await tiles.nth(i).click();
  await page.waitForTimeout(1200);
};

// ---- red eyes: automatic suggestion ----
await select('a-redeye-laotian.jpg');
const suggestion = page.getByTestId('redeye-suggestion');
await suggestion.waitFor({ timeout: 30000 });
check('red eyes detected and suggested', await suggestion.isVisible());
await shot('01-redeye-suggestion-1280x720');
await page.getByTestId('redeye-auto').click();
await settle();
const afterAuto = clipOf('a-redeye-laotian.jpg');
check('Quitar ojos rojos stores 2 spots', afterAuto?.look?.redEye?.length === 2, JSON.stringify(afterAuto?.look?.redEye));
check('suggestion disappears once applied', (await suggestion.count()) === 0);
await page.waitForTimeout(800);
await shot('02-redeye-applied-1280x720');
await page.keyboard.press('Control+z');
await page.waitForTimeout(1200);
check('undo brings the suggestion back', (await suggestion.count()) > 0);
await page.keyboard.press('Control+Shift+z');
await page.waitForTimeout(800);
await settle().catch(() => undefined);
check('redo re-applies it', (clipOf('a-redeye-laotian.jpg')?.look?.redEye?.length ?? 0) === 2);

// ---- red eyes: manual editor ----
await select('b-redeye-fishmonger.jpg');
await page.getByRole('button', { name: 'Ojos rojos', exact: true }).click();
await page.getByTestId('redeye-manual').click();
const stage = page.getByTestId('redeye-stage');
await stage.waitFor();
await page.waitForTimeout(1500);
await shot('03-redeye-editor-1280x720');
const box = await stage.boundingBox();
await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
await page.mouse.wheel(0, -500);
await page.waitForTimeout(500);
await shot('04-redeye-editor-zoomed-1280x720');
const marks = page.getByTestId('redeye-mark');
await page.mouse.click(box.x + box.width / 2 - 40, box.y + box.height / 2 - 20);
await page.mouse.click(box.x + box.width / 2 + 60, box.y + box.height / 2 + 30);
await page.waitForTimeout(300);
check('two clicks make two marks', (await marks.count()) === 2, `marks ${await marks.count()}`);
await page.getByTestId('redeye-undo').click();
check('undo inside the editor removes the last mark', (await marks.count()) === 1);
await shot('05-redeye-editor-marked-1280x720');
await page.getByTestId('redeye-done').click();
await settle();
check('Listo commits the marks to the clip', (clipOf('b-redeye-fishmonger.jpg')?.look?.redEye?.length ?? 0) === 1);
await page.keyboard.press('Control+z');
await page.waitForTimeout(1000);
check('undo of the manual marks restores the clip', (clipOf('b-redeye-fishmonger.jpg')?.look?.redEye?.length ?? 0) === 0);

// ---- restoration ----
await select('c-old-pink.jpg');
await page.getByRole('button', { name: 'Restaurar foto', exact: true }).click();
await page.waitForTimeout(500);
await shot('06-restore-panel-off-1280x720');
await page.getByRole('radio', { name: 'Foto antigua' }).click();
await settle();
check('restore "old" stored on the clip', clipOf('c-old-pink.jpg')?.look?.restore === 'old');
const t0 = Date.now();
await page.getByTestId('restore-preview').click();
await page.getByTestId('restore-compare').waitFor({ timeout: 300000 });
console.log(`restore preview took ${((Date.now() - t0) / 1000).toFixed(1)} s`);
await page.waitForTimeout(1200);
await shot('07-restore-compare-1280x720');
const cbox = await page.getByTestId('restore-compare').boundingBox();
await page.mouse.click(cbox.x + cbox.width * 0.25, cbox.y + cbox.height / 2);
await page.waitForTimeout(300);
await shot('08-restore-compare-left-1280x720');
await select('d-old-gambia.jpg');
await page.getByRole('button', { name: 'Restaurar foto', exact: true }).click().catch(() => undefined);
await page.getByRole('radio', { name: 'Caras' }).click();
await settle();
check('restore "faces" stored on the clip', clipOf('d-old-gambia.jpg')?.look?.restore === 'faces');
await page.getByTestId('restore-preview').click();
await page.getByTestId('restore-compare').waitFor({ timeout: 300000 });
await page.waitForTimeout(1200);
await shot('09-restore-faces-compare-1280x720');

// ---- regression: play, edit, undo, screenshots ----
await select('e-lake.jpg');
await page.getByRole('button', { name: 'Sepia', exact: true }).click();
await settle();
check('a look filter still applies', clipOf('e-lake.jpg')?.look?.preset === 'sepia');
await page.keyboard.press('Control+z');
await page.waitForTimeout(800);
const play = page.getByRole('button', { name: /Reproducir|Pausa/ }).first();
if (await play.count()) {
  await play.click();
  await page.waitForTimeout(2500);
  await shot('10-playing-1280x720');
  await play.click();
}
await select('c-old-pink.jpg');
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

// ---- export a short MP4 (restoration and red eyes go through the real pipeline) ----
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
  const proj = readProject();
  const frames = proj.films[0].tracks.visual;
  // one frame of each interesting photo from the file
  const plan = await page.evaluate(async (f) => window.muninn.call('project.open', { path: f }, 9301), projectFile());
  const fps = plan.plan.fps.num / plan.plan.fps.den;
  for (const name of ['a-redeye-laotian.jpg', 'c-old-pink.jpg', 'd-old-gambia.jpg']) {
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
