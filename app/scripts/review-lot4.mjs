// Lot 4 review (sound and voice): drives the real app (Playwright + Electron, dev build) over ~/projects/photostory-media and its 4 songs.
// Checks the review fixes (title = slide, Spanish transitions, added photos, songs, async music), the export profiles, the burn dialog
// (always simulated: MUNINN_FAKE_DRIVE=1, nothing is ever written to a disc) and the check screen. Screenshots: out/review/lot4/.
// Usage: node app/scripts/review-lot4.mjs [--only a,b] [--out out/review/lot4] [--keep-project path]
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
const outDir = path.resolve(repo, opt('out', 'out/review/lot4'));
const only = opt('only', '')?.split(',').filter(Boolean) ?? [];
const want = (name) => only.length === 0 || only.includes(name);
const media = path.join(os.homedir(), 'projects/photostory-media');
const songs = readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort().map((f) => path.join(media, 'music', f));
const base = path.join(os.homedir(), '.cache', 'muninn-lot4');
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

// ================= lot 4: voice, sounds, subtitles, mix, export =================
const folder = shortFolder();
const mp4 = path.join(base, 'lot4-film.mp4');
const s = await launch({ MUNINN_FIRST_RUN: '1' });
const { page } = s;
await s.stub(folder, [songs[1]], mp4);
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
await page.getByRole('button', { name: 'Sonido', exact: true }).click();
await page.waitForTimeout(700);
await s.shots4('01-panel-voice');

// -- record with the fake microphone while the preview plays
await page.evaluate(() => window.__muninn?.seek(2));
await page.getByRole('button', { name: 'Empezar a grabar' }).click();
await page.waitForTimeout(1200);
await s.shot('02-countdown-1280x720');
await page.getByRole('button', { name: 'Parar la grabación' }).waitFor({ timeout: 10000 });
await page.waitForTimeout(3000);
await s.shot('03-recording-1280x720');
const playingWhileRecording = await page.evaluate(() => window.__muninn?.time());
note(`playhead while recording: ${playingWhileRecording?.toFixed(2)} s (started at 2.00)`);
await page.getByRole('button', { name: 'Parar la grabación' }).click();
await page.getByRole('textbox', { name: 'Nombre del sonido' }).waitFor({ timeout: 60000 });
await s.settle('recording placed');
await s.shot('04-clip-editor-1280x720');
await page.getByRole('button', { name: 'Volver al panel de sonido' }).click();

// -- text to speech at 8 s
await page.evaluate(() => window.__muninn?.seek(8));
await page.getByRole('textbox', { name: 'Texto para la voz' }).fill('Aquel verano empezó con una caminata hasta la playa. Nos reímos mucho, y fue un día perfecto.');
await page.getByRole('button', { name: 'Crear la voz' }).click();
await page.getByRole('textbox', { name: 'Nombre del sonido' }).waitFor({ timeout: 120000 });
await s.settle('speech placed');
await page.getByRole('button', { name: 'Volver al panel de sonido' }).click();

// -- library effect at 14 s
await page.evaluate(() => window.__muninn?.seek(14));
await radio('Sonidos').click();
await page.waitForTimeout(800);
if ((await page.getByRole('textbox', { name: 'Buscar' }).count()) > 0) {
  await page.getByRole('textbox', { name: 'Buscar' }).fill('aplausos');
  await page.waitForTimeout(800);
  await s.shots4('05-sounds');
  const adds = page.locator('aside[aria-label="Sonido"]').getByRole('button', { name: /^Añadir / });
  note(`library search "aplausos": ${await adds.count()} results`);
  if ((await adds.count()) > 0) {
    await adds.first().click();
    await page.getByRole('textbox', { name: 'Nombre del sonido' }).waitFor({ timeout: 60000 });
    await s.settle('effect placed');
    await page.getByRole('button', { name: 'Volver al panel de sonido' }).click();
  }
  await radio('Música').click();
  await page.waitForTimeout(800);
  await s.shot('06-sounds-music-1280x720');
} else {
  note('library not installed: skipped');
  await s.shot('05-sounds-not-installed-1280x720');
}

// -- subtitles
await radio('Subtítulos').click();
await page.waitForTimeout(500);
await s.shot('07-subtitles-empty-1280x720');
await page.getByRole('button', { name: /Crear los subtítulos/ }).click();
await page.getByText(/subtítulos listos|No he oído/).first().waitFor({ timeout: 600000 });
await s.settle('subtitles');
const cueCount = await page.getByLabel('Texto del subtítulo').count();
note(`subtitle cues created: ${cueCount}`);
await page.evaluate(() => window.__muninn?.seek(9));
await page.waitForTimeout(800);
await s.shots4('08-subtitles');

// -- mix
await radio('Mezcla').click();
await page.waitForTimeout(500);
await s.shots4('09-mix');

// -- lanes expanded
await page.getByRole('button', { name: 'Cerrar el panel de sonido' }).click();
await page.getByRole('button', { name: /Voz y sonidos/ }).click();
await page.waitForTimeout(800);
await s.shots4('10-lanes');

// -- undo / redo of an audio edit
const before = await page.locator('[data-clip]').count();
for (let i = 0; i < 2; i++) {
  await page.keyboard.press('Control+z');
  await s.settle(`undo ${i + 1}`);
}
const afterUndo = await page.locator('[data-clip]').count();
for (let i = 0; i < 2; i++) {
  await page.keyboard.press('Control+Shift+z');
  await s.settle(`redo ${i + 1}`);
}
const afterRedo = await page.locator('[data-clip]').count();
note(`undo/redo of audio edits: clips ${before} -> ${afterUndo} -> ${afterRedo}`);

// -- export
await page.getByRole('button', { name: 'Exportar' }).click();
await page.waitForTimeout(600);
await page.getByRole('radio', { name: /Alta calidad/ }).click();
const t = Date.now();
await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
await page.getByText('Tu película está lista').waitFor({ timeout: 900000 });
note(`export took ${((Date.now() - t) / 1000).toFixed(1)} s`);
const streams = spawnSync('ffprobe', ['-v', 'error', '-show_entries', 'stream=index,codec_type,codec_name', '-of', 'csv=p=0', mp4], { encoding: 'utf8' });
note(`streams: ${streams.stdout.trim().replace(/\n/g, ' | ')}`);
const loud = spawnSync('ffmpeg', ['-hide_banner', '-nostats', '-i', mp4, '-af', 'ebur128=framelog=quiet', '-f', 'null', '-'], { encoding: 'utf8' });
note(`loudness: ${/I:\s+(-?[\d.]+) LUFS/.exec(loud.stderr)?.[1]} LUFS`);
spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', mp4, '-filter_complex', 'showwavespic=s=1600x240:colors=0xf4b24b', '-frames:v', '1', path.join(outDir, 'export-waveform.png')]);
await s.shot('11-export-done-1280x720');
await page.getByRole('button', { name: 'Cerrar' }).first().click();
writeFileSync(path.join(outDir, 'REPORT.txt'), report.join('\n') + '\n');
await s.app.close();
console.log('done');
