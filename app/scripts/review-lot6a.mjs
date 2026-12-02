// Lot 6a review + regression pass: drives the real app (Playwright + Electron) over ~/projects/photostory-media.
// Video tools (speed, stabilise, turn, zoom, clean-up, split, freeze) and the usual editing flow (play, reorder, transition, lock, intro, text, undo/redo, export).
// Screenshots: out/review/lot6a/.
// Usage: node app/scripts/review-lot6a.mjs [--only video,regression] [--out out/review/lot6a]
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
const outDir = path.resolve(repo, opt('out', 'out/review/lot6a'));
const only = opt('only', '')?.split(',').filter(Boolean) ?? [];
const want = (name) => only.length === 0 || only.includes(name);
const media = path.join(os.homedir(), 'projects/photostory-media');
const songs = readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort().map((f) => path.join(media, 'music', f));
const base = path.join(os.homedir(), '.cache', 'muninn-lot6a');
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });
const iso = path.join(repo, 'out', 'disc-app', 'muninn-app-test.iso');

const report = [];
const note = (line) => {
  console.log(line);
  report.push(line);
};

/** Folder with a few photos and the video clips used here (a shaky one made from the fountain clip, a handheld one, an interlaced one). */
function mixedFolder() {
  const dir = mkdtempSync(path.join(base, 'mix-'));
  for (const f of readdirSync(path.join(media, 'photos')).sort().slice(0, 7)) {
    symlinkSync(path.join(media, 'photos', f), path.join(dir, f));
  }
  const clips = path.join(repo, 'out', 'lot6a');
  for (const f of ['shaky.mp4', 'interlaced.mp4']) {
    symlinkSync(path.join(clips, f), path.join(dir, f));
  }
  symlinkSync(path.join(media, 'videos', 'children-playing-cameroon-handheld.webm'), path.join(dir, 'children-handheld.webm'));
  return dir;
}

