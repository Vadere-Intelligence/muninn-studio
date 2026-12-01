// Lot 5 review + regression pass: drives the real app (Playwright + Electron, dev build) over ~/projects/photostory-media.
//  regress  new project from a short folder + a song, play, reorder, transition, duration lock, intro, undo/redo, MP4 export, Blu-ray ISO (with the menu step)
//  menu     the menu editor: templates, personalise, keyboard remote, DVD tab, screenshots 1280x720 + 1920x1080, dark + light
//  extras   the "Más" tab: GIF, still, audio, frames, label and cover, YouTube (the browser is not opened)
// Usage: node app/scripts/review-lot5.mjs [--only regress,menu,extras] [--out out/review/lot5]
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, statSync, symlinkSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const repo = path.resolve(appDir, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const outDir = path.resolve(repo, opt('out', 'out/review/lot5'));
const only = opt('only', '')?.split(',').filter(Boolean) ?? [];
const want = (name) => only.length === 0 || only.includes(name);
const media = path.join(os.homedir(), 'projects/photostory-media');
const songs = readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort().map((f) => path.join(media, 'music', f));
const base = path.join(os.homedir(), '.cache', 'muninn-lot5');
const bigOut = path.join(os.homedir(), 'projects/photostory/out/lot5');
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });
mkdirSync(bigOut, { recursive: true });

const results = [];
const note = (line) => {
  console.log(line);
  results.push(line);
};
const check = (ok, what) => {
  note(`${ok ? 'PASS' : 'FAIL'} ${what}`);
  if (!ok) {
    process.exitCode = 1;
  }
};

function shortFolder(count = 8) {
  const dir = mkdtempSync(path.join(base, 'short-'));
  for (const f of readdirSync(path.join(media, 'photos')).sort().slice(0, count)) {
    symlinkSync(path.join(media, 'photos', f), path.join(dir, f));
  }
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
  page.on('console', (m) => (m.type() === 'error' || m.type() === 'warning') && console.log(`[ui:${m.type()}] ${m.text().slice(0, 300)}`));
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
  // One configurable stub for every native dialog.
  const stub = async (cfg) => {
    await app.evaluate(({ dialog }, c) => {
      globalThis.__cfg = { ...(globalThis.__cfg ?? {}), ...c };
      dialog.showOpenDialog = async (_w, options) => {
        const cf = globalThis.__cfg;
        const title = options.title ?? '';
        if (options.properties?.includes('openDirectory')) {
          return { canceled: false, filePaths: [title.includes('dónde') ? cf.outDir : cf.folder] };
        }
        if (title.includes('canción')) {
          return { canceled: false, filePaths: [cf.songs[0]] };
        }
        if (title.includes('una foto')) {
          return { canceled: false, filePaths: [cf.image] };
        }
        if (title.includes('imagen del disco')) {
          return { canceled: false, filePaths: [cf.iso] };
        }
        if (title.includes('fotos')) {
          return { canceled: false, filePaths: cf.photos ?? [] };
        }
        return { canceled: false, filePaths: cf.songs };
      };
      dialog.showSaveDialog = async (_w, options) => {
        const cf = globalThis.__cfg;
        return { canceled: false, filePath: cf.saveDir + '/' + options.defaultPath.split('/').pop() };
      };
    }, cfg);
  };
  return { app, page, size, shot, theme, shots4, settle, stub };
}

const cleanCheck = async (page) => {
  const start = page.getByRole('button', { name: 'Empezar' });
  await start.waitFor();
  await start.click();
};

