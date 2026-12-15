// What a person waits for outside the editor: the start, the library, making, opening, saving and leaving a film, its file, the missing photos,
// the exports, the queue, the burner and the extras. Works with this build and with older ones (MUNINN_PERF_APP), so nothing here waits for an
// element that only the new build has.
// Usage: node app/scripts/perf-project.mjs --open project.json [--library folder] [--out dir] [--tag after] [--only library,open] [--profile]
// What this machine cannot do (a burner, a long export, a slow disk) is answered by a stand-in in the main process: those phases are named «fake:…».
import { existsSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { answerOpenDialog, app, finish, openProject, opt, page, phase as timed, project, saved, shot, stat } from './perf-lib.mjs';

const only = opt('only', '').split(',').filter(Boolean);
const wants = (part) => only.length === 0 || only.includes(part);
const libraryFolder = path.resolve(opt('library', path.join(process.env.MUNINN_PERF_HOME ?? '.', 'library-4000')));
const button = (name, root = page) => root.getByRole('button', { name }).first();
const grid = page.getByTestId('library-grid');
const twoFrames = () => page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));

// ---- the measures ----
const cdp = await page.context().newCDPSession(page);
await cdp.send('Performance.enable');
/** Milliseconds the page has spent running scripts, and working out styles and layout, since it loaded. */
const spent = async () => {
  const { metrics } = await cdp.send('Performance.getMetrics');
  const of = (name) => (metrics.find((m) => m.name === name)?.value ?? 0) * 1000;
  return { script: of('ScriptDuration'), style: of('RecalcStyleDuration') + of('LayoutDuration') };
};
/** One phase with what it cost the page; one that cannot be done here (or in an older build) is said and the rest goes on. */
const phase = async (name, run) => {
  try {
    await timed(name, async () => {
      const before = await spent();
      const extra = (await run()) ?? {};
      const after = await spent();
      return { ...extra, scriptMs: Math.round(after.script - before.script), styleMs: Math.round(after.style - before.style) };
    });
  } catch (e) {
    console.log(`FAILED ${name}: ${String(e.message).split('\n').slice(0, 4).join(' | ')}`);
    await shot(`failed-${name.replaceAll(':', '-')}`).catch(() => undefined);
  }
};
// Playwright waits for a button to be still before it presses it: times count from the moment the page got the press, not from the order
await page.evaluate(() => {
  for (const type of ['pointerup', 'keydown']) {
    window.addEventListener(type, () => { window.__input ??= performance.now(); }, true);
  }
});
const forgetInput = () => page.evaluate(() => { window.__input = undefined; });
/** Milliseconds since the press (null when there was none). */
const sinceInput = () => page.evaluate(() => (window.__input === undefined ? null : Math.round(performance.now() - window.__input)));

// ---- stand-ins of the main process ----
await app.evaluate(({ ipcMain, webContents }) => {
  // every call of the page goes through here: counted, and slowed down or answered when a phase asks for it
  const real = ipcMain._invokeHandlers.get('rpc:call');
  globalThis.__rpc = { slow: {}, fake: {}, calls: {}, cancelled: new Set() };
  ipcMain.on('rpc:cancel', (_e, id) => globalThis.__rpc.cancelled.add(id));
  ipcMain._invokeHandlers.set('rpc:call', async (event, method, params, id) => {
    const r = globalThis.__rpc;
    r.calls[method] = (r.calls[method] ?? 0) + 1;
    const fake = r.fake[method];
    if (fake) {
      const t0 = Date.now();
      let n = 0;
      while (Date.now() - t0 < fake.ms) {
        await new Promise((done) => setTimeout(done, fake.every ?? 100));
        if (r.cancelled.has(id)) {
          await new Promise((done) => setTimeout(done, fake.cancelMs ?? 0));
          throw new Error('\u0001muninn-rpc-error:' + JSON.stringify({ message: 'cancelled', code: -32800 }));
        }
        if (fake.progress) {
          webContents.getAllWebContents()[0].send('rpc:event', { method: 'progress', params: { requestId: id, ...fake.progress, done: Math.round((++n * (fake.every ?? 100) * fake.progress.total) / fake.ms) } });
        }
      }
      return fake.reply;
    }
    if (r.slow[method]) {
      await new Promise((done) => setTimeout(done, r.slow[method]));
    }
    const reply = await real(event, method, params, id);
    return method === 'system.check' && r.passCheck ? { ...reply, ok: true, items: reply.items.map((i) => (i.required ? { ...i, ok: true } : i)) } : reply;
  });
});
const slow = (method, ms) => app.evaluate((_e, [m, t]) => { globalThis.__rpc.slow[m] = t; }, [method, ms]);
const fake = (method, answer) => app.evaluate((_e, [m, a]) => { if (a) { globalThis.__rpc.fake[m] = a; } else { delete globalThis.__rpc.fake[m]; } }, [method, answer]);
const calls = async () => app.evaluate(() => { const c = globalThis.__rpc.calls; globalThis.__rpc.calls = {}; return c; });

