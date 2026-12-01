// Lot 3 review ("Aspecto"): drives the real app (Playwright + Electron) over an existing project and exercises the look editor:
// filters, fine adjustments with live preview, hold-to-compare, film-wide look, Auto, frames, crop and the export of a short MP4.
// Usage: node app/scripts/review-lot3.mjs [--project path] [--out out/review/lot3] [--only a,b]
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const repo = path.resolve(appDir, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const outDir = opt('out', path.join(os.homedir(), 'projects/photostory/out/review/lot3'));
const projectSrc = opt('project', path.join(os.homedir(), 'projects/photostory/out/full/project.json'));
const only = (opt('only', '') ?? '').split(',').filter(Boolean);
const want = (n) => only.length === 0 || only.includes(n);
const base = path.join(os.homedir(), '.cache', 'muninn-lot3');
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });
const work = mkdtempSync(path.join(base, 'run-'));
const projectPath = path.join(work, 'review.json');
copyFileSync(projectSrc, projectPath);

const userData = mkdtempSync(path.join(base, 'ud-'));
const app = await electron.launch({
  executablePath: require('electron'),
  args: ['--no-sandbox', appDir],
  env: { ...process.env, MUNINN_USER_DATA: userData, MUNINN_APP_CACHE: path.join(base, 'cache'), MUNINN_PROJECTS: path.join(base, 'projects') },
});
const page = await app.firstWindow();
page.on('console', (m) => (m.type() === 'error' || m.type() === 'warning') && console.log(`[ui:${m.type()}] ${m.text().slice(0, 300)}`));
page.on('pageerror', (e) => console.log(`[ui:error] ${e.message}`));
page.setDefaultTimeout(60000);
await page.waitForLoadState('domcontentloaded');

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
  await page.evaluate((v) => { document.documentElement.dataset.theme = v; }, t);
  await page.waitForTimeout(250);
};
const settle = async () => {
  await page.waitForTimeout(500);
  await page.getByRole('status').filter({ hasText: 'Guardado' }).waitFor({ timeout: 120000 });
  await page.waitForTimeout(500);
};
const frameAt = async (t) => {
  await page.evaluate((x) => window.__muninn?.seek(x), t);
  await page.waitForTimeout(900);
};

await app.evaluate(({ dialog }, file) => {
  dialog.showOpenDialog = async () => ({ canceled: false, filePaths: [file] });
}, projectPath);
await size(1280, 720);
const start = page.getByRole('button', { name: 'Empezar' });
if (await start.count()) {
  await start.click();
}
await page.getByRole('button', { name: 'Abrir proyecto' }).click();
await page.getByLabel('Vista previa de la película').waitFor({ timeout: 240000 });
await page.waitForTimeout(2500);
await settle().catch(() => undefined);

const tiles = page.locator('[aria-label^="Escena "][aria-pressed]');
console.log('scenes', await tiles.count());
await tiles.nth(4).click();
await page.waitForTimeout(1500);
await shot('10-clip-panel-1280x720');

if (want('filters')) {
  await page.getByRole('button', { name: 'Sepia', exact: true }).click();
  await settle();
  await shot('11-sepia-1280x720');
  await page.getByRole('button', { name: 'Original', exact: true }).first().click();
  await settle();
  await page.getByRole('button', { name: 'Cine', exact: true }).click();
  await settle();
}

if (want('fine')) {
  await page.getByRole('button', { name: 'Ajustes finos' }).click();
  await page.waitForTimeout(400);
  const slider = page.getByRole('slider', { name: 'Contraste' });
  await slider.focus();
  for (let i = 0; i < 12; i++) {
    await page.keyboard.press('ArrowRight');
  }
  await settle();
  await shot('12-fine-1280x720');
  // hold to compare
  const compare = page.getByTestId('look-compare');
  const box = await compare.boundingBox();
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.waitForTimeout(700);
  await shot('13-compare-held-1280x720');
  await page.mouse.up();
  await page.waitForTimeout(500);
  await shot('14-compare-released-1280x720');
}

if (want('effects')) {
  await page.getByRole('button', { name: 'Efectos' }).click();
  await page.getByRole('button', { name: 'Luces doradas' }).click();
  await page.getByRole('slider', { name: 'Viñeta' }).focus();
  for (let i = 0; i < 15; i++) {
    await page.keyboard.press('ArrowRight');
  }
  await settle();
  await shot('15-effects-1280x720');
  await page.getByRole('button', { name: 'Marco' }).click();
  await page.getByRole('button', { name: 'Polaroid' }).click();
  await settle();
  await shot('16-frame-polaroid-1280x720');
  await page.getByRole('button', { name: 'Esquinas redondeadas' }).click();
  await settle();
  await shot('17-frame-rounded-1280x720');
}

if (want('crop')) {
  await page.getByRole('button', { name: 'Recortar y girar' }).click();
  await page.waitForTimeout(800);
  await page.getByRole('button', { name: '1:1' }).click();
  await page.getByRole('slider', { name: 'Enderezar' }).focus();
  for (let i = 0; i < 25; i++) {
    await page.keyboard.press('ArrowRight');
  }
  await settle();
  await shot('18-crop-1280x720');
  await page.getByRole('button', { name: 'Quitar recorte y giro' }).click();
  await settle();
}

if (want('auto')) {
  await page.getByTestId('look-auto').click();
  await settle();
  await shot('19-auto-1280x720');
}

if (want('film')) {
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: /Ajustes de la película|Ajustes/ }).first().click();
  await page.waitForTimeout(1500);
  await page.getByRole('button', { name: 'Cálido', exact: true }).click();
  await settle();
  await shot('20-film-calido-1280x720');
  await page.getByRole('button', { name: 'Cálido', exact: true }).click();
}

// screenshots 4x
await tiles.nth(4).click();
await page.waitForTimeout(1200);
for (const [w, h] of [[1280, 720], [1920, 1080]]) {
  await size(w, h);
  await theme('dark');
  await shot(`30-final-dark-${w}x${h}`);
}
await theme('light');
for (const [w, h] of [[1280, 720], [1920, 1080]]) {
  await size(w, h);
  await shot(`31-final-light-${w}x${h}`);
}
await theme('dark');
await app.close();
console.log('done; project', projectPath);