async function newProject(s, folder, songList) {
  const { page } = s;
  await s.stub({ folder, songs: songList, saveDir: bigOut, outDir: bigOut, image: path.join(media, 'photos', readdirSync(path.join(media, 'photos')).sort()[3]) });
  await s.size(1280, 720);
  await cleanCheck(page);
  await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
  await page.getByText('Arrastra tus canciones aquí').click();
  await page.waitForTimeout(1500);
  const t0 = Date.now();
  await page.getByRole('button', { name: /Crear película/ }).click();
  while ((await page.getByLabel('Vista previa de la película').count()) === 0) {
    if ((Date.now() - t0) / 1000 > 1500) {
      throw new Error('creating the project took more than 25 minutes');
    }
    await page.waitForTimeout(500);
  }
  note(`project created in ${((Date.now() - t0) / 1000).toFixed(1)} s`);
  await page.waitForTimeout(1500);
  await s.settle('initial');
}

const latestProject = () => {
  const dir = path.join(base, 'projects');
  return readdirSync(dir).filter((f) => f.endsWith('.json')).map((f) => path.join(dir, f)).sort((x, y) => statSync(y).mtimeMs - statSync(x).mtimeMs)[0];
};
const readProject = () => JSON.parse(readFileSync(latestProject(), 'utf8'));
const probe = (file, entries) => spawnSync('ffprobe', ['-v', 'error', '-show_entries', entries, '-of', 'default=nw=1', file], { encoding: 'utf8' }).stdout.replace(/\n/g, ' ');

const folder = shortFolder(8);
const s = await launch({ MUNINN_FIRST_RUN: '1' });
const { page } = s;
await newProject(s, folder, [songs[1]]);

// ================= regress =================
if (want('regress')) {
  const tiles = () => page.locator('[aria-label^="Escena "][aria-pressed]');
  const order = async () => (readProject().films[0].tracks.visual.map((c) => path.basename(c.source)));
  const n0 = await tiles().count();
  check(n0 >= 4, `scenes in the storyboard: ${n0}`);

  // play
  const before = await page.evaluate(() => document.querySelector('[aria-label="Vista previa de la película"]')?.getBoundingClientRect().width ?? 0);
  await page.getByRole('button', { name: 'Reproducir' }).first().click();
  await page.waitForTimeout(2500);
  const paused = await page.getByRole('button', { name: 'Pausa' }).count();
  check(paused > 0 && before > 0, 'preview plays (button turns into Pausa)');
  await s.shot('r01-playing-1280x720');
  await page.getByRole('button', { name: 'Pausa' }).first().click();

  // reorder by dragging the first scene after the third
  const o1 = await order();
  const a = await tiles().nth(1).boundingBox();
  const b = await tiles().nth(3).boundingBox();
  await page.mouse.move(a.x + a.width / 2, a.y + a.height / 2);
  await page.mouse.down();
  await page.mouse.move(a.x + a.width / 2 + 20, a.y + a.height / 2, { steps: 4 });
  await page.mouse.move(b.x + b.width / 2 + 30, b.y + b.height / 2, { steps: 12 });
  await page.mouse.up();
  await s.settle('reordered');
  const o2 = await order();
  check(JSON.stringify(o1) !== JSON.stringify(o2), `reorder changed the order (${o1.slice(0, 4).map((x) => x.slice(0, 8)).join(',')} -> ${o2.slice(0, 4).map((x) => x.slice(0, 8)).join(',')})`);

  // undo / redo
  await page.keyboard.press('Control+z');
  await s.settle('undo reorder');
  check(JSON.stringify(await order()) === JSON.stringify(o1), 'undo restores the order');
  await page.keyboard.press('Control+Shift+z');
  await s.settle('redo reorder');
  check(JSON.stringify(await order()) === JSON.stringify(o2), 'redo re-applies the reorder');

  // transition
  const t1 = readProject().films[0].tracks.visual[1].transition?.name;
  await page.locator('button[aria-label^="Transición:"]').nth(1).click();
  await page.waitForTimeout(2000);
  const options = page.locator('[aria-label="Transiciones"] button[aria-pressed="false"]');
  await options.nth(2).click();
  await s.settle('transition changed');
  const t2 = readProject().films[0].tracks.visual[1].transition?.name;
  check(t1 !== t2 && !!t2, `transition changed ${t1} -> ${t2}`);
  await page.keyboard.press('Escape');

  // duration lock
  await tiles().nth(2).click();
  await page.waitForTimeout(600);
  const slider = page.getByRole('slider', { name: 'Duración' }).first();
  await slider.focus();
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('ArrowRight');
  await s.settle('duration set');
  const clip = readProject().films[0].tracks.visual[2];
  check(clip.durationLocked === true, `duration lock stored (duration ${clip.duration})`);
  await s.shot('r02-duration-1280x720');

  // intro
  await page.getByRole('button', { name: 'Portada con el lugar y la fecha' }).click();
  await page.waitForTimeout(500);
  await page.getByRole('textbox', { name: 'Lugar' }).fill('Maracaibo');
  await s.settle('intro edited');
  for (let i = 0; i < 30 && readProject().films[0].intro?.place !== 'Maracaibo'; i++) {
    await page.waitForTimeout(300);
  }
  check(readProject().films[0].intro?.place === 'Maracaibo', 'intro place saved');
  await page.keyboard.press('Escape');
  await s.shot('r03-intro-1280x720');

  // MP4 export
  const mp4 = path.join(bigOut, 'regress.mp4');
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(600);
  await s.shot('r04-export-1280x720');
  await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
  await page.getByText('Tu película está lista').waitFor({ timeout: 900000 });
  const info = probe(path.join(bigOut, `${readProject().name}.mp4`), 'stream=codec_name,width,height:format=duration');
  check(/h264/.test(info) && /1920/.test(info), `MP4 export: ${info}`);
  await page.getByRole('button', { name: 'Cerrar' }).first().click();
  void mp4;
}