// ---- what the person sees while waiting ----
/** Watches the page from now on: when the first sign of work shows up, and of which kind. */
const watchSigns = () =>
  page.evaluate(() => {
    const kinds = { modal: '[data-testid="working-overlay"]', skeleton: '[data-testid="skeleton"], .breathe', spinner: '.animate-spin', bar: '[role="progressbar"]', busy: '[aria-busy="true"]', toast: '[data-sonner-toast]' };
    const count = (sel) => document.querySelectorAll(sel).length;
    const before = Object.fromEntries(Object.entries(kinds).map(([k, sel]) => [k, count(sel)]));
    window.__input = undefined;
    const seen = {};
    const t0 = performance.now();
    const look = () => {
      for (const [k, sel] of Object.entries(kinds)) {
        if (!(k in seen) && count(sel) > before[k]) {
          seen[k] = Math.round(performance.now() - (window.__input ?? t0));
        }
      }
      window.__signs = { seen, stop: false };
    };
    const observer = new MutationObserver(look);
    observer.observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'aria-busy', 'data-testid'] });
    window.__signs = { seen };
    window.__stopSigns = () => {
      observer.disconnect();
      return seen;
    };
  });
const signs = async () => page.evaluate(() => window.__stopSigns?.() ?? {});
/** One interaction: how long until `there` is on screen and what said that it was working. */
const act = async (name, run, there) =>
  phase(name, async () => {
    await watchSigns();
    const t = performance.now();
    await run();
    await there.waitFor();
    const ms = (await sinceInput()) ?? Math.round(performance.now() - t);
    return { ms, signs: await signs() };
  });

const goStart = async () => {
  await button('Crear película').waitFor();
};

// ---- the start ----
// the check of the first start can take longer than the moment perf-lib gives it
await button('Crear película').or(button('Empezar')).first().waitFor();
if (!(await button('Crear película').isVisible())) {
  const missing = await page.evaluate(async () => (await window.muninn.call('system.check', {}, 899999)).items.filter((i) => i.required && !i.ok).map((i) => i.id));
  if (missing.length > 0) {
    // a machine without every part (a container with no exporter) is let in all the same: nothing here needs them
    console.log('missing here:', missing.join(', '));
    await app.evaluate(() => { globalThis.__rpc.passCheck = true; });
    await button('Comprobar de nuevo').click();
  }
  await button('Empezar').click();
}
await goStart();
await phase('start', async () => {
  // the paints since the window loaded its page: the last big one is the answer of the check (the engine has started by then)
  const paint = await page.evaluate(async () => {
    const big = await new Promise((done) => {
      new PerformanceObserver((list) => done(list.getEntries().map((e) => Math.round(e.startTime)))).observe({ type: 'largest-contentful-paint', buffered: true });
      setTimeout(() => done([]), 1000);
    });
    return { fcp: Math.round(performance.getEntriesByName('first-contentful-paint')[0]?.startTime ?? 0), bigPaints: big };
  });
  const check = await page.evaluate(async () => {
    const times = [];
    for (let i = 0; i < 3; i++) {
      const t = performance.now();
      await window.muninn.call('system.check', {}, 900000 + i);
      times.push(Math.round(performance.now() - t));
    }
    return times;
  });
  return { ...paint, systemCheckMs: check };
});
await shot('start');

