// Leftovers review (free equaliser, standalone containers, Whisper on the GPU, subtitles through the text layer) plus a short regression pass.
// Drives the real app (Playwright + Electron) over ~/projects/photostory-media. Screenshots: out/review/leftovers/.
// Usage: node app/scripts/review-leftovers.mjs [--only eq,subs,formats,regress] [--out out/review/leftovers]
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, statSync, symlinkSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const repo = path.resolve(appDir, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const outDir = path.resolve(repo, opt('out', 'out/review/leftovers'));
const only = opt('only', '')?.split(',').filter(Boolean) ?? [];
const want = (name) => only.length === 0 || only.includes(name);
const media = path.join(os.homedir(), 'projects/photostory-media');
const songs = readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort().map((f) => path.join(media, 'music', f));
const base = path.join(os.homedir(), '.cache', 'muninn-leftovers');
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });
const iso = path.join(repo, 'out', 'disc-app', 'muninn-app-test.iso');

const report = [];
const note = (line) => {
  console.log(line);
  report.push(line);
};

/** Short folder (6 photos + 2 videos, one with speech) for the quick runs. */
function shortFolder() {
  const dir = mkdtempSync(path.join(base, 'short-'));
  for (const v of ['sintel-trailer-speech-30s.mp4', 'bbb-sunflower-60fps-20s.mp4']) {
    symlinkSync(path.join(media, 'videos', v), path.join(dir, v));
  }
  for (const f of readdirSync(path.join(media, 'photos')).sort().slice(0, 6)) {
    symlinkSync(path.join(media, 'photos', f), path.join(dir, f));
  }
  return dir;
}