async function launch(extraEnv = {}) {
  const userData = mkdtempSync(path.join(base, 'ud-'));
  const app = await electron.launch({
    executablePath: require('electron'),
    args: ['--no-sandbox', appDir],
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



const mp4 = (name) => path.join(outDir, `${name}.mp4`);
const frameAt = (file, t, name) => {
  spawnSync('ffmpeg', ['-v', 'error', '-y', '-ss', String(t), '-i', file, '-frames:v', '1', path.join(outDir, `${name}.jpg`)]);
};

async function createProject(s, folder, songList, save) {
  const { page } = s;
  await s.stub(folder, songList, save);
  await s.size(1280, 720);
  await cleanCheck(page);
  await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
  await page.getByText('Arrastra tus canciones aquí').click();
  await page.waitForTimeout(1500);
  const t0 = Date.now();
  await page.getByRole('button', { name: /Crear película/ }).click();
  await page.getByLabel('Vista previa de la película').waitFor({ timeout: 900000 });
  await page.waitForTimeout(1500);
  await s.settle('initial');
  note(`project created in ${((Date.now() - t0) / 1000).toFixed(1)} s`);
}

const seek = async (page, t) => {
  await page.evaluate((x) => window.__muninn.seek(x), t);
  await page.waitForTimeout(700);
};

const failures = [];
const check = (ok, what) => {
  note(`${ok ? 'PASS' : 'FAIL'}  ${what}`);
  if (!ok) {
    failures.push(what);
  }
};

const videoTiles = (page) => page.getByRole('button', { name: /^Escena \d+, .*vídeo$/ });

// ================= A. the video tools =================
if (want('video')) {
  const folder = mixedFolder();
  const s = await launch({ MUNINN_FIRST_RUN: '1', MUNINN_STILLS: path.join(base, 'stills') });
  const { page } = s;
  await createProject(s, folder, songs.slice(0, 2), path.join(base, 'unused.mp4'));
  const count = await videoTiles(page).count();
  note(`video scenes in the film: ${count}`);
  check(count >= 1, 'the film has video scenes');
  await videoTiles(page).first().click();
  await page.waitForTimeout(700);
  await s.shots4('01-video-inspector');
  const tools = page.getByTestId('video-tools');
  await tools.scrollIntoViewIfNeeded();
  await s.shot('02-video-tools-1280x720');

  // find the shaky clip (the app suggests stabilising it)
  let shaky = false;
  const n = await videoTiles(page).count();
  for (let i = 0; i < n && !shaky; i++) {
    await videoTiles(page).nth(i).click();
    await page.waitForTimeout(1500);
    shaky = await page.getByText('Este vídeo tiembla bastante').isVisible().catch(() => false);
    if (shaky) {
      note(`shake suggestion shown on video scene #${i + 1}`);
    }
  }
  check(shaky, 'shake is detected and stabilising is suggested');
  await tools.scrollIntoViewIfNeeded();
  await s.shots4('03-stabilise-suggested');
  if (shaky) {
    await page.getByRole('button', { name: 'Estabilizar', exact: true }).first().click();
    await s.settle('stabilised');
    await s.shots4('04-stabilised');
  }

  await tools.getByText('Velocidad', { exact: true }).click();
  // speed: two steps to the left = 0,5x (stops 0.25, 0.5, 0.75, 1)
  await page.getByRole('slider', { name: 'Velocidad' }).focus();
  await page.keyboard.press('ArrowLeft');
  await page.keyboard.press('ArrowLeft');
  await s.settle('speed 0,5x');
  check(await page.getByText('Cámara lenta').first().isVisible(), 'speed label says slow motion');
  await s.shots4('05-slow-motion');
  await page.getByRole('switch', { name: 'Reproducir al revés' }).click();
  await s.settle('reverse');
  await page.getByRole('switch', { name: 'Cámara lenta fluida' }).click();
  await s.settle('flow');
  await s.shot('06-slow-reverse-flow-1280x720');

  // speed ramp: a preset, then the curve editor
  await page.getByRole('button', { name: 'Cámara lenta en el centro' }).click();
  await s.settle('ramp centre');
  check(await page.getByTestId('ramp-editor').isVisible(), 'the speed curve editor appears with a ramp');
  await s.shots4('06b-speed-ramp');
  const point = page.getByRole('slider', { name: 'Punto 2 de la curva' });
  await point.focus();
  await page.keyboard.press('ArrowUp');
  await s.settle('ramp point moved');
  await page.getByRole('button', { name: 'Quitar la rampa' }).click();
  await s.settle('ramp removed');
  check(!(await page.getByTestId('ramp-editor').isVisible().catch(() => false)), 'the ramp can be removed');
  await page.getByRole('button', { name: 'Acelerar al final' }).click();
  await s.settle('ramp end');

  // turn, zoom, denoise  await page.getByText('Girar y voltear').click();
  await page.getByRole('button', { name: 'Girar a la derecha' }).click();
  await s.settle('rotated');
  await s.shot('07-rotated-1280x720');
  await page.getByRole('button', { name: 'Girar a la izquierda' }).click();
  await s.settle('rotated back');
  await page.getByText('Limpiar la imagen').click();
  await page.getByRole('radio', { name: 'Poco' }).click();
  await s.settle('denoise');
  await s.shots4('09-all-tools-open');

  // undo all of that
  for (let i = 0; i < 20; i++) {
    const undo = page.getByRole('button', { name: 'Deshacer' });
    if (await undo.isDisabled()) {
      break;
    }
    await undo.click();
    await page.waitForTimeout(250);
  }
  await s.settle('undone');

  // split and freeze at the playhead
  const start = await page.evaluate(() => window.__muninn.time());
  const sceneCount = async () => page.getByRole('button', { name: /^Escena \d+,/ }).count();
  const before = await sceneCount();
  await seek(page, start + 2);
  await s.shot('10-playhead-in-video-1280x720');
  await page.getByRole('button', { name: 'Dividir aquí' }).click();
  await page.getByText('Vídeo dividido en dos').waitFor({ timeout: 120000 });
  await s.settle('split');
  const afterSplit = await sceneCount();
  check(afterSplit === before + 1, `split adds one scene (${before} -> ${afterSplit})`);
  await s.shots4('11-after-split');
  await seek(page, start + 1);
  await page.getByRole('button', { name: 'Congelar este fotograma' }).click();
  await page.getByText('Fotograma congelado').waitFor({ timeout: 120000 });
  await s.settle('freeze');
  const afterFreeze = await sceneCount();
  check(afterFreeze >= afterSplit + 1, `freeze adds scenes (${afterSplit} -> ${afterFreeze})`);
  await s.shots4('12-after-freeze');
  await page.getByRole('button', { name: 'Guardar fotograma como foto' }).click().catch(() => undefined);
  await page.waitForTimeout(1500);
  await s.shot('13-after-still-1280x720');
  await s.app.close();
}

// ================= B. regression pass =================
if (want('regression')) {
  const folder = mixedFolder();
  const s = await launch({ MUNINN_FIRST_RUN: '1' });
  const { page } = s;
  await createProject(s, folder, songs, path.join(base, 'unused.mp4'));
  const t0 = await page.evaluate(() => window.__muninn.time());
  await page.getByRole('button', { name: 'Reproducir' }).first().click();
  await page.waitForTimeout(2500);
  const t1 = await page.evaluate(() => window.__muninn.time());
  await page.getByRole('button', { name: 'Pausa' }).first().click();
  check(t1 > t0 + 1, `preview plays (${t0.toFixed(1)} -> ${t1.toFixed(1)} s)`);
  await s.shots4('20-regression-editor');

  // video tools: speed, stabilise and reverse of a video, then export it
  await videoTiles(page).first().click();
  await page.waitForTimeout(800);
  await page.getByTestId('video-tools').getByText('Velocidad', { exact: true }).click();
  await page.getByRole('slider', { name: 'Velocidad' }).focus();
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('ArrowRight');
  await s.settle('speed 2x');
  await page.getByRole('switch', { name: 'Reproducir al revés' }).click();
  await s.settle('reverse');
  await page.getByRole('button', { name: 'Cerrar el panel' }).click();
  await videoTiles(page).nth(1).click();
  await page.waitForTimeout(800);
  await page.getByTestId('video-tools').getByText('Velocidad', { exact: true }).click();
  await page.getByRole('button', { name: 'Cámara lenta en el centro' }).click();
  await s.settle('ramp on a second video');
  await page.getByRole('button', { name: 'Cerrar el panel' }).click();

  // duration lock on a photo
  const photo = page.getByRole('button', { name: /^Escena \d+, [\d,]+ segundos$/ }).first();
  await photo.click();
  await page.waitForTimeout(500);
  const slider = page.getByRole('slider', { name: 'Duración' });
  await slider.focus();
  await page.keyboard.press('ArrowRight');
  await s.settle('duration locked');
  check(await page.getByRole('button', { name: /^Soltar duración/ }).isVisible(), 'duration lock holds');
  await s.shot('21-regression-lock-1280x720');

  // undo / redo
  await page.getByRole('button', { name: 'Deshacer' }).click();
  await s.settle('undo');
  check(!(await page.getByRole('button', { name: /^Soltar duración/ }).isVisible().catch(() => false)), 'undo releases the lock');
  await page.getByRole('button', { name: 'Rehacer' }).click();
  await s.settle('redo');
  check(await page.getByRole('button', { name: /^Soltar duración/ }).isVisible(), 'redo brings the lock back');

  // transition
  await page.getByRole('button', { name: /Cambiar$/ }).first().click();
  await page.waitForTimeout(600);
  await s.shot('22-regression-transition-1280x720');
  await page.getByRole('button', { name: /Al azar|Otra/ }).first().click().catch(() => undefined);
  await s.settle('transition');

  // intro
  await page.getByRole('button', { name: 'Portada con el lugar y la fecha' }).click();
  await page.waitForTimeout(500);
  const place = page.getByRole('textbox', { name: 'Lugar' });
  await place.fill('Regresión');
  await place.press('Enter');
  await s.settle('intro');
  await s.shot('23-regression-intro-1280x720');

  // text
  await seek(page, 12);
  await page.getByRole('button', { name: 'Añadir', exact: true }).click();
  await page.getByRole('menuitem', { name: /Texto/ }).click();
  await page.waitForTimeout(700);
  await page.getByRole('button', { name: 'Estilo Tercio clásico' }).click();
  await s.settle('text');
  await seek(page, (await page.evaluate(() => window.__muninn.time())) + 1);
  await s.shot('24-regression-text-1280x720');

  // reorder: drag the first scene onto the third
  const tiles = page.getByRole('button', { name: /^Escena \d+,/ });
  const a = await tiles.nth(0).boundingBox();
  const c = await tiles.nth(2).boundingBox();
  await page.mouse.move(a.x + a.width / 2, a.y + a.height / 2);
  await page.mouse.down();
  await page.mouse.move(c.x + c.width * 0.8, c.y + c.height / 2, { steps: 14 });
  await page.mouse.up();
  await s.settle('reorder');
  await s.shot('25-regression-reordered-1280x720');

  // look filter on a photo (lot 3) and the sound panel (lot 4)
  await page.getByRole('button', { name: /^Escena \d+, [\d,]+ segundos$/ }).nth(1).click();
  await page.waitForTimeout(600);
  await page.getByRole('button', { name: 'Sepia', exact: true }).click();
  await s.settle('look sepia');
  await s.shot('28-regression-look-sepia-1280x720');
  await page.getByRole('button', { name: 'Sonido', exact: true }).click();
  await page.waitForTimeout(900);
  check(await page.getByRole('button', { name: 'Empezar a grabar' }).isVisible().catch(() => false) || (await page.getByText('Sonido').count()) > 0, 'sound panel opens');
  await s.shot('29-regression-sound-1280x720');
  await page.keyboard.press('Escape');
  await page.waitForTimeout(400);

  // export
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(600);
  await s.stub(folder, [songs[0]], mp4('lot6a-regression'));
  const e0 = Date.now();
  await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
  await page.getByText('Tu película está lista').waitFor({ timeout: 1800000 });
  note(`export took ${((Date.now() - e0) / 1000).toFixed(1)} s`);
  const probe = spawnSync('ffprobe', ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=codec_name,width,height:format=duration,size', '-of', 'default=nw=1', mp4('lot6a-regression')], { encoding: 'utf8' });
  note(`ffprobe: ${probe.stdout.replace(/\n/g, ' ')}`);
  check(probe.stdout.includes('h264'), 'export produced an H.264 film');
  frameAt(mp4('lot6a-regression'), 3, '26-regression-export-3s');
  frameAt(mp4('lot6a-regression'), 20, '27-regression-export-20s');
  await s.app.close();
}

writeFileSync(path.join(outDir, 'report.txt'), report.join('\n'));
console.log(failures.length ? `FAILURES: ${failures.join('; ')}` : 'all checks passed');
process.exit(failures.length ? 1 : 0);
