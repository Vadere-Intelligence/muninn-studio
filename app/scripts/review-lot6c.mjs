// Lot 6c review (map vehicles, GPX and mini-map, film themes, panoramas, multi-city intro): drives the real app (Playwright + Electron, dev build)
// over a 17-photo trip (make-trip-media.sh + two photos without GPS + a panorama) and its songs, then checks the exported MP4 frame by frame.
// Screenshots: out/review/lot6c/. Usage: node app/scripts/review-lot6c.mjs [--only themes,vehicles,gpx,pano,export] [--out out/review/lot6c]
import { _electron as electron } from 'playwright-core';
import { createRequire } from 'node:module';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appDir = path.resolve(here, '..');
const repo = path.resolve(appDir, '..');
const require = createRequire(import.meta.url);
const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const outDir = path.resolve(repo, opt('out', 'out/review/lot6c'));
const only = opt('only', '')?.split(',').filter(Boolean) ?? [];
const want = (name) => only.length === 0 || only.includes(name);
const media = path.join(os.homedir(), 'projects/photostory-media');
const songs = readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort().map((f) => path.join(media, 'music', f));
const base = path.join(os.homedir(), '.cache', 'muninn-lot6c');
const trip = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work/trip6c');
mkdirSync(base, { recursive: true });
mkdirSync(outDir, { recursive: true });

const report = [];
const failures = [];
const note = (line) => {
  console.log(line);
  report.push(line);
};
const check = (ok, what) => {
  note(`${ok ? 'PASS' : 'FAIL'} ${what}`);
  if (!ok) {
    failures.push(what);
  }
};

/** A GPX of the trip: the photos' own places and times joined by a gently winding road, 25 points between each pair. */
function writeGpx(file) {
  const stops = [
    ['2026-08-10T10:00:00Z', 43.5322, -5.6611], ['2026-08-10T11:00:00Z', 43.5322, -5.6611], ['2026-08-10T12:00:00Z', 43.541, -5.67],
    ['2026-08-11T13:00:00Z', 43.3603, -5.8448], ['2026-08-11T14:00:00Z', 43.3603, -5.8448], ['2026-08-12T15:00:00Z', 42.5987, -5.5671],
    ['2026-08-12T16:00:00Z', 42.5987, -5.5671], ['2026-08-13T17:00:00Z', 40.4168, -3.7038], ['2026-08-14T12:30:00Z', 40.4168, -3.7038],
    ['2026-08-14T18:00:00Z', 40.453, -3.6883], ['2026-08-15T19:00:00Z', 39.4699, -0.3763], ['2026-08-17T13:00:00Z', 41.3874, 2.1686],
    ['2026-08-17T14:00:00Z', 41.3874, 2.1686], ['2026-08-18T16:00:00Z', 41.4036, 2.1744], ['2026-08-18T17:00:00Z', 41.3851, 2.1734],
  ];
  const pts = [];
  for (let i = 0; i + 1 < stops.length; i++) {
    const [t0, la0, lo0] = stops[i];
    const [t1, la1, lo1] = stops[i + 1];
    const ms0 = Date.parse(t0);
    const ms1 = Date.parse(t1);
    const n = Math.hypot(la1 - la0, lo1 - lo0) < 0.05 ? 3 : 25;
    for (let k = 0; k < n; k++) {
      const u = k / n;
      const wiggle = Math.sin(u * Math.PI * 3) * 0.12 * Math.hypot(la1 - la0, lo1 - lo0) * Math.sin(u * Math.PI);
      pts.push([la0 + (la1 - la0) * u + wiggle, lo0 + (lo1 - lo0) * u - wiggle * 0.6, new Date(ms0 + (ms1 - ms0) * u).toISOString()]);
    }
  }
  const last = stops[stops.length - 1];
  pts.push([last[1], last[2], last[0]]);
  const body = pts.map(([la, lo, t]) => `      <trkpt lat="${la.toFixed(5)}" lon="${lo.toFixed(5)}"><time>${t}</time></trkpt>`).join('\n');
  writeFileSync(file, `<?xml version="1.0" encoding="UTF-8"?>\n<gpx version="1.1" creator="muninn-review" xmlns="http://www.topografix.com/GPX/1/1">\n  <trk><name>Gijón a Barcelona</name><trkseg>\n${body}\n  </trkseg></trk>\n</gpx>\n`);
  return pts.length;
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
  page.on('pageerror', (e) => {
    note(`[ui:pageerror] ${e.message}`);
    failures.push(`page error: ${e.message}`);
  });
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
  const stub = async (folder, songList, saveAs, gpx) => {
    await app.evaluate(({ dialog }, [dir, list, save, gpxFile]) => {
      dialog.showOpenDialog = async (_w, options) => {
        if (options.properties?.includes('openDirectory')) {
          return { canceled: false, filePaths: [dir] };
        }
        if (options.title?.includes('recorrido')) {
          return { canceled: false, filePaths: [gpxFile] };
        }
        return { canceled: false, filePaths: list };
      };
      dialog.showSaveDialog = async () => ({ canceled: false, filePath: save });
    }, [folder, songList, saveAs, gpx]);
  };
  return { app, page, size, shot, theme, shots4, settle, stub };
}

