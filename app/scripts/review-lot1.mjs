// Lot 1 review: drives the real app (Playwright + Electron, dev build) over ~/projects/photostory-media and its 4 songs.
// Checks the review fixes (title = slide, Spanish transitions, added photos, songs, async music), the export profiles, the burn dialog
// (always simulated: MUNINN_FAKE_DRIVE=1, nothing is ever written to a disc) and the check screen. Screenshots: out/review/lot1/.
// Usage: node app/scripts/review-lot1.mjs [--only a,b] [--out out/review/lot1] [--keep-project path]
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
const outDir = path.resolve(repo, opt('out', 'out/review/lot1'));
const only = opt('only', '')?.split(',').filter(Boolean) ?? [];
const want = (name) => only.length === 0 || only.includes(name);
const media = path.join(os.homedir(), 'projects/photostory-media');
const songs = readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort().map((f) => path.join(media, 'music', f));
const base = path.join(os.homedir(), '.cache', 'muninn-lot1');
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });
const iso = path.join(repo, 'out', 'disc-app', 'muninn-app-test.iso');

const report = [];
const note = (line) => {
  console.log(line);
  report.push(line);
};

/** Short folder (8 photos) for the quick exports. */
function shortFolder() {
  const dir = mkdtempSync(path.join(base, 'short-'));
  for (const f of readdirSync(path.join(media, 'photos')).sort().slice(0, 8)) {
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

// ================= 1. check screen =================
if (want('check')) {
  const s = await launch({ MUNINN_FIRST_RUN: '1' });
  await s.page.getByRole('heading', { name: /Esto es lo que Muninn necesita/ }).waitFor();
  await s.page.waitForTimeout(600);
  await s.shots4('01-check-ok');
  await s.app.close();

  const bad = await launch({ MUNINN_MODELS: path.join(base, 'no-models'), MUNINN_NO_BURN_TOOLS: '1' });
  await bad.page.getByRole('heading', { name: /Esto es lo que Muninn necesita/ }).waitFor();
  await bad.page.waitForTimeout(600);
  await bad.shots4('02-check-missing');
  const disabled = await bad.page.getByRole('button', { name: 'Empezar' }).isDisabled();
  note(`check screen with missing models: Empezar disabled = ${disabled}`);
  await bad.app.close();
}

// ================= 2. full project: fixes B1, B2, B3 =================
let projectPath = null;
if (want('project')) {
  const s = await launch({ MUNINN_FIRST_RUN: '1' });
  const { page } = s;
  await s.stub(path.join(media), songs, path.join(base, 'unused.mp4'));
  await s.size(1280, 720);
  await cleanCheck(page);
  await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
  await page.getByText('Arrastra tus canciones aquí').click();
  await page.waitForTimeout(2500);
  await s.shots4('03-start-ready');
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

  // B1: header title and slide text come from the same source
  const header = (await page.getByRole('button', { name: /Nombre de la película/ }).innerText()).trim();
  const slide = (await page.getByRole('button', { name: 'Portada con el lugar y la fecha' }).innerText()).trim();
  note(`B1 header title: "${header}" · slide tile: "${slide}"`);
  await s.shots4('04-editor-b1');
  await page.getByRole('button', { name: 'Portada con el lugar y la fecha' }).click();
  await page.waitForTimeout(500);
  await page.getByRole('textbox', { name: 'Lugar' }).fill('Maracaibo');
  await page.getByRole('textbox', { name: 'Fecha' }).fill('2006–2026');
  await s.settle('intro edited');
  const header2 = (await page.getByRole('button', { name: /Nombre de la película/ }).innerText()).trim();
  note(`B1 after editing the slide: header "${header2}"`);
  await s.shot('05-title-follows-slide-1280x720');

  // B2: Spanish transitions, families, search
  await page.keyboard.press('Escape');
  await page.locator('button[aria-label^="Transición:"]').nth(3).click();
  await page.waitForTimeout(2500);
  await s.shots4('06-transitions-families');
  const search = page.getByRole('searchbox', { name: 'Buscar transición' });
  await search.fill('zoom');
  await page.waitForTimeout(2000);
  await s.shot('07-transitions-search-zoom-1280x720');
  const names = await page.locator('[aria-label="Transiciones"] button[aria-pressed]').evaluateAll((els) => els.map((e) => e.getAttribute('aria-label')));
  note(`B2 search "zoom" gives: ${names.join(', ')}`);
  await search.fill('quemado');
  await page.waitForTimeout(1500);
  await s.shot('08-transitions-search-quemado-1280x720');
  await search.fill('');
  await page.keyboard.press('Escape');

  // B3: music edits, timings (async music)
  const projectsDir = path.join(base, 'projects');
  projectPath = readdirSync(projectsDir).filter((f) => f.endsWith('.json')).map((f) => path.join(projectsDir, f)).sort((x, y) => statSync(y).mtimeMs - statSync(x).mtimeMs)[0] ?? null;
  note(`project file: ${projectPath}`);

  // remove the last song with the real UI and watch the indicator
  await page.mouse.move(600, 700);
  const songBlocks = page.locator('[aria-label="Canciones"] > div');
  const before = await page.locator('[aria-label^="Quitar "]').count();
  note(`music lane has ${before} removable songs`);
  const lastRemove = page.locator('[aria-label^="Quitar "]').last();
  await lastRemove.dispatchEvent('click');
  const t1 = Date.now();
  let sawIndicator = false;
  for (let i = 0; i < 400; i++) {
    if ((await page.getByText('Actualizando música…').count()) > 0 && !sawIndicator) {
      sawIndicator = true;
      note(`music indicator appeared after ${Date.now() - t1} ms`);
      await s.shot('09-music-updating-1280x720');
    }
    if ((await page.getByRole('status').filter({ hasText: 'Guardado' }).count()) > 0 && i > 3) {
      break;
    }
    await page.waitForTimeout(100);
  }
  note(`B3 removed a song: UI back to "Guardado" in ${Date.now() - t1} ms (indicator seen: ${sawIndicator})`);
  await page.waitForFunction(() => !document.body.innerText.includes('Actualizando música…'), null, { timeout: 120000 });
  note(`B3 music mix finished ${Date.now() - t1} ms after the click`);
  await s.shot('10-after-song-removed-1280x720');
  await page.keyboard.press('Control+z');
  await s.settle('undo song');

  // photos and a video added by hand: same face framing as the director's photos, and the video keeps its sound
  const extraDir = mkdtempSync(path.join(base, 'extra-'));
  const extras = [];
  for (const f of readdirSync(path.join(media, 'photos')).sort().slice(3, 5)) {
    const link = path.join(extraDir, `nueva-${f}`);
    symlinkSync(path.join(media, 'photos', f), link);
    extras.push(link);
  }
  const vid = readdirSync(path.join(media, 'videos')).sort()[0];
  const vlink = path.join(extraDir, `nuevo-${vid}`);
  symlinkSync(path.join(media, 'videos', vid), vlink);
  extras.push(vlink);
  await s.stub(path.join(media), songs, path.join(base, 'unused.mp4'), extras);
  const tilesCount = await page.locator('[aria-label^="Escena "][aria-pressed]').count();
  const t2 = Date.now();
  await page.getByRole('button', { name: 'Añadir fotos o vídeos' }).click();
  await page.waitForTimeout(800);
  await s.settle('added media');
  note(`added 2 photos + 1 video in ${Date.now() - t2} ms; scenes ${tilesCount} -> ${await page.locator('[aria-label^="Escena "][aria-pressed]').count()}`);
  await page.locator('[aria-label^="Escena "][aria-pressed]', { hasText: '' }).first().scrollIntoViewIfNeeded();
  const saved = JSON.parse(await (await import('node:fs/promises')).readFile(projectPath, 'utf8'));
  const added = saved.films[0].tracks.visual.filter((c) => (c.why ?? []).some((w) => w.includes('Añadida por ti')));
  for (const c of added) {
    note(`  added ${c.kind} ${path.basename(c.source)}: kenBurns=${c.kenBurns ? 'yes' : 'no'} volume=${c.volume} why=${JSON.stringify(c.why)}`);
  }
  note(`  original sound track present: ${saved.films[0].tracks.audio.some((t) => t.kind === 'original')}`);
  await s.shot('11-media-added-1280x720');
  await s.app.close();
}

// ================= 3. async music: measured on the server (before = waiting for the mix, after = deferred) =================
if (want('bench')) {
  if (!projectPath) {
    const dir = path.join(base, 'projects');
    projectPath = readdirSync(dir).filter((f) => f.endsWith('.json')).map((f) => path.join(dir, f)).sort((x, y) => statSync(y).mtimeMs - statSync(x).mtimeMs)[0] ?? null;
  }
  const s = await launch({});
  const { page } = s;
  await cleanCheck(page);
  const r = await page.evaluate(async (file) => {
    let id = 9000;
    const call = (method, params) => window.muninn.call(method, params, id++);
    const timed = async (label, fn) => {
      const t = performance.now();
      const v = await fn();
      return [Math.round(performance.now() - t), v];
    };
    const opened = await call('project.open', { path: file });
    let project = opened.project;
    const music = project.films[0].tracks.audio.find((a) => a.kind === 'music');
    const out = {};
    // edit 1: crossfade tweak -> a new mix is needed (blocking prepare = old behaviour)
    music.songs[0].duration = Math.round((music.songs[0].duration - 2.5) * 10) / 10;
    const [updateMs, upd] = await timed('update', () => call('project.update', { project }));
    project = upd.project;
    out.updateMs = updateMs;
    [out.blockingPrepareMs] = await timed('blocking', () => call('preview.prepare', { project, width: 960 }));
    // edit 2: another tweak, deferred prepare (new behaviour)
    const m2 = project.films[0].tracks.audio.find((a) => a.kind === 'music');
    m2.songs[0].duration = Math.round((m2.songs[0].duration - 2.5) * 10) / 10;
    const upd2 = await call('project.update', { project });
    project = upd2.project;
    const [deferMs, rep] = await timed('defer', () => call('preview.prepare', { project, width: 960, deferAudio: true }));
    out.deferredPrepareMs = deferMs;
    out.audioPending = !!rep.audioPending;
    if (rep.audioPending) {
      [out.audioJobMs] = await timed('job', () => call('preview.audio', { path: rep.audioPending }));
    }
    return out;
  }, projectPath);
  note(`BENCH ${JSON.stringify(r)}`);
  await s.app.close();
}

// ================= 4. exports: profiles, vertical, HEVC =================
if (want('export')) {
  const folder = shortFolder();
  const s = await launch({ MUNINN_FIRST_RUN: '1' });
  const { page } = s;
  const mp4 = (name) => path.join(base, `${name}.mp4`);
  await s.stub(folder, [songs[1]], mp4('x'));
  await s.size(1280, 720);
  await cleanCheck(page);
  await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
  await page.getByText('Arrastra tus canciones aquí').click();
  await page.waitForTimeout(1500);
  await page.getByRole('button', { name: /Crear película/ }).click();
  await page.getByLabel('Vista previa de la película').waitFor({ timeout: 600000 });
  await page.waitForTimeout(1500);
  await s.settle('short project');
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(800);
  await s.shots4('12-export-profiles');
  await page.getByRole('radio', { name: /Personalizado/ }).click();
  await page.waitForTimeout(400);
  await s.shots4('13-export-custom');

  const run = async (profile, name) => {
    await page.getByRole('radio', { name: new RegExp(profile) }).click();
    await s.stub(folder, [songs[1]], mp4(name));
    const t = Date.now();
    await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
    await page.getByText('Tu película está lista').waitFor({ timeout: 900000 });
    note(`export "${profile}" took ${((Date.now() - t) / 1000).toFixed(1)} s`);
    const probe = spawnSync('ffprobe', ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=codec_name,width,height,r_frame_rate:format=duration,size', '-of', 'default=nw=1', mp4(name)], { encoding: 'utf8' });
    note(`  ffprobe ${name}: ${probe.stdout.replace(/\n/g, ' ')}`);
    const loud = spawnSync('ffmpeg', ['-hide_banner', '-nostats', '-i', mp4(name), '-af', 'ebur128=framelog=quiet', '-f', 'null', '-'], { encoding: 'utf8' });
    const m = /I:\s+(-?[\d.]+) LUFS/.exec(loud.stderr);
    note(`  measured loudness ${name}: ${m ? m[1] : '?'} LUFS`);
  };
  await run('Alta calidad', 'hq');
  await s.shot('14-export-done-1280x720');
  await page.getByRole('button', { name: 'Cerrar' }).first().click();
  await page.getByRole('button', { name: 'Exportar' }).click();
  await run('Más pequeño', 'hevc');
  await page.getByRole('button', { name: 'Cerrar' }).first().click();
  await page.getByRole('button', { name: 'Exportar' }).click();
  await run('Para el móvil', 'vertical');
  await page.getByRole('button', { name: 'Cerrar' }).first().click();
  await page.getByRole('button', { name: 'Exportar' }).click();
  await run('YouTube 4K', 'youtube');
  // frames of the vertical file for the review
  spawnSync('ffmpeg', ['-v', 'error', '-y', '-ss', '1.5', '-i', mp4('vertical'), '-frames:v', '1', path.join(outDir, '15-vertical-frame-intro.png')]);
  spawnSync('ffmpeg', ['-v', 'error', '-y', '-ss', '12', '-i', mp4('vertical'), '-frames:v', '1', path.join(outDir, '16-vertical-frame-photo.png')]);
  spawnSync('ffmpeg', ['-v', 'error', '-y', '-ss', '5.5', '-i', mp4('vertical'), '-frames:v', '1', path.join(outDir, '17-vertical-frame-5s.png')]);
  await s.app.close();
}

// ================= 5. burn dialog (simulated) =================
if (want('burn') && existsSync(iso)) {
  const s = await launch({ MUNINN_FIRST_RUN: '1' });
  const { page } = s;
  await s.stub(path.join(media), songs, path.join(base, 'x.mp4'));
  await s.size(1280, 720);
  await cleanCheck(page);
  await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
  await page.getByText('Arrastra tus canciones aquí').click();
  await page.waitForTimeout(1500);
  // open any project quickly: the one saved in the export run is fine, but creating one is the simplest path
  await page.getByRole('button', { name: /Crear película/ }).click();
  await page.getByLabel('Vista previa de la película').waitFor({ timeout: 900000 });
  await page.waitForTimeout(1500);
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.getByRole('radio', { name: 'Disco Blu-ray' }).or(page.getByText('Disco Blu-ray')).first().click();
  await page.waitForTimeout(1500);
  await s.shots4('18-bluray-config');
  await page.getByText(/Grabar un fichero \.iso/).click();
  await page.getByText('Grabar en disco').first().waitFor();
  await page.waitForTimeout(1500);
  await s.shots4('19-burn-ready');
  await page.getByRole('button', { name: 'Grabar el disco' }).click();
  await page.waitForTimeout(900);
  await s.shot('20-burn-running-1280x720');
  await page.getByText(/Grabación de prueba terminada/).waitFor({ timeout: 60000 });
  await s.shots4('21-burn-done');
  await s.app.close();

  // no drive and no tool
  const none = await launch({ MUNINN_FAKE_DRIVE: '', MUNINN_BURN_DRYRUN: '', MUNINN_NO_BURN_TOOLS: '1' });
  await none.stub(path.join(media), songs, path.join(base, 'x.mp4'));
  await none.size(1280, 720);
  await cleanCheck(none.page);
  await none.page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
  await none.page.getByText('Arrastra tus canciones aquí').click();
  await none.page.waitForTimeout(1500);
  await none.page.getByRole('button', { name: /Crear película/ }).click();
  await none.page.getByLabel('Vista previa de la película').waitFor({ timeout: 900000 });
  await none.page.waitForTimeout(1500);
  await none.page.getByRole('button', { name: 'Exportar' }).click();
  await none.page.getByRole('radio', { name: 'Disco Blu-ray' }).or(none.page.getByText('Disco Blu-ray')).first().click();
  await none.page.waitForTimeout(1000);
  await none.page.getByText(/Grabar un fichero \.iso/).click();
  await none.page.getByText('Grabar en disco').first().waitFor();
  await none.page.waitForTimeout(1500);
  await none.shots4('22-burn-no-drive-no-tool');
  await none.app.close();
}

writeFileSync(path.join(outDir, 'REPORT.txt'), report.join('\n') + '\n');
console.log('\nDONE');