async function launch(extraEnv = {}) {
  const userData = mkdtempSync(path.join(base, 'ud-'));
  const app = await electron.launch({
    executablePath: require('electron'),
    args: ['--no-sandbox', '--use-fake-ui-for-media-stream', '--use-fake-device-for-media-stream', appDir],
    env: { ...process.env, MUNINN_USER_DATA: userData, MUNINN_FAKE_DRIVE: '1', MUNINN_APP_CACHE: path.join(base, 'cache'), MUNINN_PROJECTS: path.join(base, 'projects'), ...extraEnv },
  });
  const page = await app.firstWindow();
  page.on('console', (m) => (m.text().startsWith('[perf]') && note(m.text())) || ((m.type() === 'error' || m.type() === 'warning') && console.log(`[ui:${m.type()}] ${m.text().slice(0, 300)}`)));
  page.on('pageerror', (e) => console.log(`[ui:error] ${e.message}`));
  page.setDefaultTimeout(30000);
  await page.waitForLoadState('domcontentloaded');
  let cur = '';
  const size = async (w, h) => {
    cur = `${w}x${h}`;
    await app.evaluate(({ BrowserWindow }, [cw, ch]) => BrowserWindow.getAllWindows()[0].setContentSize(cw, ch), [w, h]);
    await page.waitForTimeout(600);
  };
  const shot = async (name) => {
    const m = name.match(/(\d+)x(\d+)$/);
    if (m && cur !== m[0]) {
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
    await page.evaluate((v) => { document.documentElement.dataset.theme = v; }, t);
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
    await page.waitForTimeout(400);
    await page.getByRole('status').filter({ hasText: 'Guardado' }).waitFor({ timeout: 240000 });
    await page.waitForTimeout(400);
    if (label) {
      note(`settled ${label}`);
    }
  };
  const stub = async (folder, songList, saveAs, photos = []) => {
    await app.evaluate(({ dialog }, [dir, list, save, extra, isoFile]) => {
      dialog.showOpenDialog = async (_w, options) => {
        if (options.properties?.includes('openDirectory')) {
          return { canceled: false, filePaths: [dir] };
        }
        if (options.title?.includes('imagen')) {
          return { canceled: false, filePaths: [isoFile] };
        }
        if (options.title?.includes('fotos')) {
          return { canceled: false, filePaths: extra };
        }
        return { canceled: false, filePaths: list };
      };
      dialog.showSaveDialog = async () => ({ canceled: false, filePath: save });
    }, [folder, songList, saveAs, photos, iso]);
  };
  return { app, page, size, shot, theme, shots4, settle, stub };
}

const cleanCheck = async (page) => {
  const start = page.getByRole('button', { name: 'Empezar' });
  await start.waitFor();
  await start.click();
};

// ================= leftovers =================
const folder = shortFolder();
const exportDir = path.join(base, 'exports');
mkdirSync(exportDir, { recursive: true });
const s = await launch({ MUNINN_FIRST_RUN: '1' });
const { page } = s;
await s.stub(folder, [songs[1]], path.join(exportDir, 'default.mp4'));
const saveTo = (file) => s.app.evaluate(({ dialog }, f) => { dialog.showSaveDialog = async () => ({ canceled: false, filePath: f }); }, file);
await s.size(1280, 720);
await cleanCheck(page);
await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
await page.getByText('Arrastra tus canciones aquí').click();
await page.waitForTimeout(1500);
await page.getByRole('button', { name: /Crear película/ }).click();
await page.getByLabel('Vista previa de la película').waitFor({ timeout: 900000 });
await page.waitForTimeout(1500);
await s.settle('project');
await s.shot('00-editor-1280x720');
const radio = (name) => page.getByRole('radio', { name, exact: true });
const check = (name, ok, detail = '') => note(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ` (${detail})` : ''}`);

// ---- free equaliser ----
if (want('eq')) {
  await page.getByRole('button', { name: 'Sonido', exact: true }).click();
  await page.waitForTimeout(600);
  await radio('Mezcla').click();
  await page.waitForTimeout(600);
  const eq = page.getByTestId('eq-editor').first();
  await eq.scrollIntoViewIfNeeded();
  await s.shots4('01-eq-original-track');
  const handle = eq.getByRole('slider').nth(1);
  const label0 = await handle.getAttribute('aria-label');
  const b = await handle.boundingBox();
  await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2);
  await page.mouse.down();
  await page.mouse.move(b.x + 40, b.y - 25, { steps: 8 });
  await page.mouse.up();
  await s.settle('eq dragged');
  const label1 = await eq.getByRole('slider').nth(1).getAttribute('aria-label');
  check('dragging a handle changes the band', label0 !== label1, `${label0} -> ${label1}`);
  await eq.getByLabel('Ajuste rápido del sonido').selectOption({ label: 'Teléfono' });
  await s.settle('eq preset');
  await eq.scrollIntoViewIfNeeded();
  await s.shots4('02-eq-preset-phone');
  const lowLabel = await eq.getByRole('slider').first().getAttribute('aria-label');
  check('the Teléfono preset cuts the lows', /-\d/.test(lowLabel ?? ''), lowLabel ?? '');
  // the preview rebuilds its sound with the curve
  const stats = await page.evaluate(() => window.__muninn?.duration());
  check('preview still has a duration after the edit', (stats ?? 0) > 5, String(stats));
  // a clip of its own
  await page.getByRole('radio', { name: 'Voz', exact: true }).click();
  await page.evaluate(() => window.__muninn?.seek(2));
  await page.getByRole('textbox', { name: 'Texto para la voz' }).fill('Esta voz pasa por el ecualizador de su propio sonido.');
  await page.getByRole('button', { name: 'Crear la voz' }).click();
  await page.getByRole('textbox', { name: 'Nombre del sonido' }).waitFor({ timeout: 120000 });
  await s.settle('speech placed');
  const clipEq = page.getByTestId('eq-editor').first();
  await clipEq.scrollIntoViewIfNeeded();
  await clipEq.getByLabel('Ajuste rápido del sonido').selectOption({ label: 'Radio' });
  await s.settle('clip eq radio');
  await clipEq.scrollIntoViewIfNeeded();
  await s.shots4('03-eq-clip-radio');
  await page.getByRole('button', { name: 'Volver al panel de sonido' }).click();
}

// ---- subtitles through the text layer ----
if (want('subs')) {
  if ((await radio('Subtítulos').count()) === 0) {
    await page.getByRole('button', { name: 'Sonido', exact: true }).click();
  }
  await radio('Subtítulos').click();
  await page.waitForTimeout(500);
  const t = Date.now();
  await page.getByRole('button', { name: /Crear los subtítulos/ }).click();
  await page.getByText(/subtítulos listos|No he oído/).first().waitFor({ timeout: 600000 });
  note(`subtitles generated in ${((Date.now() - t) / 1000).toFixed(1)} s`);
  await s.settle('subtitles');
  const cues = await page.getByLabel('Texto del subtítulo').count();
  check('cues were created', cues > 0, `${cues} cues`);
  await page.getByRole('radio', { name: 'En la imagen' }).click();
  await s.settle('burn');
  const first = await page.getByLabel('Segundo de entrada').first().inputValue();
  const at = Number(first) + 0.9;
  globalThis.cueFrame = at;
  for (const preset of ['Clásico', 'Caja', 'Karaoke', 'Cine']) {
    await page.getByRole('radio', { name: preset, exact: true }).click();
    await s.settle(`style ${preset}`);
    await page.evaluate((x) => window.__muninn?.seek(x), at);
    await page.waitForTimeout(1500);
    await s.shot(`04-subtitles-${preset.toLowerCase()}-1280x720`);
  }
  await page.getByRole('radio', { name: 'Caja', exact: true }).click();
  await s.settle('style box');
  // editable cues keep working
  const area = page.getByLabel('Texto del subtítulo').first();
  await area.fill('Subtítulo corregido a mano');
  await area.blur();
  await s.settle('cue edited');
  await page.evaluate((x) => window.__muninn?.seek(x), at);
  await page.waitForTimeout(1500);
  await s.shot('05-subtitle-edited-1280x720');
  await s.shots4('06-subtitles-panel');
}

// ---- standalone containers ----
const probe = (file) => {
  const r = spawnSync('ffprobe', ['-v', 'error', '-show_entries', 'format=format_name,duration:stream=index,codec_type,codec_name,width,height', '-of', 'compact', file], { encoding: 'utf8' });
  return r.stdout.trim().replace(/\n/g, ' | ');
};
const frame = (file, seconds, name) => {
  spawnSync('ffmpeg', ['-v', 'error', '-y', '-ss', String(seconds), '-i', file, '-frames:v', '1', path.join(outDir, name)]);
};
if (want('formats')) {
  await page.getByRole('button', { name: 'Cerrar el panel de sonido' }).click().catch(() => undefined);
  const runs = [
    { label: 'MP4', ext: 'mp4', profile: /Alta calidad/ },
    { label: 'MKV', ext: 'mkv', custom: 'MKV (.mkv)' },
    { label: 'MOV ProRes 422 HQ', ext: 'mov', custom: 'MOV ProRes 422 HQ (.mov)' },
    { label: 'WebM (VP9)', ext: 'webm', custom: 'WebM (VP9) (.webm)' },
    { label: 'MPEG-2', ext: 'mpg', custom: 'MPEG-2 (.mpg) (.mpg)' },
    { label: 'AVI (Xvid)', ext: 'avi', custom: 'AVI (Xvid) (.avi)' },
  ];
  for (const run of runs) {
   try {
    const file = path.join(exportDir, `film-${run.ext}-${run.label.replace(/\W+/g, '')}.${run.ext}`);
    await saveTo(file);
    await page.getByRole('button', { name: 'Exportar' }).click();
    await page.waitForTimeout(600);
    if (run.custom) {
      await page.getByRole('radio', { name: /Personalizado/ }).click();
      await page.getByRole('radio', { name: 'HD', exact: true }).click();
      await page.getByLabel('Tipo de archivo').selectOption({ label: run.custom });
      if (run.label === 'MKV') {
        await s.shots4('07-export-custom-format');
      }
    } else {
      await page.getByRole('radio', { name: run.profile }).click();
    }
    const t = Date.now();
    await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
    await page.getByText('Tu película está lista').waitFor({ timeout: 900000 });
    note(`export ${run.label}: ${((Date.now() - t) / 1000).toFixed(1)} s, ${(existsSync(file) ? statSync(file).size / 1e6 : 0).toFixed(1)} MB`);
    note(`  ffprobe ${run.label}: ${probe(file)}`);
    frame(file, globalThis.cueFrame ?? 4, `frame-${run.ext}-${run.label.replace(/\W+/g, '')}.png`);
    check(`${run.label} file exists`, existsSync(file) && statSync(file).size > 10000);
    await page.getByRole('button', { name: 'Cerrar' }).first().click();
    await page.waitForTimeout(500);
   } catch (e) {
    check(`export ${run.label}`, false, String(e.message).split('\n')[0]);
    await s.shot(`99-fail-${run.ext}-1280x720`);
    await page.keyboard.press('Escape');
   }
  }
}

// ---- vertical 9:16 with subtitles ----
if (want('vertical')) {
  const file = path.join(exportDir, 'film-vertical.mp4');
  await saveTo(file);
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(600);
  await page.getByRole('radio', { name: /Para el móvil/ }).click();
  await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
  await page.getByText('Tu película está lista').waitFor({ timeout: 900000 });
  note(`  ffprobe vertical: ${probe(file)}`);
  for (const at of [globalThis.cueFrame ?? 3, (globalThis.cueFrame ?? 3) + 0.4]) {
    frame(file, at, `frame-vertical-${at}.png`);
  }
  await page.getByRole('button', { name: 'Cerrar' }).first().click();
}

// ---- regression: play, edit, filter, text ----
if (want('regress')) {
  await page.evaluate(() => window.__muninn?.seek(0));
  await page.getByRole('button', { name: 'Reproducir' }).first().click().catch(() => undefined);
  await page.waitForTimeout(2500);
  const t1 = await page.evaluate(() => window.__muninn?.time());
  check('playback advances', (t1 ?? 0) > 0.5, `${t1?.toFixed(2)} s`);
  await page.keyboard.press('Space');
  const tiles = page.locator('[aria-label^="Escena "][aria-pressed]');
  const n0 = await tiles.count();
  await tiles.nth(1).click();
  await page.waitForTimeout(500);
  await s.shot('08-regress-scene-selected-1280x720');
  await page.keyboard.press('Delete');
  await s.settle('scene removed');
  check('deleting a scene removes it', (await tiles.count()) === n0 - 1, `${n0} -> ${await tiles.count()}`);
  await page.keyboard.press('Control+z');
  await s.settle('undo');
  check('undo brings it back', (await tiles.count()) === n0);
  await page.getByRole('button', { name: 'Añadir', exact: true }).click();
  await page.getByRole('menuitem', { name: /^Texto/ }).click();
  await s.settle('text added');
  await s.shot('09-regress-text-1280x720');
}
writeFileSync(path.join(outDir, 'REPORT.txt'), report.join('\n') + '\n');
await s.app.close();
console.log('done');
