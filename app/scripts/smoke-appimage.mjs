// Starts the packaged AppImage once and creates a small project through its UI (Playwright). Nothing is installed.
// Usage: node app/scripts/smoke-appimage.mjs [path/to/Muninn.AppImage] [--out out/review/lot1]
import { _electron as electron } from 'playwright-core';
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, symlinkSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const appImage = args.find((a) => a.endsWith('.AppImage')) ?? path.join(repo, 'out/dist', readdirSync(path.join(repo, 'out/dist')).find((f) => f.endsWith('.AppImage')));
const outDir = path.resolve(repo, opt('out', 'out/review/lot1'));
mkdirSync(outDir, { recursive: true });
const media = path.join(os.homedir(), 'projects/photostory-media');
const base = path.join(os.homedir(), '.cache', 'muninn-smoke');
mkdirSync(base, { recursive: true });
const folder = mkdtempSync(path.join(base, 'media-'));
for (const f of readdirSync(path.join(media, 'photos')).sort().slice(0, 10)) {
  symlinkSync(path.join(media, 'photos', f), path.join(folder, f));
}
const song = path.join(media, 'music', 'kevin-macleod-gymnopedie-no-1.mp3');
const userData = mkdtempSync(path.join(base, 'ud-'));

console.log('launching', appImage);
const app = await electron.launch({
  executablePath: appImage,
  args: ['--no-sandbox'],
  env: { ...process.env, APPIMAGE_EXTRACT_AND_RUN: '1', MUNINN_DEBUG_HOOKS: '1', MUNINN_USER_DATA: userData, MUNINN_FIRST_RUN: '1', MUNINN_APP_CACHE: path.join(base, 'cache') },
  timeout: 120000,
});
const page = await app.firstWindow();
page.on('pageerror', (e) => console.log(`[ui:error] ${e.message}`));
page.setDefaultTimeout(30000);
await page.waitForLoadState('domcontentloaded');
const shot = async (name) => {
  const b64 = await app.evaluate(async ({ BrowserWindow }) => (await BrowserWindow.getAllWindows()[0].webContents.capturePage()).toPNG().toString('base64'));
  writeFileSync(path.join(outDir, `${name}.png`), Buffer.from(b64, 'base64'));
  console.log('shot', name);
};
await app.evaluate(({ BrowserWindow, dialog }, [dir, songs]) => {
  BrowserWindow.getAllWindows()[0].setContentSize(1280, 720);
  dialog.showOpenDialog = async (_w, options) => ({ canceled: false, filePaths: options.properties?.includes('openDirectory') ? [dir] : songs });
}, [folder, [song]]);

await page.getByRole('heading', { name: /Esto es lo que Muninn necesita/ }).waitFor();
await page.waitForTimeout(500);
await shot('appimage-check-1280x720');
await page.getByRole('button', { name: 'Empezar' }).click();
await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
await page.getByText('Arrastra tus canciones aquí').click();
await page.waitForTimeout(1500);
await page.getByRole('button', { name: /Crear película/ }).click();
const t0 = Date.now();
await page.getByLabel('Vista previa de la película').waitFor({ timeout: 600000 });
await page.waitForTimeout(1500);
const info = await page.evaluate(() => ({ duration: window.__muninn.duration() }));
console.log(`project created in ${((Date.now() - t0) / 1000).toFixed(1)} s, film length ${info.duration.toFixed(1)} s`);
await shot('appimage-editor-1280x720');

// The headless exporter is the same executable: export a short MP4 to prove it works from inside the AppImage.
const mp4 = path.join(base, 'smoke-export.mp4');
await app.evaluate(({ dialog }, out) => {
  dialog.showSaveDialog = async () => ({ canceled: false, filePath: out });
}, mp4);
await page.getByRole('button', { name: 'Exportar' }).click();
await page.getByRole('radio', { name: /Más pequeño/ }).click();
const t1 = Date.now();
await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
await page.getByText('Tu película está lista').waitFor({ timeout: 600000 });
console.log(`export from the AppImage took ${((Date.now() - t1) / 1000).toFixed(1)} s`);
const probe = spawnSync('ffprobe', ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=codec_name,width,height', '-of', 'csv=p=0', mp4], { encoding: 'utf8' });
console.log('exported file:', probe.stdout.trim());
await app.close();
console.log('SMOKE OK');
