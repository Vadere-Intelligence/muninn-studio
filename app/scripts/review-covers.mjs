// «Carátulas» review: opens a film, opens the Covers dialog, takes screenshots (dark and light, two window sizes) of the proposals and of the editor, then exports
// every format to a folder and lists the files. Usage:
//   node app/scripts/review-covers.mjs --project <film.muninn.json> [--out out/review/covers] [--lang es|en]
// Needs the app built (npm run app:build).

import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, rmSync, statSync, writeFileSync, copyFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const project = opt('project', '');
const outDir = path.resolve(opt('out', path.join(os.homedir(), 'projects/muninn-review/covers/ui')));
const lang = opt('lang', 'es');
if (!project || !existsSync(project)) {
  console.error('Give --project <file>.');
  process.exit(2);
}
mkdirSync(outDir, { recursive: true });
const base = mkdtempSync(path.join(os.homedir(), '.cache', 'muninn-covers-review-'));
const projectsDir = path.join(base, 'projects');
mkdirSync(projectsDir, { recursive: true });
const film = path.join(projectsDir, 'film.muninn.json');
copyFileSync(project, film);
const exportDir = path.join(base, 'export');
mkdirSync(exportDir, { recursive: true });

const app = await electron.launch({
  executablePath: require('electron'),
  args: ['--no-sandbox', appDir],
  env: {
    ...process.env,
    MUNINN_USER_DATA: path.join(base, 'ud'),
    MUNINN_APP_CACHE: path.join(base, 'cache'),
    MUNINN_PROJECTS: projectsDir,
    MUNINN_LIBRARY: path.join(base, 'library', 'library.db'),
    MUNINN_LANG: lang,
    MUNINN_DEBUG_HOOKS: '1',
  },
  timeout: 120000,
});
const page = await app.firstWindow();
const problems = [];
page.on('console', (m) => {
  if (m.type() === 'error') {
    console.log(`[ui:error] ${m.text().slice(0, 300)}`);
    problems.push(m.text().slice(0, 200));
  }
});
page.on('pageerror', (e) => problems.push(e.message));
page.setDefaultTimeout(60000);

await app.evaluate(({ dialog }, [file, dir]) => {
  dialog.showOpenDialog = async (_w, options) => ({ canceled: false, filePaths: [options.properties?.includes('openDirectory') ? dir : file] });
}, [film, exportDir]);

const size = async (w, h) => {
  await app.evaluate(({ BrowserWindow }, [cw, ch]) => BrowserWindow.getAllWindows()[0].setContentSize(cw, ch), [w, h]);
  await page.waitForTimeout(700);
};
const theme = async (t) => {
  await page.evaluate((v) => {
    document.documentElement.dataset.theme = v;
  }, t);
  await page.waitForTimeout(300);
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

await page.waitForLoadState('domcontentloaded');
await page.getByRole('button', { name: /^(Empezar|Get started)$/ }).click({ timeout: 8000 }).catch(() => undefined);
await size(1920, 1080);
for (let attempt = 0; attempt < 4; attempt++) {
  await page.keyboard.press('Control+o');
  if (await page.getByLabel(/Vista previa de la película|Film preview/).waitFor({ timeout: 25000 }).then(() => true, () => false)) {
    break;
  }
}
await page.waitForTimeout(2500);
const skip = page.getByRole('button', { name: /^(Saltar|Skip)$/ });
if ((await skip.count()) > 0) {
  await skip.click();
}
await page.waitForTimeout(1500);
await page.getByRole('button', { name: /^(Carátulas|Covers)$/ }).click();
await page.waitForTimeout(400);
await shot(`covers-loading-${lang}-dark-1920x1080`);
await page.getByTestId('cover-proposal').first().waitFor({ timeout: 180000 });
await page.waitForFunction(() => Array.from(document.querySelectorAll('[data-testid=cover-proposal] img')).length >= 5, null, { timeout: 120000 });
await page.waitForTimeout(1500);
for (const [w, h] of [[1920, 1080], [1280, 720]]) {
  await size(w, h);
  await theme('dark');
  await shot(`covers-gallery-${lang}-dark-${w}x${h}`);
}
await theme('light');
for (const [w, h] of [[1920, 1080], [1280, 720]]) {
  await size(w, h);
  await shot(`covers-gallery-${lang}-light-${w}x${h}`);
}
await theme('dark');
await size(1920, 1080);

// the second proposal into the editor
await page.getByTestId('cover-proposal').nth(1).click();
await page.getByTestId('covers-editor').waitFor();
await page.waitForFunction(() => Array.from(document.querySelectorAll('[data-testid=cover-format] img')).length >= 7, null, { timeout: 120000 });
await page.waitForTimeout(1500);
for (const [w, h] of [[1920, 1080], [1280, 720]]) {
  await size(w, h);
  await theme('dark');
  await shot(`covers-editor-${lang}-dark-${w}x${h}`);
}
await theme('light');
for (const [w, h] of [[1920, 1080], [1280, 720]]) {
  await size(w, h);
  await shot(`covers-editor-${lang}-light-${w}x${h}`);
}
await theme('dark');
await size(1920, 1080);

// edit the title, change the style, wait for the previews
await page.getByTestId('covers-title').fill('Viaje a los Picos');
await page.waitForTimeout(2500);
await shot(`covers-editor-edited-${lang}-dark-1920x1080`);

// export everything
await page.getByTestId('covers-export').click();
for (let i = 0; i < 120 && readdirSync(exportDir).length < 13; i++) {
  await page.waitForTimeout(1000);
}
await page.waitForTimeout(1500);
await shot(`covers-exported-${lang}-dark-1920x1080`);
const files = readdirSync(exportDir);
console.log('exported', files.length, files.map((f) => `${f} ${statSync(path.join(exportDir, f)).size}`).join('\n  '));
for (const f of files) {
  copyFileSync(path.join(exportDir, f), path.join(outDir, `export-${f}`));
}
console.log(problems.length ? `console problems: ${problems.join(' | ')}` : 'no console errors');
await app.close();
rmSync(base, { recursive: true, force: true });