const readProject = () => {
  const dir = path.join(base, 'projects');
  const f = readdirSync(dir).filter((x) => x.endsWith('.json')).sort((x, y) => statSync(path.join(dir, y)).mtimeMs - statSync(path.join(dir, x)).mtimeMs)[0];
  return JSON.parse(readFileSync(path.join(dir, f), 'utf8'));
};
const projectFile = () => {
  const dir = path.join(base, 'projects');
  const f = readdirSync(dir).filter((x) => x.endsWith('.json')).sort((x, y) => statSync(path.join(dir, y)).mtimeMs - statSync(path.join(dir, x)).mtimeMs)[0];
  return path.join(dir, f);
};
const frameAt = (mp4, seconds, name) => {
  spawnSync('ffmpeg', ['-v', 'error', '-y', '-ss', String(seconds), '-i', mp4, '-frames:v', '1', path.join(outDir, `${name}.png`)]);
  note(`frame ${name} at ${seconds.toFixed(1)} s`);
};
const seek = async (page, t) => {
  await page.evaluate((x) => window.__muninn.seek(x), t);
  await page.waitForTimeout(900);
};
const planOf = async (page) => {
  const opened = await page.evaluate(async (f) => window.muninn.call('project.open', { path: f }, 9101), projectFile());
  const fps = opened.plan.fps.num / opened.plan.fps.den;
  return { plan: opened.plan, fps, t: (frames) => frames / fps };
};

const gpxFile = path.join(base, 'trip.gpx');
const gpxPoints = writeGpx(gpxFile);
note(`gpx written: ${gpxPoints} points`);
const mp4 = path.join(base, 'lot6c-film.mp4');

const s = await launch({ MUNINN_FIRST_RUN: '1' });
const { page } = s;
const themeTile = (name) => page.getByRole('radiogroup', { name: 'Estilo de la película' }).getByRole('radio', { name, exact: true });
await s.stub(trip, [songs[0]], mp4, gpxFile);
await s.size(1280, 720);
await page.getByRole('button', { name: 'Empezar' }).click();

// ===== themes: from the start screen =====
await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
await page.getByText('Arrastra tus canciones aquí').click();
await page.waitForTimeout(2500);
await page.getByRole('radiogroup', { name: 'Estilo de la película' }).waitFor();
await s.shots4('01-start-themes');
const tiles = await page.getByRole('radiogroup', { name: 'Estilo de la película' }).getByRole('radio').allInnerTexts();
note(`start theme tiles: ${tiles.join(' | ')}`);
check(tiles.length === 9, 'the start screen offers Automático and eight themes');
await themeTile('Viaje').click();
await page.waitForTimeout(500);
await s.shot('02-start-viaje-selected-1280x720');
const t0 = Date.now();
await page.getByRole('button', { name: /Crear película/ }).click();
await page.getByLabel('Vista previa de la película').waitFor({ timeout: 900000 });
await page.waitForTimeout(1500);
await s.settle('initial');
note(`project created in ${((Date.now() - t0) / 1000).toFixed(1)} s`);

