// Drives the real app with Playwright (Electron) on the sample library and takes the review screenshots.
// Usage: node app/scripts/review.mjs [--songs N] [--export] [--out out/review/app] [--skip-create]
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { mkdirSync, mkdtempSync, readdirSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const repo = path.resolve(appDir, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const outDir = path.resolve(repo, opt('out', 'out/review/app'));
const media = path.join(os.homedir(), 'projects/photostory-media');
const songCount = Number(opt('songs', '4'));
const songs = readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort().slice(0, songCount).map((f) => path.join(media, 'music', f));
const userData = mkdtempSync(path.join(os.homedir(), '.cache', 'muninn-review-'));
mkdirSync(outDir, { recursive: true });

const app = await electron.launch({
  executablePath: require('electron'),
  args: ['--no-sandbox', appDir],
  env: { ...process.env, MUNINN_USER_DATA: userData, ...(process.env.REVIEW_CACHE ? { MUNINN_APP_CACHE: process.env.REVIEW_CACHE } : {}) },
});
const page = await app.firstWindow();
page.on('console', (m) => console.log(`[ui:${m.type()}] ${m.text()}`));
page.on('pageerror', (e) => console.log(`[ui:error] ${e.message}`));
await page.waitForLoadState('domcontentloaded');
// The first-run check screen (shown on a fresh profile): go through it.
await page.getByRole('button', { name: 'Empezar' }).click({ timeout: 6000 }).catch(() => undefined);

const size = async (w, h) => {
  await app.evaluate(({ BrowserWindow }, [cw, ch]) => {
    const win = BrowserWindow.getAllWindows()[0];
    win.setContentSize(cw, ch);
  }, [w, h]);
  await page.waitForTimeout(500);
};
const shot = async (name) => {
  const file = path.join(outDir, `${name}.png`);
  let b64 = null;
  for (let attempt = 0; attempt < 6 && !b64; attempt++) {
    try {
      b64 = await app.evaluate(async ({ BrowserWindow }) => (await BrowserWindow.getAllWindows()[0].webContents.capturePage()).toPNG().toString('base64'));
    } catch (e) {
      console.log('capture retry', String(e).slice(0, 80));
      await page.waitForTimeout(800);
    }
  }
  writeFileSync(file, Buffer.from(b64, 'base64'));
  console.log('shot', file);
};
const theme = async (t) => {
  await page.evaluate((v) => { document.documentElement.dataset.theme = v; }, t);
  await page.waitForTimeout(250);
};
await app.evaluate(({ dialog }, [folder, songList]) => {
  dialog.showOpenDialog = async (_w, options) => ({ canceled: false, filePaths: options.properties?.includes('openDirectory') ? [folder] : songList });
}, [path.join(media, 'photos'), songs]);
await app.evaluate(({ dialog }, out) => {
  dialog.showSaveDialog = async () => ({ canceled: false, filePath: out });
}, path.join(outDir, 'export-test.mp4'));

const sizes = [[1280, 720], [1920, 1080]];

// ---- start screen ----
for (const [w, h] of sizes) {
  await size(w, h);
  await theme('dark');
  await shot(`01-start-empty-${w}x${h}`);
}
await size(1280, 720);
await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
await page.getByText('Arrastra tus canciones aquí').click();
await page.waitForTimeout(2500);
for (const [w, h] of sizes) {
  await size(w, h);
  await theme('dark');
  await shot(`02-start-ready-${w}x${h}`);
}
await theme('light');
await shot('02-start-ready-light-1920x1080');
await size(1280, 720);
await shot('02-start-ready-light-1280x720');
await theme('dark');
await page.getByRole('button', { name: 'Ajustes' }).click();
await page.waitForTimeout(400);
await shot('03-start-settings-1280x720');
await page.keyboard.press('Escape');

if (args.includes('--skip-create')) {
  await app.close();
  process.exit(0);
}

// ---- create ----
const t0 = Date.now();
await page.getByRole('button', { name: /Crear película/ }).click();
let n = 0;
for (;;) {
  const editor = await page.getByLabel('Vista previa de la película').count();
  if (editor > 0) {
    break;
  }
  if (n % 6 === 3 && n < 120) {
    await shot(`04-analysis-${String(n).padStart(2, '0')}-1280x720`);
  }
  if ((Date.now() - t0) / 1000 > 900) {
    throw new Error('Creating the project took more than 15 minutes');
  }
  n++;
  await page.waitForTimeout(500);
}
console.log(`project created in ${((Date.now() - t0) / 1000).toFixed(1)} s`);
await page.waitForTimeout(1500);

// ---- editor ----
for (const [w, h] of sizes) {
  await size(w, h);
  await theme('dark');
  await shot(`05-editor-dark-${w}x${h}`);
}
await theme('light');
await shot('05-editor-light-1920x1080');
await size(1280, 720);
await shot('05-editor-light-1280x720');
await theme('dark');

const info = await page.evaluate(() => ({ duration: window.__muninn.duration() }));
console.log('film duration', info.duration);
await page.evaluate(() => window.__muninn.seek(30));
await page.waitForTimeout(800);
await page.evaluate(() => window.__muninn.play());
await page.waitForTimeout(1500);
const samples = [];
for (let i = 0; i < 4; i++) {
  await page.waitForTimeout(2500);
  samples.push(await page.evaluate(() => ({ t: window.__muninn.time(), ...window.__muninn.stats() })));
}
console.log('PLAYBACK', JSON.stringify(samples));
await shot('06-editor-playing-1280x720');
await page.evaluate(() => window.__muninn.pause());
await page.keyboard.press('Space');
await page.waitForTimeout(1200);
await page.keyboard.press('Space');
await page.waitForTimeout(600);
console.log('SPACE toggled playing ->', await page.evaluate(() => window.__muninn.stats().framesDrawn));
await page.keyboard.press('Space');

// ---- export ----
await page.getByRole('button', { name: 'Exportar' }).click();
await page.waitForTimeout(500);
for (const [w, h] of sizes) {
  await size(w, h);
  await shot(`07-export-dialog-${w}x${h}`);
}
await size(1280, 720);
if (args.includes('--export')) {
  await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
  const e0 = Date.now();
  let k = 0;
  while ((await page.getByText('Tu película está lista').count()) === 0) {
    if (k % 4 === 0) {
      await shot(`08-export-running-${String(k).padStart(2, '0')}`);
    }
    if ((Date.now() - e0) / 1000 > 900) {
      throw new Error('Export took more than 15 minutes');
    }
    k++;
    await page.waitForTimeout(2000);
  }
  console.log(`export finished in ${((Date.now() - e0) / 1000).toFixed(1)} s`);
  await shot('09-export-done-1280x720');
}
await app.close();