// ---- the main process: work that stops it ----
if (wants('main')) {
  await phase('main:classify2000', () => page.evaluate(async (f) => {
    const t = performance.now();
    await window.muninn.classify(Array.from({ length: 2000 }, (_, i) => `${f}/L_${String(i % 4000).padStart(4, '0')}.jpg`));
    return { ms: Math.round(performance.now() - t) };
  }, libraryFolder));
  await phase('main:recording100MB', () => page.evaluate(async () => {
    const bytes = new Uint8Array(100 * 1024 * 1024).buffer;
    const t = performance.now();
    await window.muninn.saveRecording(bytes);
    return { ms: Math.round(performance.now() - t) };
  }));
}

// ---- the library ----
if (wants('library') && existsSync(libraryFolder)) {
  await act('library:openEmpty', () => button('Biblioteca').click(), page.getByTestId('library-empty'));
  await answerOpenDialog(libraryFolder);
  await act('library:addFolder', () => button('Añadir una carpeta').click(), page.getByTestId('library-cell').first());
  // while the library reads the files: what it costs the page
  await phase('library:scanning', async () => {
    await page.waitForTimeout(4000);
    return { calls: await calls() };
  });
  await phase('library:scanEnd', async () => {
    const t = performance.now();
    await page.waitForFunction(async () => {
      const s = await window.muninn.call('library.status', {}, 910000 + Math.floor(Math.random() * 10000));
      return !s.scan.running && s.counts.pending === 0;
    }, null, { polling: 500, timeout: 900000 });
    return { ms: Math.round(performance.now() - t), calls: await calls() };
  });
  await page.waitForTimeout(2500);
  await button('Volver al inicio').click();
  await goStart();
  await page.waitForTimeout(500);
  await act('library:open4000', () => button('Biblioteca').click(), page.getByTestId('library-cell').first());
  const filled = () =>
    page.waitForFunction(() => {
      const g = document.querySelector('[data-testid="library-grid"]');
      const box = g.getBoundingClientRect();
      const cells = [...g.querySelectorAll('[data-testid="library-cell"]')].filter((c) => { const r = c.getBoundingClientRect(); return r.bottom > box.top && r.top < box.bottom; });
      return cells.length > 0 && cells.every((c) => c.querySelector('img')?.complete);
    }, null, { polling: 16, timeout: 120000 });
  await phase('library:fill', async () => {
    const t = performance.now();
    await filled();
    return { ms: Math.round(performance.now() - t) };
  });
  await shot('library');
  /** Scrolls like a wheel and measures each step until the second frame after it. */
  const scroll = async (steps, dy) => {
    const box = await grid.boundingBox();
    await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
    const times = [];
    let blank = 0;
    for (let i = 0; i < steps; i++) {
      const t = performance.now();
      await page.mouse.wheel(0, dy);
      await twoFrames();
      times.push(performance.now() - t);
      blank += await page.evaluate(() => {
        const g = document.querySelector('[data-testid="library-grid"]').getBoundingClientRect();
        return [...document.querySelectorAll('[data-testid="library-cell"]')].filter((c) => { const r = c.getBoundingClientRect(); return r.bottom > g.top && r.top < g.bottom && !c.querySelector('img'); }).length;
      });
    }
    return { step: stat(times), blankCells: blank };
  };
  await phase('library:scrollDown', () => scroll(40, 300));
  await phase('library:scrollFill', async () => {
    const t = performance.now();
    await filled();
    return { ms: Math.round(performance.now() - t) };
  });
  await phase('library:scrollBack', () => scroll(40, -300));
  // the same steps counted inside the page: how many cells React touched
  await phase('library:selectOne', async () => {
    await page.getByTestId('library-cell').nth(3).click();
    await page.getByTestId('library-detail').waitFor();
    await twoFrames();
  });
  // the engine takes its time, as it does with a big library or a busy computer
  await slow('library.rate', 1200);
  await phase('library:star', async () => {
    const star = page.getByTestId('library-detail').getByRole('button', { name: /4 estrellas/ }).first();
    await forgetInput();
    await star.click();
    await page.waitForFunction(() => document.querySelector('[data-testid="library-detail"] [aria-label^="4 estrellas"]')?.getAttribute('aria-pressed') === 'true', null, { polling: 16 });
    return { ms: await sinceInput() };
  });
  await slow('library.rate', 0);
  await page.waitForTimeout(1500);
  await phase('library:selectAll', async () => {
    await grid.focus();
    const t = performance.now();
    await page.keyboard.press('Control+a');
    await page.getByText('4000 seleccionad').first().waitFor({ timeout: 20000 }).catch(() => undefined);
    await twoFrames();
    return { ms: Math.round(performance.now() - t), calls: await calls() };
  });
  await page.waitForTimeout(1500);
  await phase('library:allThenShiftClick', async () => {
    const times = [];
    for (let i = 0; i < 6; i++) {
      const t = performance.now();
      await page.getByTestId('library-cell').nth(4 + i).click({ modifiers: ['Control'] });
      await twoFrames();
      times.push(performance.now() - t);
    }
    return { click: stat(times) };
  });
  await phase('library:arrowsWithAll', async () => {
    await grid.focus();
    await page.keyboard.press('Control+a');
    await twoFrames();
    const t = performance.now();
    await page.keyboard.press('ArrowRight');
    await twoFrames();
    return { ms: Math.round(performance.now() - t) };
  });
  await page.keyboard.press('Escape');
  await page.waitForTimeout(800);
  await calls();
  // a filter: from the press until the list is the new one
  const total = () => page.getByTestId('library-count').textContent();
  const filter = async (name, run, ms = 0) => {
    await slow('library.query', ms);
    await phase(name, async () => {
      const before = await total();
      await watchSigns();
      await run();
      await page.waitForFunction((b) => document.querySelector('[data-testid="library-count"]')?.textContent !== b && !/Buscando/.test(document.querySelector('[data-testid="library-count"]')?.textContent ?? ''), before, { polling: 16 });
      return { ms: await sinceInput(), signs: await signs() };
    });
    await slow('library.query', 0);
    await page.waitForTimeout(600);
  };
  const kinds = page.getByRole('radiogroup', { name: 'Tipo' }).or(page.getByRole('group', { name: 'Tipo' })).first();
  const kind = (name) => kinds.getByText(name, { exact: true }).click();
  await filter('library:filterKind', () => kind('Vídeos'));
  await filter('library:filterKindBack', () => kind('Todo'));
  await filter('library:filterSlow', () => kind('Vídeos'), 1500);
  await filter('library:filterSlowBack', () => kind('Todo'), 1500);
  await filter('library:filterSlowPicture', async () => {
    await kind('Vídeos');
    await page.waitForTimeout(900);
    await shot('library-waiting');
  }, 2500);
  await filter('library:filterSlowPictureBack', () => kind('Todo'));
  await filter('library:search', () => page.getByLabel('Buscar en la biblioteca').pressSequentially('2021', { delay: 60 }));
  await page.getByLabel('Buscar en la biblioteca').fill('');
  await page.waitForTimeout(1200);
  // the photos come from three phones: the notice, and the dialog that lines up the clocks
  await grid.focus();
  await page.keyboard.press('Control+a');
  const notice = page.getByTestId('devices-notice');
  if (await notice.waitFor({ timeout: 8000 }).then(() => true, () => false)) {
    await slow('devices.align', 1500);
    await act('library:devices', () => notice.click(), page.locator('[data-testid="devices-row"], [data-testid="devices-error"]').first());
    await slow('devices.align', 0);
    await shot('devices');
    await page.keyboard.press('Escape');
  }
  // a film out of a selection
  await page.waitForTimeout(500);
  await act('library:newFilm', () => page.getByTestId('library-detail').getByRole('button', { name: /Nueva película/ }).click(), page.getByTestId('start-blank'));
  await page.waitForTimeout(1000);
}

