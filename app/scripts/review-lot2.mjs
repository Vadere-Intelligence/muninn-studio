// Lot 2 review: drives the real app (Playwright + Electron, dev build) over ~/projects/photostory-media and its 4 songs.
// Text and travel map: template picker, direct editing in the preview, chapter captions, credits, the map scene and its editor, exports.
// Screenshots: out/review/lot2/.
// Usage: node app/scripts/review-lot1.mjs [--only a,b] [--out out/review/lot2] [--keep-project path]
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
const outDir = path.resolve(repo, opt('out', 'out/review/lot2'));
const only = opt('only', '')?.split(',').filter(Boolean) ?? [];
const want = (name) => only.length === 0 || only.includes(name);
const media = path.join(os.homedir(), 'projects/photostory-media');
const songs = readdirSync(path.join(media, 'music')).filter((f) => f.endsWith('.mp3')).sort().map((f) => path.join(media, 'music', f));
const base = path.join(os.homedir(), '.cache', 'muninn-lot2');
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


const trip = path.join(process.env.MUNINN_TOOLS || path.join(os.homedir(), 'projects', 'photostory-tools'), 'work/trip');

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

// ================= A. text on the media set =================
if (want('text')) {
  const s = await launch({ MUNINN_FIRST_RUN: '1' });
  const { page } = s;
  await createProject(s, media, songs, path.join(base, 'unused.mp4'));
  await seek(page, 12);
  await page.getByRole('button', { name: 'Texto', exact: true }).click();
  await page.waitForTimeout(900);
  await s.shots4('01-text-picker');

  // pick "Tercio clásico", write in the preview
  await page.getByRole('button', { name: 'Estilo Tercio clásico' }).click();
  await page.waitForTimeout(1200);
  await s.settle('text added');
  await seek(page, await page.evaluate(() => window.__muninn.time() + 1.0));
  await s.shots4('02-text-added');
  const box = page.getByRole('button', { name: /^Texto: / }).first();
  await box.dblclick();
  await page.waitForTimeout(400);
  const area = page.getByRole('textbox', { name: 'Escribe el texto' });
  await area.fill('Gijón\nVerano de 2026');
  await s.shot('03-text-editing-in-preview-1280x720');
  await page.keyboard.press('Enter');
  await s.settle('text edited');
  // drag it to the top left and stretch it
  const b = await page.getByRole('button', { name: /^Texto: / }).first().boundingBox();
  await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2);
  await page.mouse.down();
  await page.mouse.move(b.x + b.width / 2 - 20, b.y - 160, { steps: 10 });
  await s.shot('04-text-dragging-1280x720');
  await page.mouse.up();
  await s.settle('text moved');
  await s.shots4('05-text-moved');
  const handle = page.getByRole('slider', { name: 'Cambiar el tamaño del texto' });
  const hb = await handle.boundingBox();
  await page.mouse.move(hb.x + 8, hb.y + 8);
  await page.mouse.down();
  await page.mouse.move(hb.x + 40, hb.y + 36, { steps: 8 });
  await page.mouse.up();
  await s.settle('text resized');
  await s.shot('06-text-resized-1280x720');

  // more options + a different template + the lane
  await page.getByText('Más opciones').click();
  await page.waitForTimeout(500);
  await s.shot('07-text-more-options-1280x720');
  await page.getByRole('button', { name: 'Cambiar el estilo' }).click();
  await page.waitForTimeout(800);
  await page.getByRole('button', { name: 'Estilo Gran título' }).click();
  await s.settle('restyled');
  await seek(page, await page.evaluate(() => window.__muninn.time() + 0.5));
  await s.shot('08-text-restyled-1280x720');

  // chapter captions + credits from the film settings
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: /Ajustes/ }).click();
  await page.waitForTimeout(500);
  await page.getByRole('switch', { name: 'Lugar y fecha en cada capítulo' }).click();
  await s.settle('captions on');
  await page.getByRole('switch', { name: 'Créditos al final' }).click();
  await s.settle('credits on');
  await page.getByLabel('Tus líneas de los créditos').fill('Gracias a todos\nFotos: la familia');
  await page.getByLabel('Tus líneas de los créditos').blur();
  await s.settle('credit lines');
  await page.locator('aside').evaluate((el) => (el.querySelector('div.overflow-y-auto').scrollTop = 600));
  await page.waitForTimeout(400);
  await s.shots4('09-settings-text');
  const project = JSON.parse(await (await import('node:fs/promises')).readFile(path.join(base, 'projects', readdirSync(path.join(base, 'projects')).filter((f) => f.endsWith('.json')).sort((x, y) => statSync(path.join(base, 'projects', y)).mtimeMs - statSync(path.join(base, 'projects', x)).mtimeMs)[0]), 'utf8'));
  const items = project.films[0].textItems ?? [];
  note(`text items: ${items.map((t) => `${t.id}[${t.auto ?? 'mine'}] ${JSON.stringify(t.text)}`).join(' | ')}`);
  const dur = await page.evaluate(() => window.__muninn.duration());
  await page.keyboard.press('Escape');
  const first = items.find((t) => t.auto === 'chapter-caption');
  if (first) {
    await seek(page, 40);
  }
  await seek(page, dur - 4);
  await s.shots4('10-credits');
  await seek(page, 30);
  await s.shot('11-lane-1280x720');
  await s.app.close();
}