// ================= menu editor =================
if (want('menu')) {
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(600);
  await page.getByRole('radio', { name: 'Blu-ray' }).or(page.getByRole('button', { name: 'Blu-ray' })).first().click().catch(async () => {
    await page.getByText('Blu-ray', { exact: true }).first().click();
  });
  await page.waitForTimeout(800);
  await s.shot('m01-bluray-config-1280x720');
  await page.getByRole('button', { name: /Siguiente: el menú/ }).click();
  await page.getByRole('application').waitFor({ timeout: 60000 });
  await page.waitForTimeout(1200);
  await s.shots4('m02-menu-cine');

  // templates
  for (const name of ['Viaje', 'Familia', 'Boda', 'Navidad', 'Minimal', 'Elegante', 'Verano']) {
    await page.getByRole('radio', { name: new RegExp(`^${name}:`) }).click();
    await page.waitForTimeout(3200);
    await s.shot(`m03-template-${name.toLowerCase()}-1280x720`);
  }
  await page.getByRole('radio', { name: /^Cine:/ }).click();
  await page.waitForTimeout(1500);

  // keyboard remote
  const sim = page.getByRole('application');
  await sim.focus();
  const focusLabel = async () => page.locator('button[aria-current="true"]').first().getAttribute('aria-label');
  const f0 = await focusLabel();
  await page.keyboard.press('ArrowDown');
  const f1 = await focusLabel();
  check(f0 !== f1, `ArrowDown moves the highlight (${f0} -> ${f1})`);
  await page.keyboard.press('ArrowUp');
  check((await focusLabel()) === f0, 'ArrowUp comes back');
  // go to chapters
  await page.getByRole('button', { name: 'Capítulos', exact: true }).first().click().catch(() => undefined);
  await page.waitForTimeout(800);
  await s.shot('m04-simulated-chapters-1280x720');
  await page.keyboard.press('Escape');
  await page.waitForTimeout(400);
  const back = await focusLabel();
  check(!!back, `Esc returns to the main menu (focus ${back})`);

  // personalise
  await page.getByRole('button', { name: /Personalizar/ }).click();
  await page.waitForTimeout(500);
  await page.getByLabel('Título del menú').fill('Nuestro viaje');
  await page.getByLabel('Línea de debajo').fill('Verano de 2026');
  await page.waitForTimeout(1800);
  await s.shots4('m05-personalise');
  await page.getByRole('button', { name: /Elegir una foto/ }).click();
  await page.waitForTimeout(1800);
  await s.shot('m06-background-photo-1280x720');
  const motion = page.getByRole('switch', { name: 'Fondo en movimiento' });
  if ((await motion.getAttribute('aria-checked')) !== 'true') {
    await motion.click();
  }
  await page.waitForTimeout(400);
  await s.shot('m07-animated-options-1280x720');
  await page.getByLabel('Música del menú').selectOption({ index: 1 });
  await s.stub({ saveDir: bigOut });
  const t = Date.now();
  await page.getByRole('button', { name: 'Crear el disco' }).click();
  await page.getByText('Tu disco está listo').waitFor({ timeout: 1500000 });
  note(`Blu-ray ISO through the app took ${((Date.now() - t) / 1000).toFixed(0)} s`);
  await s.shot('m08-disc-done-1280x720');
  const isoName = readdirSync(bigOut).filter((f) => f.endsWith('.iso')).map((f) => path.join(bigOut, f)).sort((x, y) => statSync(y).mtimeMs - statSync(x).mtimeMs)[0];
  check(!!isoName && statSync(isoName).size > 10_000_000, `ISO written: ${isoName} (${statSync(isoName).size} bytes)`);
  await page.getByRole('button', { name: 'Cerrar' }).first().click();

  // DVD tab
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(500);
  await page.getByText('DVD', { exact: true }).first().click();
  await page.waitForTimeout(1000);
  await s.shots4('m09-dvd-config');
  await page.getByRole('button', { name: /Siguiente: el menú/ }).click();
  await page.getByRole('application').waitFor();
  await page.waitForTimeout(1500);
  await s.shot('m10-dvd-menu-1280x720');
  const animatedDisabled = await page.getByRole('button', { name: /Personalizar/ }).count();
  note(`DVD menu editor loaded (personalise button present: ${animatedDisabled})`);
  await page.getByRole('button', { name: 'Atrás' }).click();
  await page.waitForTimeout(400);
  await page.getByRole('button', { name: 'Ahora no' }).click();
}