{
  const p = readProject();
  const film = p.films[0];
  check(film.theme === 'viaje', 'the new project carries the theme chosen on the start screen');
  check(film.look?.preset === 'vivido', 'the theme sets the colour filter');
  check(film.autoText.captionTemplate === 'lower-third-classic' && film.autoText.chapterCaptions === true, 'the theme sets the chapter captions');
  check(film.autoText.credits.enabled === true, 'the theme turns the credits on');
  check(p.style === 'travel', 'the theme sets the base style');
  check(film.tracks.visual.some((c) => c.kind === 'map'), 'a travel theme adds the map for a trip with far-apart places');
  check(film.intro?.style === 'classic', 'the intro takes the theme look');
  const intro = film.intro;
  note(`intro text: ${JSON.stringify(intro?.place)} / ${JSON.stringify(intro?.date)}`);
  check(/^De .+ a .+$/.test(intro?.place ?? ''), 'the intro of a trip says "De A a B"');
  note(`chapters: ${film.chapters.map((c) => c.title).join(' | ')}`);
  check(film.chapters.every((c) => !/lugar \d/.test(c.title)), 'no chapter says "(lugar N)"');
  const pano = film.tracks.visual.find((c) => c.source.endsWith('trip_pano.jpg'));
  check(!!pano && pano.fit === 'cover' && pano.kenBurns && pano.kenBurns.from.w === 1 && pano.kenBurns.from.x !== pano.kenBurns.to.x, 'the panorama photo is filled and panned by the director');
  check(pano?.panorama === 'pan', 'the panorama is marked as such');
}
await s.shots4('03-editor-viaje');

if (want('themes')) {
  await page.getByRole('button', { name: /Ajustes/ }).click();
  await page.waitForTimeout(700);
  await s.shots4('04-settings-themes');
  for (const [name, id, look] of [['Boda', 'boda', 'suave'], ['Aventura', 'aventura', 'dramatico'], ['Retro', 'retro', 'retro']]) {
    await themeTile(name).click();
    await s.settle(`theme ${name}`);
    await page.waitForTimeout(800);
    const film = readProject().films[0];
    check(film.theme === id && film.look?.preset === look, `applying ${name} sets theme ${id} and filter ${look}`);
    await seek(page, 9);
    await s.shot(`05-theme-${id}-1280x720`);
  }
  await themeTile('Automático').click();
  await s.settle('theme off');
  check(readProject().films[0].theme == null && !readProject().films[0].look?.preset, 'Automático takes the theme off');
  await themeTile('Viaje').click();
  await s.settle('theme viaje again');
  await page.keyboard.press('Escape');
}

// ===== vehicles =====
if (want('vehicles')) {
  const mapCard = page.locator('[aria-label*="mapa del viaje"]').first();
  await mapCard.click();
  await page.waitForTimeout(1500);
  await s.shots4('10-map-editor-picker');
  const { plan, t } = await planOf(page);
  const mapClip = plan.clips.find((c) => c.kind === 'map');
  const at = (u) => t(mapClip.startFrame) + t(mapClip.frames) * u;
  await page.getByRole('radio', { name: 'Furgoneta', exact: true }).click();
  await s.settle('van');
  await page.getByRole('radio', { name: 'Azul', exact: true }).click();
  await s.settle('blue');
  await seek(page, at(0.3));
  await s.shot('11-map-van-blue-1280x720');
  // a different vehicle on the first leg
  await page.getByRole('button', { name: /Vehículo del tramo 1/ }).click();
  await page.waitForTimeout(500);
  await s.shot('12-leg-picker-1280x720');
  await page.getByRole('dialog').getByRole('radio', { name: 'Avión', exact: true }).click();
  await s.settle('leg 1 plane');
  await seek(page, at(0.22));
  await s.shot('13-map-leg-plane-1280x720');
  await seek(page, at(0.6));
  await s.shot('14-map-leg-van-1280x720');
  const spec = readProject().films[0].tracks.visual.find((c) => c.kind === 'map').map;
  check(spec.transport === 'van' && spec.color === '#2b6fd6' && spec.vehicles?.[0] === 'plane', 'vehicle, colour and per-leg vehicle are saved');
  // every vehicle once, at a legible moment, to see the icons in the film
  for (const id of ['Moto', 'Bicicleta', 'Autocaravana', 'Tren', 'A pie', 'Crucero', 'Helicóptero', 'Antiguo', '4x4', 'Autobús', 'Velero']) {
    await page.getByRole('radiogroup', { name: 'Vehículo' }).first().getByRole('radio', { name: id, exact: true }).click();
    await page.waitForTimeout(500);
    await seek(page, at(0.5));
    await s.shot(`15-vehicle-${id.replace(/\W/g, '')}-1280x720`);
  }
  await page.getByRole('radio', { name: 'Coche', exact: true }).click();
  await s.settle('car');
  await page.getByRole('radio', { name: 'Color del estilo del mapa' }).click();
  await s.settle('auto colour');
  await page.keyboard.press('Escape');
}