// ================= B. map on the trip set =================
const readProject = async () => {
  const dir = path.join(base, 'projects');
  const f = readdirSync(dir).filter((x) => x.endsWith('.json')).sort((x, y) => statSync(path.join(dir, y)).mtimeMs - statSync(path.join(dir, x)).mtimeMs)[0];
  return path.join(dir, f);
};
const frameAt = (mp4, seconds, name) => {
  spawnSync('ffmpeg', ['-v', 'error', '-y', '-ss', String(seconds), '-i', mp4, '-frames:v', '1', path.join(outDir, `${name}.png`)]);
  note(`frame ${name} at ${seconds.toFixed(1)} s`);
};

if (want('map')) {
  const s = await launch({ MUNINN_FIRST_RUN: '1' });
  const { page } = s;
  const mp4 = (name) => path.join(base, `${name}.mp4`);
  await createProject(s, trip, [songs[0]], mp4('unused'));
  await page.getByText(/Un mapa del viaje/).waitFor({ timeout: 60000 });
  await s.shots4('20-map-offer');
  await page.getByRole('button', { name: 'Añadir el mapa' }).click();
  await s.settle('map added');
  await page.waitForTimeout(1500);
  await s.shots4('21-map-added');
  const mapCard = page.locator('[aria-label*="mapa del viaje"]').first();
  await mapCard.click();
  await page.waitForTimeout(1500);
  await s.shots4('22-map-editor');
  for (const [i, t] of [[0, 4.4], [1, 5.6], [2, 7.6], [3, 9.4], [4, 11.4]]) {
    await seek(page, t);
    await s.shot(`23-map-moment-${i}-1280x720`);
  }
  for (const [label, key] of [['Oscuro', 'dark'], ['Papel antiguo', 'vintage']]) {
    await page.getByRole('radio', { name: label }).click();
    await s.settle(`map ${label}`);
    await page.waitForTimeout(800);
    await seek(page, 8);
    await s.shot(`24-map-${key}-1280x720`);
  }
  await page.getByRole('radio', { name: 'Clásico' }).click();
  await s.settle('classic');
  await page.getByRole('radio', { name: 'Avión', exact: true }).click();
  await s.settle('plane');
  await seek(page, 8.5);
  await s.shot('25-map-plane-1280x720');
  await page.getByRole('radio', { name: 'Coche', exact: true }).click();
  await s.settle('car');

  // a title from a template, captions and credits
  await seek(page, 16);
  await page.getByRole('button', { name: 'Texto', exact: true }).click();
  await page.waitForTimeout(600);
  await page.getByRole('button', { name: 'Estilo Destino' }).click();
  await s.settle('title added');
  const box = page.getByRole('button', { name: /^Texto: / }).first();
  await box.dblclick();
  await page.getByRole('textbox', { name: 'Escribe el texto' }).fill('Asturias\nAgosto de 2026');
  await page.keyboard.press('Enter');
  await s.settle('title text');
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: /Ajustes/ }).click();
  await page.getByRole('switch', { name: 'Lugar y fecha en cada capítulo' }).click();
  await s.settle('captions');
  await page.getByRole('switch', { name: 'Créditos al final' }).click();
  await s.settle('credits');
  await page.locator('aside').evaluate((el) => (el.querySelector('div.overflow-y-auto').scrollTop = 700));
  await s.shots4('26-settings-captions-credits');
  await page.keyboard.press('Escape');

  // read the plan to know where things are
  const file = await readProject();
  const opened = await page.evaluate(async (f) => window.muninn.call('project.open', { path: f }, 9101), file);
  const plan = opened.plan;
  const fps = plan.fps.num / plan.fps.den;
  const t = (frames) => frames / fps;
  const texts = plan.texts.map((x) => ({ id: x.id, at: t(x.startFrame), len: t(x.frames), text: x.item.text.replace(/\n/g, ' | ') }));
  note(`plan texts: ${JSON.stringify(texts)}`);
  const mapClip = plan.clips.find((c) => c.kind === 'map');
  note(`map clip at ${t(mapClip.startFrame).toFixed(1)} s for ${t(mapClip.frames).toFixed(1)} s; film ${plan.duration.toFixed(1)} s`);

  // export 1080p, then vertical, with the online tiles opt-in on the second one
  const run = async (profile, name) => {
    await page.getByRole('button', { name: 'Exportar' }).click();
    await page.waitForTimeout(600);
    await page.getByRole('radio', { name: new RegExp(profile) }).click();
    await s.stub(trip, [songs[0]], mp4(name));
    const t0 = Date.now();
    await page.getByRole('button', { name: 'Elegir dónde guardar' }).click();
    await page.getByText('Tu película está lista').waitFor({ timeout: 1200000 });
    note(`export "${profile}" took ${((Date.now() - t0) / 1000).toFixed(1)} s`);
    const probe = spawnSync('ffprobe', ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=codec_name,width,height:format=duration,size', '-of', 'default=nw=1', mp4(name)], { encoding: 'utf8' });
    note(`  ffprobe ${name}: ${probe.stdout.replace(/\n/g, ' ')}`);
    await page.getByRole('button', { name: 'Cerrar' }).first().click();
  };
  await run('Alta calidad', 'lot2-hd');
  for (const x of texts.filter((q) => q.id !== 'credits')) {
    frameAt(mp4('lot2-hd'), x.at + Math.min(2.2, x.len / 2), `30-hd-text-${x.id}`);
  }
  frameAt(mp4('lot2-hd'), t(mapClip.startFrame) + t(mapClip.frames) * 0.35, '31-hd-map-35');
  frameAt(mp4('lot2-hd'), t(mapClip.startFrame) + t(mapClip.frames) * 0.62, '32-hd-map-62');
  frameAt(mp4('lot2-hd'), t(mapClip.startFrame) + t(mapClip.frames) * 0.95, '33-hd-map-95');
  const credits = texts.find((q) => q.id === 'credits');
  if (credits) {
    frameAt(mp4('lot2-hd'), credits.at + 2.5, '34-hd-credits');
  }

  await page.getByRole('button', { name: /Ajustes/ }).click();
  await page.getByRole('switch', { name: 'Mapa detallado con internet' }).click();
  await s.settle('online tiles on');
  await page.keyboard.press('Escape');
  await seek(page, t(mapClip.startFrame) + 8);
  await page.waitForTimeout(6000);
  await s.shot('35-map-online-preview-1280x720');
  await run('Para el móvil', 'lot2-vertical');
  for (const x of texts.filter((q) => q.id !== 'credits').slice(0, 2)) {
    frameAt(mp4('lot2-vertical'), x.at + Math.min(2.2, x.len / 2), `36-vertical-text-${x.id}`);
  }
  frameAt(mp4('lot2-vertical'), t(mapClip.startFrame) + t(mapClip.frames) * 0.6, '37-vertical-map-online');
  frameAt(mp4('lot2-vertical'), t(mapClip.startFrame) + t(mapClip.frames) * 0.95, '38-vertical-map-end');
  if (credits) {
    frameAt(mp4('lot2-vertical'), credits.at + 2.5, '39-vertical-credits');
  }
  await s.app.close();
}

writeFileSync(path.join(outDir, 'REPORT.txt'), report.join('\n') + '\n');
console.log('\nDONE');