// ================= extras =================
if (want('extras')) {
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(500);
  await page.getByText('Más', { exact: true }).first().click();
  await page.waitForTimeout(600);
  await s.shots4('x01-extras-home');
  const run = async (card, setup, waitText, file) => {
    await page.getByRole('listitem').filter({ hasText: card }).click();
    await page.waitForTimeout(400);
    if (setup) {
      await setup();
    }
    await page.getByRole('button', { name: /Elegir/ }).last().click();
    await page.getByText('Ya está').waitFor({ timeout: 900000 });
    if (file) {
      check(existsSync(file) && statSync(file).size > 1000, `${waitText}: ${file} (${statSync(file).size} bytes)`);
    }
    await page.getByRole('button', { name: 'Hacer otra cosa' }).click();
  };
  await page.getByRole('listitem').filter({ hasText: 'GIF animado' }).click();
  await s.shot('x02-gif-1280x720');
  await page.getByRole('button', { name: 'Atrás' }).click();
  const name = readProject().name;
  await run('GIF animado', null, 'GIF', path.join(bigOut, `${name}.gif`));
  await run('Solo el sonido', null, 'audio MP3', path.join(bigOut, `${name}.mp3`));
  await run('Foto de un momento', null, 'still', path.join(bigOut, `${name} (foto).jpg`));
  await run('Secuencia de imágenes', null, 'frames folder', null);
  await run('Etiqueta y carátula', null, 'label PDF', null);
  await s.shot('x03-print-done-1280x720');
  console.log(probe(path.join(bigOut, `${name}.gif`), 'stream=codec_name,width,height,nb_frames'));
  await page.keyboard.press('Escape');
}

writeFileSync(path.join(outDir, 'REPORT.txt'), results.join('\n') + '\n');
await s.app.close();