// ===== GPX and mini-map =====
if (want('gpx')) {
  const mapCard = page.locator('[aria-label*="mapa del viaje"]').first();
  await mapCard.click();
  await page.waitForTimeout(1200);
  await s.shot('20-map-before-gpx-1280x720');
  await page.getByRole('button', { name: 'Cargar un GPX…' }).click();
  await page.getByText(/Recorrido cargado/).first().waitFor({ timeout: 120000 });
  await s.settle('gpx loaded');
  await page.waitForTimeout(1500);
  const film = readProject().films[0];
  check((film.map.track?.length ?? 0) > 20 && film.map.track.length <= 400, `the GPX is stored simplified (${film.map.track?.length} of ${gpxPoints} points)`);
  const placed = film.tracks.visual.filter((c) => /trip_(03|12)\.jpg$/.test(c.source));
  check(placed.length === 2 && placed.every((c) => c.place?.lat != null), 'photos without GPS are placed on the track by time');
  note(`placed: ${placed.map((c) => `${c.id} ${c.place?.name} ${c.place?.lat?.toFixed(3)},${c.place?.lon?.toFixed(3)}`).join(' | ')}`);
  await s.shots4('21-map-gpx-editor');
  const { plan, t } = await planOf(page);
  const mapClip = plan.clips.find((c) => c.kind === 'map');
  const at = (u) => t(mapClip.startFrame) + t(mapClip.frames) * u;
  check((mapClip.map.track?.length ?? 0) > 20, 'the plan carries the track to the renderer');
  for (const u of [0.25, 0.5, 0.75, 0.95]) {
    await seek(page, at(u));
    await s.shot(`22-map-gpx-${Math.round(u * 100)}-1280x720`);
  }

  // mini-map on a photo
  const photos = film.tracks.visual.filter((c) => c.kind === 'photo' && /trip_(07|10)\.jpg$/.test(c.source));
  const index = film.tracks.visual.findIndex((c) => c.id === photos[0].id);
  await page.getByRole('button', { name: new RegExp(`^Escena ${index + 1},`) }).click();
  await page.waitForTimeout(1000);
  await page.getByRole('switch', { name: 'Mini-mapa del recorrido' }).click();
  await s.settle('mini-map on');
  await page.waitForTimeout(800);
  const planned = await planOf(page);
  const withMini = planned.plan.clips.find((c) => c.id === photos[0].id);
  check(!!withMini.miniMap && withMini.miniMap.track.length > 20 && withMini.miniMap.corner === 'br', 'the plan gives the clip its mini-map');
  note(`mini-map position: ${JSON.stringify(withMini.miniMap?.from)}`);
  await seek(page, planned.t(withMini.startFrame) + 2.2);
  await s.shot('23-minimap-br-1280x720');
  await s.shots4('24-minimap-inspector');
  await page.getByRole('radio', { name: 'Arriba a la izquierda' }).click();
  await s.settle('mini-map tl');
  await seek(page, planned.t(withMini.startFrame) + 2.2);
  await s.shot('25-minimap-tl-1280x720');
  await page.getByRole('button', { name: 'Ponerlo en todas las escenas' }).click();
  await s.settle('mini-map all');
  const all = readProject().films[0].tracks.visual.filter((c) => c.kind !== 'map');
  check(all.every((c) => c.miniMap?.corner === 'tl'), 'the mini-map can go on every scene');
  const second = planned.plan.clips.find((c) => c.id === photos[1].id);
  await seek(page, planned.t(second.startFrame) + 2.2);
  await s.shot('26-minimap-other-photo-1280x720');
  await page.keyboard.press('Escape');
}