// ---- a new film ----
const photosFolder = project ? path.join(path.dirname(project), 'photos') : null;
if (wants('create') && photosFolder && existsSync(photosFolder)) {
  await answerOpenDialog(photosFolder);
  await act('create:pickFolder', () => page.getByRole('button', { name: /carpeta de fotos/ }).first().click(), page.getByText(/^200 fotos/).first());
  await phase('create:mosaic', async () => {
    const t = performance.now();
    await page.waitForFunction(() => document.querySelectorAll('[aria-label="Carpeta de fotos"] img').length >= 9, null, { polling: 16, timeout: 120000 });
    return { ms: Math.round(performance.now() - t) };
  });
  await shot('folder');
  await act('create:blank', () => page.getByTestId('start-blank').click(), page.getByLabel('Vista previa de la película'));
  await saved();
  await page.waitForTimeout(3000);
  await act('close:home', () => button('Volver al inicio').click(), button('Crear película'));
}

// ---- open, save, leave ----
if (project) {
  await answerOpenDialog(project);
  await act('open', async () => {
    // the first preview compiles its shaders here without a graphics card: minutes, but not for ever
    await Promise.race([openProject(), new Promise((_, no) => setTimeout(() => no(new Error('the project did not open')), 420000))]);
  }, page.getByLabel('Vista previa de la película'));
  await page.waitForTimeout(6000);
  if (wants('save')) {
    await phase('save:ctrlS', async () => {
      const t = performance.now();
      await page.keyboard.press('Control+s');
      await saved();
      return { ms: Math.round(performance.now() - t) };
    });
    // a last save that takes long (a slow disk, objects removed from videos)
    const rename = async (name) => {
      await page.getByRole('button', { name: /Nombre de la película/ }).click();
      await page.keyboard.press('Control+a');
      await page.keyboard.type(name);
      await page.keyboard.press('Enter');
    };
    await slow('project.save', 2500);
    await act('fake:closeSlowSave', async () => {
      await rename('Viaje lento');
      // at once, before the film has been saved by itself
      await page.evaluate(() => {
        window.__input = performance.now();
        document.querySelector('button[aria-label="Volver al inicio"]').click();
      });
      await page.waitForTimeout(1000);
      await shot('close-slow');
    }, button('Crear película'));
    await slow('project.save', 0);
    await page.waitForTimeout(1500);
    await act('reopen', openProject, page.getByLabel('Vista previa de la película'));
    await page.waitForTimeout(3000);
  }
  if (wants('file')) {
    await button('Fichero del proyecto').click();
    await page.getByRole('switch', { name: /Incluir las fotos/ }).click();
    await act('file:mediaSize', () => undefined, page.getByText(/ocupan/).first());
    const copy = path.join(path.dirname(project), `perf-copy-${process.pid}.muninn`);
    await app.evaluate(({ dialog }, f) => {
      dialog.showSaveDialog = async () => ({ canceled: false, filePath: f });
    }, copy);
    await act('file:copyWithPhotos', () => button('Guardar una copia').click(), page.getByText('Copia guardada').first());
    rmSync(copy, { force: true });
    await page.keyboard.press('Escape');
  }
  if (wants('photos')) {
    await act('photos:openDrawer', () => button(/^Fotos/).click(), page.getByRole('dialog').first());
    const search = page.getByRole('dialog').getByRole('searchbox').or(page.getByRole('dialog').locator('input')).first();
    await slow('media.search', 1500);
    await act('photos:search', () => search.pressSequentially('julio', { delay: 40 }), page.locator('[data-testid="search-results"] p[aria-live]').first());
    await slow('media.search', 0);
    await page.keyboard.press('Escape');
    await page.waitForTimeout(400);
    // more photos into the film (the engine looks at each of them)
    await answerOpenDialog(path.join(libraryFolder, 'L_0001.jpg'), path.join(libraryFolder, 'L_0002.jpg'), path.join(libraryFolder, 'L_0003.jpg'));
  }
  if (wants('export')) {
    await page.keyboard.press('Escape');
    const exportButton = button(/^Exportar/);
    await act('export:open', () => exportButton.click(), page.getByTestId('export-dest-computer'));
    await act('export:computer', () => page.getByTestId('export-dest-computer').click(), button(/Guardar película/));
    await act('export:sizes', () => undefined, page.getByTestId('size-hq'));
    const film = path.join(path.dirname(project), `perf-film-${process.pid}.mp4`);
    await app.evaluate(({ dialog }, f) => {
      dialog.showSaveDialog = async () => ({ canceled: false, filePath: f });
    }, film);
    await fake('render.start', { ms: 60000, every: 50, progress: { task: 'render', stage: 'rendering', total: 5000, fps: 100 }, cancelMs: 1500, reply: { videoPath: film, seconds: 600 } });
    await act('fake:exportStart', () => button(/Guardar película/).click(), page.getByTestId('progress-percent'));
    await act('fake:exportCancel', () => button('Cancelar').click(), button(/Guardar película/));
    await page.waitForTimeout(500);
    await act('fake:enqueue', () => button('Añadir a la cola').click(), page.getByTestId('export-queue-count'));
    await page.waitForTimeout(1500);
    // the film goes on being edited while a job of the queue runs: what its progress costs the editor
    await phase('fake:editWhileQueueRuns', async () => {
      const r = await page.evaluate(async () => {
        const t0 = performance.now();
        let frames = 0;
        while (performance.now() - t0 < 4000) {
          await new Promise((done) => requestAnimationFrame(done));
          frames++;
        }
        return frames / 4;
      });
      return { fps: Math.round(r) };
    });
    await shot('queue-running');
    await act('queue:open', async () => {
      await exportButton.click();
      await page.getByTestId('export-queue-entry').click();
    }, page.getByTestId('queue-job').first());
    await act('fake:queueCancel', () => page.getByTestId('queue-job').getByRole('button', { name: 'Cancelar' }).click(), page.locator('[data-testid="queue-job"][data-state="cancelled"]'));
    await fake('render.start', null);
    await button('Atrás').click();
    await page.getByTestId('export-dest-tv').click();
    await act('export:disc', () => page.getByTestId('export-dest-bluray').click(), page.getByText(/Ocupará unos/).first());
    // the burner: it takes long to look at the drives
    await fake('burn.devices', { ms: 2000, reply: { tool: 'xorriso', installHint: null, dryRun: true, drives: [] } });
    const iso = path.join(path.dirname(project), `perf-${process.pid}.iso`);
    writeFileSync(iso, 'x');
    await answerOpenDialog(iso);
    await act('fake:burnDevices', () => page.getByText(/Grabar un disco que ya creaste/).click(), page.getByRole('button', { name: /Buscar otra vez|Mirar otra vez/ }).or(page.getByText(/No (veo|hay|se ha encontrado)/)).first());
    rmSync(iso, { force: true });
    await fake('burn.devices', null);
    await page.keyboard.press('Escape');
    await page.waitForTimeout(400);
  }
  if (wants('missing')) {
    // the same film with its photos moved to another place
    const moved = path.join(path.dirname(project), `perf-moved-${process.pid}.muninn.json`);
    writeFileSync(moved, readFileSync(path.resolve(opt('open')), 'utf8').replaceAll('./photos/', './moved-away/'));
    await answerOpenDialog(moved);
    await act('missing:open', () => page.keyboard.press('Control+o'), page.getByTestId('missing-banner'));
    await page.waitForTimeout(3000);
    await answerOpenDialog(photosFolder);
    await slow('project.relink', 1500);
    await act('missing:relink', () => button('Buscar archivos').click(), page.getByText(/encontrado|Encontrado/).first());
    await slow('project.relink', 0);
    await page.waitForTimeout(3000);
    rmSync(moved, { force: true });
  }
}
await finish('project');