// ===== panorama =====
if (want('pano')) {
  const film = readProject().films[0];
  const index = film.tracks.visual.findIndex((c) => c.source.endsWith('trip_pano.jpg'));
  await page.getByRole('button', { name: new RegExp(`^Escena ${index + 1},`) }).click();
  await page.waitForTimeout(1200);
  await s.shots4('30-panorama-inspector');
  const { plan, t } = await planOf(page);
  const pano = plan.clips.find((c) => c.id === film.tracks.visual[index].id);
  for (const u of [0.1, 0.5, 0.9]) {
    await seek(page, t(pano.startFrame) + t(pano.frames) * u);
    await s.shot(`31-panorama-pan-${Math.round(u * 100)}-1280x720`);
  }
  await page.getByRole('radio', { name: 'Entera', exact: true }).click();
  await s.settle('pano whole');
  await seek(page, t(pano.startFrame) + t(pano.frames) * 0.5);
  await s.shot('32-panorama-whole-1280x720');
  check(readProject().films[0].tracks.visual[index].fit === 'contain-blur', '"Entera" shows the panorama whole');
  await page.getByRole('radio', { name: 'Recorrerla', exact: true }).click();
  await s.settle('pano pan again');
  check(readProject().films[0].tracks.visual[index].fit === 'cover', '"Recorrerla" pans it again');
  await page.getByRole('radio', { name: 'De derecha a izquierda', exact: true }).click();
  await s.settle('pano reverse');
  const kb = readProject().films[0].tracks.visual[index].kenBurns;
  check(kb.from.x > kb.to.x, 'the pan can go from right to left');
  await page.keyboard.press('Escape');
}

// ===== export: the real MP4, frame by frame =====
if (want('export')) {
  const { plan, t } = await planOf(page);
  const clips = readProject().films[0].tracks.visual;
  await page.getByRole('button', { name: 'Exportar' }).click();
  await page.waitForTimeout(600);
  await page.getByRole('radio', { name: /Alta calidad/ }).click();
  const t1 = Date.now();
  await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
  await page.getByText('Tu película está lista').waitFor({ timeout: 1200000 });
  note(`export took ${((Date.now() - t1) / 1000).toFixed(1)} s`);
  const probe = spawnSync('ffprobe', ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=codec_name,width,height:format=duration,size', '-of', 'default=nw=1', mp4], { encoding: 'utf8' });
  note(`ffprobe: ${probe.stdout.replace(/\n/g, ' ')}`);
  check(/codec_name=h264/.test(probe.stdout) && /width=1920/.test(probe.stdout), 'the export is a 1080p H.264 MP4');
  await page.getByRole('button', { name: 'Cerrar' }).first().click();
  const mapClip = plan.clips.find((c) => c.kind === 'map');
  if (mapClip) {
    for (const u of [0.2, 0.45, 0.7, 0.95]) {
      frameAt(mp4, t(mapClip.startFrame) + t(mapClip.frames) * u, `40-export-map-${Math.round(u * 100)}`);
    }
  }
  const introClip = plan.clips.find((c) => c.intro);
  if (introClip) {
    frameAt(mp4, t(introClip.startFrame) + 2.6, '41-export-intro');
  }
  for (const [label, re] of [['pano', /trip_pano/], ['minimap', /trip_07\.jpg/]]) {
    const c = clips.find((x) => re.test(x.source));
    const pc = plan.clips.find((x) => x.id === c?.id);
    if (pc) {
      for (const u of [0.15, 0.85]) {
        frameAt(mp4, t(pc.startFrame) + t(pc.frames) * u, `42-export-${label}-${Math.round(u * 100)}`);
      }
    }
  }
}

writeFileSync(path.join(outDir, 'REPORT.txt'), report.join('\n') + '\n');
await s.app.close();
note(failures.length === 0 ? 'ALL CHECKS PASSED' : `FAILED: ${failures.length}\n- ${failures.join('\n- ')}`);
process.exit(failures.length === 0 ? 0 : 1);
