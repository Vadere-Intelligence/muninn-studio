// What a person feels in the inspector and in the big photo editor: opening it, going from photo to photo, every section, the sliders with one and
// with many photos, and the tools that need a model of artificial intelligence (the machine that measures has none: they get a slow, made-up answer,
// to see what the window says meanwhile).
// Usage: node app/scripts/perf-photo.mjs --open project.json [--out out/review/perf] [--tag after] [--select 20] [--only name,name] [--profile]
// It works on an older build too: it never waits for something only the new one has.
import { app, finish, openProject, opt, page, phase, report, saved, shot, stat } from './perf-lib.mjs';

const selectCount = Number(opt('select', '20'));
const only = opt('only', '').split(',').filter(Boolean);
const part = async (name, run) => {
  if (only.length > 0 && !only.includes(name)) {
    return;
  }
  try {
    await run();
  } catch (e) {
    console.log(`[${name}] ${e.message.split('\n')[0]}`);
    report.phases[`${name}:failed`] = { error: e.message.split('\n')[0] };
    await page.keyboard.press('Escape');
  }
};

/** Two frames later: what was asked is on screen. */
const painted = () => page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
const canvas = 'canvas[aria-label="Vista previa de la película"]';

// ---- made-up answers of the tools that need a model ----
await app.evaluate(({ ipcMain }) => {
  const real = ipcMain._invokeHandlers.get('rpc:call');
  globalThis.__fakes = new Map();
  globalThis.__calls = [];
  ipcMain.removeHandler('rpc:call');
  ipcMain.handle('rpc:call', async (event, method, params, id) => {
    globalThis.__calls.push(method);
    const fake = globalThis.__fakes.get(method);
    if (!fake) {
      return real(event, method, params, id);
    }
    await new Promise((r) => setTimeout(r, fake.ms));
    if (fake.thumbnails) {
      const p = await real(event, 'media.thumbnail', { path: params.source, size: 1600, at: 0 }, id + 5_000_000);
      return { before: p.path, after: p.path, faces: 1, seconds: fake.ms / 1000 };
    }
    return fake.result;
  });
});
const fake = (method, ms, result, thumbnails = false) => app.evaluate((_e, f) => void globalThis.__fakes.set(f.method, f), { method, ms, result, thumbnails });
const honest = (...methods) => app.evaluate((_e, list) => list.forEach((m) => globalThis.__fakes.delete(m)), methods);

/** What the window says about work in progress. */
const signs = () =>
  page.evaluate(() => {
    const seen = (el) => el.getClientRects().length > 0;
    const all = (q) => [...document.querySelectorAll(q)].filter(seen);
    return {
      modal: all('[data-testid="working-overlay"]').length > 0,
      spinners: all('.animate-spin').length,
      skeletons: all('[data-testid="skeleton"], .animate-pulse').length,
      toast: all('[data-sonner-toast][data-type="loading"]').length > 0,
    };
  });
/** Does `act` (an operation that takes a while) and tells what the window says 150 ms and 700 ms later. */
async function watched(act) {
  await act();
  await page.waitForTimeout(150);
  const at150 = await signs();
  await page.waitForTimeout(550);
  return { at150, at700: await signs() };
}

// ---- the player ----
const mark = () => page.evaluate(() => window.__muninn && (window.__muninn.__old = true));
/** Until the preview draws the film with the change (a new player after every edit). */
async function applied() {
  const t = performance.now();
  await page.waitForFunction(() => window.__muninn && !window.__muninn.__old && window.__muninn.stats().framesDrawn > 0, null, { polling: 16 });
  return Math.round(performance.now() - t);
}
/** Milliseconds until the photo is drawn at the size it is looked at (not the film's 960 px), and for how long it was soft meanwhile. */
const sharp = (limit = 20000) =>
  page.evaluate(
    async ([q, max]) => {
      const t0 = performance.now();
      let soft = 0;
      let last = t0;
      let quiet = 0;
      let at = 0;
      while (performance.now() - t0 < max) {
        await new Promise((r) => requestAnimationFrame(r));
        const now = performance.now();
        const m = window.__muninn;
        const ok = !!m && !m.__old && m.stats().framesDrawn > 0 && document.querySelector(q).width > 1000;
        if (document.querySelector(q).width <= 1000) {
          soft += now - last;
        }
        last = now;
        if (!ok) {
          quiet = 0;
        } else if (quiet === 0) {
          quiet = now;
          at = now - t0;
        } else if (now - quiet > 1200) {
          return { sharpMs: Math.round(at), softMs: Math.round(soft) };
        }
      }
      return { sharpMs: null, softMs: Math.round(soft) };
    },
    [canvas, limit],
  );

const inspector = () => page.locator('aside').last();
const slider = (name) => inspector().getByRole('slider', { name, exact: true }).first();
/** Drags a thumb in 30 steps; each step is timed from the event to the second frame after it. Tells whether the thumb stays where it was left. */
async function drag(target, share = 0.75) {
  await target.scrollIntoViewIfNeeded();
  const b = await target.evaluate((el) => {
    const r = el.parentElement.parentElement.getBoundingClientRect();
    const k = el.getBoundingClientRect();
    return { x: r.x, w: r.width, tx: k.x + k.width / 2, y: k.y + k.height / 2 };
  });
  const goal = b.x + b.w * share;
  await page.mouse.move(b.tx, b.y);
  await page.mouse.down();
  const steps = [];
  for (let i = 1; i <= 30; i++) {
    const t = performance.now();
    await page.mouse.move(b.tx + ((goal - b.tx) * i) / 30, b.y);
    await painted();
    steps.push(performance.now() - t);
  }
  const left = await target.getAttribute('aria-valuenow');
  await mark();
  await page.mouse.up();
  await painted();
  return { step: stat(steps), jumpsBack: (await target.getAttribute('aria-valuenow')) !== left };
}
const tab = async (name) => {
  await inspector().getByRole('tab', { name, exact: true }).click();
  await painted();
};
const openTab = (root, name) =>
  page.evaluate(
    async ([q, label]) => {
      const el = [...document.querySelectorAll(`${q} [role="tab"]`)].find((e) => e.textContent.trim() === label);
      const t0 = performance.now();
      el.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, button: 0 }));
      el.focus();
      await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
      return Math.round(performance.now() - t0);
    },
    [root, name],
  );
/** Opens a fold and tells how long its content took to be painted. */
const fold = (name) =>
  page.evaluate(async (label) => {
    const el = [...document.querySelectorAll('aside button[data-state="closed"]')].find((e) => e.textContent.trim() === label);
    if (!el) {
      throw new Error(`no fold ${label}`);
    }
    el.scrollIntoView({ block: 'center' });
    const t0 = performance.now();
    el.click();
    await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
    return Math.round(performance.now() - t0);
  }, name);
const unfold = (name) =>
  page.evaluate((label) => [...document.querySelectorAll('aside button[data-state="open"]')].find((e) => e.textContent.trim() === label)?.click(), name);
/** Until a canvas has something other than one flat colour. */
const drawn = (selector) =>
  page.evaluate(async (q) => {
    const t0 = performance.now();
    while (performance.now() - t0 < 30000) {
      const c = document.querySelector(q);
      const ctx = c?.getContext('2d');
      if (ctx) {
        const d = ctx.getImageData(0, 0, c.width, c.height).data;
        for (let i = 4; i < d.length; i += 404) {
          if (d[i] !== d[0] || d[i + 1] !== d[1]) {
            return Math.round(performance.now() - t0);
          }
        }
      }
      await new Promise((r) => requestAnimationFrame(r));
    }
    return null;
  }, selector);

await phase('open', openProject);
await page.waitForTimeout(6000);
const tiles = page.locator('[aria-label^="Escena "][aria-pressed]');

// ---- the inspector of the editor: one photo ----
await part('select', async () => {
  await tiles.nth(0).click();
  await page.waitForTimeout(1500);
  await phase('selectPhoto', async () => {
    const times = [];
    for (const i of [1, 2, 3, 1, 0]) {
      const t = performance.now();
      await tiles.nth(i).click();
      await painted();
      times.push(performance.now() - t);
      await page.waitForTimeout(400);
    }
    return { change: stat(times) };
  });
  await phase('inspectorTabs', async () => {
    const times = [];
    for (let i = 0; i < 3; i++) {
      for (const name of ['Aspecto', 'Más', 'Básico']) {
        times.push(await openTab('aside', name));
        await page.waitForTimeout(500);
      }
    }
    return { change: stat(times) };
  });
});

// ---- the film plays with the panel of a photo open: the panel must not cost anything ----
await part('play', async () => {
  await page.keyboard.press('Escape');
  await tiles.nth(1).click();
  await page.waitForTimeout(600);
  await openTab('aside', 'Aspecto');
  await page.waitForTimeout(3000);
  await fold('Ajustes finos');
  await fold('Color');
  await phase('playWithPanel', async () =>
    page.evaluate(async () => {
      const before = window.__muninn.stats().framesDrawn;
      window.__muninn.play();
      const steps = [];
      const t0 = performance.now();
      let last = t0;
      while (performance.now() - t0 < 5000) {
        await new Promise((r) => requestAnimationFrame(r));
        steps.push(performance.now() - last);
        last = performance.now();
      }
      window.__muninn.pause();
      return { filmFps: Math.round((window.__muninn.stats().framesDrawn - before) / 5), windowFps: Math.round(steps.length / 5), longestFrameMs: Math.round(Math.max(...steps)) };
    }),
  );
  await openTab('aside', 'Básico');
});

// ---- the transition of a scene ----
await part('transition', async () => {
  const join = page.locator('[data-stop^="chip:c"]').first();
  await phase('transitionPanel', async () => {
    const t = performance.now();
    await join.click();
    await page.locator('[data-transition]').first().waitFor();
    const listMs = Math.round(performance.now() - t);
    const at = await signs();
    const firstTileMs = listMs + (await drawn('[data-transition] canvas'));
    const all = await page.evaluate(async () => {
      const t0 = performance.now();
      for (;;) {
        const list = [...document.querySelectorAll('[data-transition] canvas')];
        const blank = list.filter((c) => {
          const d = c.getContext('2d').getImageData(0, 0, c.width, c.height).data;
          return d[3] === 0;
        });
        if (blank.length === 0 || performance.now() - t0 > 60000) {
          return { tiles: list.length, blank: blank.length, ms: Math.round(performance.now() - t0) };
        }
        await new Promise((r) => setTimeout(r, 50));
      }
    });
    return { listMs, firstTileMs, allMs: firstTileMs + all.ms, tiles: all.tiles, blank: all.blank, at };
  });
  await phase('transitionPanelAgain', async () => {
    await tiles.nth(1).click();
    await page.waitForTimeout(800);
    const t = performance.now();
    await page.locator('[data-stop^="chip:c"]').nth(1).click();
    await page.locator('[data-transition]').first().waitFor();
    const listMs = Math.round(performance.now() - t);
    return { listMs, firstTileMs: listMs + (await drawn('[data-transition] canvas')) };
  });
});

// ---- many photos at once ----
await part('bulk', async () => {
  await page.keyboard.press('Escape');
  await tiles.nth(0).click();
  await page.waitForTimeout(800);
  await phase('bulkSelect', async () => {
    const t = performance.now();
    await tiles.nth(Math.min(selectCount, await tiles.count()) - 1).click({ modifiers: ['Shift'] });
    await painted();
    const firstMs = Math.round(performance.now() - t);
    return { firstMs, firstFilterMs: await drawn('[data-testid="look-editor"] canvas') };
  });
  await page.waitForTimeout(1500);
  await fold('Ajustes finos');
  await phase('bulkSlider', async () => {
    const d = await drag(slider('Contraste'));
    const look = await watched(async () => undefined);
    return { ...d, appliedMs: (await applied()) + 700, ...look };
  });
  await saved();
  await phase('bulkAuto', async () => {
    await mark();
    const look = await watched(() => page.getByTestId('look-auto').click());
    const appliedMs = await applied();
    return { ...look, doneMs: appliedMs + 700 };
  });
  await saved();
  await phase('bulkMatch', async () => {
    await mark();
    const look = await watched(() => page.getByTestId('look-match').click());
    const appliedMs = await applied();
    return { ...look, doneMs: appliedMs + 700 };
  });
  await saved();
  await fake('photo.faces', 250, { faces: [{ x: 0.4, y: 0.3, w: 0.2, h: 0.2 }] });
  await phase('bulkFaces', async () => {
    await mark();
    const look = await watched(() => page.getByRole('button', { name: 'Ir a las caras' }).click());
    const appliedMs = await applied();
    return { ...look, doneMs: appliedMs + 700 };
  });
  await honest('photo.faces');
  await saved();
  await phase('bulkCameraOff', async () => {
    await mark();
    const look = await watched(() => page.getByRole('button', { name: 'Sin movimiento' }).click());
    return { ...look, doneMs: (await applied()) + 700 };
  });
  await saved();
  await phase('bulkTransitions', async () => {
    await mark();
    const look = await watched(() => page.getByRole('button', { name: 'Aleatorias' }).click());
    return { ...look, doneMs: (await applied()) + 700 };
  });
  await saved();
  // settings copied from a scene and pasted on all of them
  await page.keyboard.press('Escape');
  await tiles.nth(3).click();
  await page.waitForTimeout(600);
  await page.getByTestId('settings-copy').click();
  await tiles.nth(0).click();
  await tiles.nth(Math.min(selectCount, await tiles.count()) - 1).click({ modifiers: ['Shift'] });
  await page.waitForTimeout(800);
  await phase('bulkPaste', async () => {
    await mark();
    const look = await watched(() => page.getByTestId('settings-paste-go').click());
    return { ...look, doneMs: (await applied()) + 700 };
  });
  await saved();
});

// ---- the whole film at once ----
await part('film', async () => {
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Ajustes', exact: true }).first().click();
  await page.getByTestId('fold-look').getByRole('button').first().click();
  await page.waitForTimeout(1000);
  for (const [name, id] of [['filmAuto', 'look-auto'], ['filmMatch', 'look-match']]) {
    await phase(name, async () => {
      await mark();
      const look = await watched(() => page.getByTestId(id).click());
      if (name === 'filmAuto') {
        await shot('auto');
      }
      return { ...look, doneMs: (await applied()) + 700 };
    });
    await saved();
  }
});

// ---- the big photo editor ----
const openBig = async (n = 2) => {
  await page.keyboard.press('Escape');
  await tiles.nth(n).click();
  await page.waitForTimeout(800);
  await page.getByTestId('photo-editor-open').click();
  await page.getByTestId('photo-editor').waitFor();
};
await part('big', async () => {
  await page.keyboard.press('Escape');
  await tiles.nth(2).click();
  await page.waitForTimeout(1000);
  await phase('bigOpen', async () => {
    await mark();
    const t = performance.now();
    await page.getByTestId('photo-editor-open').click();
    await page.getByTestId('photo-editor').waitFor();
    await painted();
    const firstMs = Math.round(performance.now() - t);
    return { firstMs, ...(await sharp()) };
  });
  await phase('bigNext', async () => {
    const list = [];
    for (let i = 0; i < 4; i++) {
      await mark();
      const t = performance.now();
      await page.getByTestId('photo-editor-next').click();
      await painted();
      const firstMs = Math.round(performance.now() - t);
      const say = await signs();
      list.push({ firstMs, ...(await sharp()), say });
      await page.waitForTimeout(300);
    }
    return { first: stat(list.map((l) => l.firstMs)), sharp: stat(list.map((l) => l.sharpMs ?? 20000)), soft: stat(list.map((l) => l.softMs)), says: list[0].say };
  });
  await phase('bigPrev', async () => {
    const list = [];
    for (let i = 0; i < 4; i++) {
      await mark();
      await page.getByTestId('photo-editor-prev').click();
      list.push(await sharp());
      await page.waitForTimeout(300);
    }
    return { sharp: stat(list.map((l) => l.sharpMs ?? 20000)), soft: stat(list.map((l) => l.softMs)) };
  });
  await phase('bigClose', async () => {
    const t = performance.now();
    await page.getByTestId('photo-editor-close').click();
    await page.getByTestId('photo-editor').waitFor({ state: 'detached' });
    await painted();
    return { firstMs: Math.round(performance.now() - t) };
  });
});

/** Photos nobody has opened at this size: the server has to make each one (--fresh: the scene to start from, another one in each run). */
await part('fresh', async () => {
  const from = Number(opt('fresh', '20'));
  const strip = page.getByRole('list', { name: 'Escenas' });
  await page.keyboard.press('Escape');
  await strip.evaluate((el, x) => el.scrollTo({ left: x }), from * 144 - 400);
  await page.waitForTimeout(1500);
  await page.locator(`[aria-label^="Escena ${from},"][aria-pressed], [aria-label^="Escena ${from} "][aria-pressed], [aria-label^="Escena ${from}:"][aria-pressed]`).first().click();
  await page.waitForTimeout(1000);
  await page.getByTestId('photo-editor-open').click();
  await page.getByTestId('photo-editor').waitFor();
  await sharp();
  await page.waitForTimeout(3000);
  await phase('freshNext', async () => {
    const list = [];
    for (let i = 0; i < 5; i++) {
      const clicked = page.evaluate(
        async (q) => {
          const t0 = performance.now();
          window.__muninn && (window.__muninn.__old = true);
          document.querySelector('[data-testid="photo-editor-next"]').click();
          while (performance.now() - t0 < 20000) {
            await new Promise((r) => requestAnimationFrame(r));
            const m = window.__muninn;
            if (m && !m.__old && m.stats().framesDrawn > 0 && document.querySelector(q).width > 1000) {
              return Math.round(performance.now() - t0);
            }
          }
          return null;
        },
        canvas,
      );
      list.push((await clicked) ?? 20000);
      await page.waitForTimeout(2500);
    }
    return { sharp: stat(list), each: list };
  });
  await page.getByTestId('photo-editor-close').click();
  await strip.evaluate((el) => el.scrollTo({ left: 0 }));
  await page.waitForTimeout(1000);
});

await part('look', async () => {
  await openBig();
  await page.waitForTimeout(3000);
  await tab('Aspecto');
  await page.waitForTimeout(2500);
  await fold('Ajustes finos');
  await phase('slider', async () => ({ ...(await drag(slider('Contraste'))), ...(await sharp()) }));
  await saved();
  await phase('sliderAgain', async () => ({ ...(await drag(slider('Luz'), 0.6)), ...(await sharp()) }));
  await saved();
  await phase('filterPick', async () => {
    await mark();
    const button = inspector().getByRole('group', { name: 'Filtros' }).getByRole('button').nth(3);
    const t = performance.now();
    await button.click();
    await page.waitForFunction((b) => b.getAttribute('aria-pressed') === 'true', await button.elementHandle(), { polling: 16 });
    const pressedMs = Math.round(performance.now() - t);
    return { pressedMs, ...(await sharp()) };
  });
  await saved();
  await phase('histogramOpen', async () => {
    const firstMs = await fold('Histograma');
    const say = await signs();
    return { firstMs, say, filledMs: await drawn('[data-testid="histogram-picture"]') };
  });
  await phase('histogramWhileSliding', async () => drag(slider('Sombras')));
  await saved();
  await unfold('Histograma');
  await phase('curveOpen', async () => ({ firstMs: await fold('Curva') }));
  await phase('curveDrag', async () => {
    const svg = inspector().getByRole('img', { name: /urva/ }).first();
    await svg.scrollIntoViewIfNeeded();
    const b = await svg.boundingBox();
    await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2);
    await page.mouse.down();
    const steps = [];
    for (let i = 1; i <= 30; i++) {
      const t = performance.now();
      await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2 - i * 1.5);
      await painted();
      steps.push(performance.now() - t);
    }
    await mark();
    await page.mouse.up();
    return { step: stat(steps), ...(await sharp()) };
  });
  await saved();
  await unfold('Curva');
  await phase('colourOpen', async () => ({ firstMs: await fold('Color') }));
  await phase('hslSlider', async () => drag(inspector().getByTestId('hsl-panel').getByRole('slider').first()));
  await saved();
  await phase('hslTargeted', async () => {
    await page.getByTestId('hsl-target').click();
    return { pictureMs: await drawn('[data-testid="hsl-picture"] canvas') };
  });
  await unfold('Color');
  await phase('masksOpen', async () => ({ firstMs: await fold('Ajustes locales') }));
  await phase('maskBrush', async () => {
    await page.getByTestId('mask-add-brush').click();
    const pictureMs = await drawn('[data-testid="mask-picture"] canvas');
    await saved();
    const box = page.getByTestId('mask-picture');
    await box.scrollIntoViewIfNeeded();
    const b = await box.boundingBox();
    await page.mouse.move(b.x + 40, b.y + 40);
    await page.mouse.down();
    const steps = [];
    for (let i = 1; i <= 60; i++) {
      const t = performance.now();
      await page.mouse.move(b.x + 40 + ((b.width - 80) * i) / 60, b.y + 40 + Math.sin(i / 6) * 25);
      await painted();
      steps.push(performance.now() - t);
    }
    await mark();
    await page.mouse.up();
    return { pictureMs, step: stat(steps), lastSteps: stat(steps.slice(-15)), ...(await sharp()) };
  });
  await saved();
  await unfold('Ajustes locales');
  await phase('effectsOpen', async () => ({ firstMs: await fold('Efectos') }));
  await phase('effectsSlider', async () => drag(slider('Grano')));
  await saved();
  await unfold('Efectos');
  await phase('imageEffectsOpen', async () => {
    const firstMs = await fold('Efectos de imagen');
    const say = await signs();
    const t = performance.now();
    await page.waitForFunction(() => document.querySelectorAll('[data-testid="skeleton"]').length === 0, null, { polling: 16 });
    return { firstMs, say, filledMs: Math.round(performance.now() - t) };
  });
  await unfold('Efectos de imagen');
  await phase('splitOn', async () => {
    const t = performance.now();
    await page.getByTestId('look-split').click();
    await painted();
    return { firstMs: Math.round(performance.now() - t) };
  });
  await phase('splitDrag', async () => drag(slider('Divisor'), 0.2));
  await page.getByTestId('look-split').click();
  await phase('autoOne', async () => {
    await mark();
    const look = await watched(() => page.getByTestId('look-auto').click());
    return { ...look, doneMs: (await applied()) + 700 };
  });
  await saved();
});

await part('history', async () => {
  if ((await page.getByTestId('photo-editor').count()) === 0) {
    await openBig();
    await page.waitForTimeout(3000);
  }
  await phase('historyTab', async () => ({ firstMs: await openTab('[data-testid="photo-editor"]', 'Historial') }));
  if ((await page.getByTestId('retouch-step').count()) > 1) {
    await phase('historyStep', async () => {
      await mark();
      await page.getByTestId('retouch-step').first().getByRole('button').first().click();
      return sharp();
    });
    await saved();
    await phase('historyRedo', async () => {
      await mark();
      await page.getByTestId('retouch-redo').click();
      return sharp();
    });
    await saved();
    await phase('historyCompare', async () => {
      const t = performance.now();
      await page.getByTestId('retouch-compare').first().click();
      await painted();
      return { firstMs: Math.round(performance.now() - t) };
    });
    await page.getByTestId('retouch-compare').first().click();
  }
  await phase('globalUndo', async () => {
    await mark();
    await page.keyboard.press('Control+z');
    return sharp();
  });
  await saved();
});

await part('crop', async () => {
  if ((await page.getByTestId('photo-editor').count()) === 0) {
    await openBig();
    await page.waitForTimeout(3000);
  }
  await tab('Básico');
  await phase('cropOpen', async () => {
    const firstMs = await fold('Recortar y girar');
    const say = await signs();
    return { firstMs, say, filledMs: await drawn('[data-testid="look-editor"] canvas') };
  });
  await phase('straighten', async () => ({ ...(await drag(slider('Enderezar'), 0.6)), ...(await sharp()) }));
  await saved();
  await phase('rotate', async () => {
    await mark();
    await page.getByRole('button', { name: 'Girar a la derecha' }).click();
    return sharp();
  });
  await saved();
  await phase('perspectiveSlider', async () => drag(page.getByTestId('perspective-panel').getByRole('slider').first(), 0.65));
  await saved();
  await phase('perspectiveAuto', async () => {
    const look = await watched(() => page.getByTestId('perspective-auto').click());
    const t = performance.now();
    await page.getByTestId('perspective-message').waitFor();
    return { ...look, doneMs: Math.round(performance.now() - t) + 700 };
  });
  await saved();
});

const leave = async (dialog) => {
  await page.getByTestId(dialog).getByRole('button', { name: 'Cancelar', exact: true }).click();
  await page.getByTestId(dialog).waitFor({ state: 'detached' });
};
await part('tools', async () => {
  await fake('look.faces', 2500, { available: true, faces: 0, eyes: [], spots: [] });
  await fake('erase.info', 600, { fill: true, select: true, high: false, people: true });
  await fake('erase.people', 2500, { people: [], seconds: 2.5 });
  await fake('erase.preview', 2500, null, true);
  await fake('look.restorePreview', 2500, null, true);
  await fake('masks.info', 600, { subject: true, sky: true });
  await fake('masks.select', 2500, { width: 2, height: 2, data: 'AAAA', coverage: 0 });
  await fake('retouch.info', 600, { spots: true, portrait: true, lama: false });
  await fake('retouch.faces', 2500, { available: true, faces: [] });
  await fake('erase.select', 1500, { width: 2, height: 2, mask: '', coverage: 0.1, overlay: 'data:image/gif;base64,R0lGODlhAQABAAAAACH5BAEKAAEALAAAAAABAAEAAAICTAEAOw==', seconds: 1.5 });
  if ((await page.getByTestId('photo-editor').count()) > 0) {
    await page.getByTestId('photo-editor-close').click();
  }
  // a photo nobody has opened yet, so nothing is kept from before
  await openBig(12);
  await page.waitForTimeout(2000);
  await page.getByTestId('photo-editor-next').click();
  await tab('Más');
  await phase('redEyeOpen', async () => {
    const firstMs = await fold('Ojos rojos');
    const says = await page.getByTestId('redeye-state').textContent();
    return { firstMs, says, look: await signs() };
  });
  await phase('redEyeEditor', async () => {
    const t = performance.now();
    await page.getByTestId('redeye-manual').click();
    await page.getByTestId('redeye-editor').waitFor();
    await painted();
    const firstMs = Math.round(performance.now() - t);
    const look = await signs();
    await page.locator('[data-testid="redeye-stage"] img').waitFor();
    await page.waitForFunction(() => document.querySelector('[data-testid="redeye-stage"] img')?.naturalWidth > 0, null, { polling: 16 });
    return { firstMs, look, pictureMs: Math.round(performance.now() - t) };
  });
  await leave('redeye-editor');
  await unfold('Ojos rojos');
  await phase('eraseFold', async () => ({ firstMs: await fold('Borrar objetos'), look: await signs() }));
  await page.waitForFunction(() => document.querySelector('[data-testid="erase-open"]')?.disabled === false);
  await phase('eraseEditor', async () => {
    const t = performance.now();
    await page.getByTestId('erase-open').click();
    await page.getByTestId('erase-editor').waitFor();
    await painted();
    const firstMs = Math.round(performance.now() - t);
    const look = await signs();
    await page.waitForFunction(() => document.querySelector('[data-testid="erase-stage"] img')?.naturalWidth > 0, null, { polling: 16 });
    return { firstMs, look, pictureMs: Math.round(performance.now() - t) };
  });
  await phase('erasePeople', async () => watched(() => page.getByRole('dialog').getByText('Personas', { exact: true }).click()));
  await page.waitForTimeout(2500);
  await phase('eraseBrush', async () => {
    await page.getByRole('dialog').getByText('Pincel', { exact: true }).click();
    const b = await page.getByTestId('erase-stage').boundingBox();
    await page.mouse.move(b.x + 60, b.y + 60);
    await page.mouse.down();
    const steps = [];
    for (let i = 1; i <= 60; i++) {
      const t = performance.now();
      await page.mouse.move(b.x + 60 + i * 5, b.y + 60 + i * 3);
      await painted();
      steps.push(performance.now() - t);
    }
    const look = await watched(() => page.mouse.up());
    return { step: stat(steps), ...look };
  });
  await page.waitForTimeout(1500);
  await phase('eraseRun', async () => watched(() => page.getByTestId('erase-run').click()));
  await page.waitForTimeout(2500);
  await shot('erase');
  await leave('erase-editor');
  await unfold('Borrar objetos');
  await phase('retouchFold', async () => ({ firstMs: await fold('Retoque'), look: await signs() }));
  await honest('retouch.preview');
  await phase('spotEditor', async () => {
    const t = performance.now();
    await page.getByTestId('spot-open').click();
    await page.getByTestId('spot-editor').waitFor();
    await painted();
    const firstMs = Math.round(performance.now() - t);
    const look = await signs();
    await page.waitForFunction(() => document.querySelector('[data-testid="spot-image"]')?.naturalWidth > 0, null, { polling: 16 });
    return { firstMs, look, pictureMs: Math.round(performance.now() - t) };
  });
  await phase('spotStroke', async () => {
    const b = await page.getByTestId('spot-stage').boundingBox();
    await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2);
    await page.mouse.down();
    const steps = [];
    for (let i = 1; i <= 40; i++) {
      const t = performance.now();
      await page.mouse.move(b.x + b.width / 2 + i * 2, b.y + b.height / 2 + i);
      await painted();
      steps.push(performance.now() - t);
    }
    const before = await page.getByTestId('spot-image').getAttribute('src');
    const look = await watched(() => page.mouse.up());
    const t = performance.now();
    await page.waitForFunction((src) => document.querySelector('[data-testid="spot-image"]')?.getAttribute('src') !== src, before, { polling: 16 });
    return { step: stat(steps), ...look, doneMs: Math.round(performance.now() - t) + 700 };
  });
  await leave('spot-editor');
  await unfold('Retoque');
  await phase('backdropFold', async () => ({ firstMs: await fold('Desenfoque de fondo') }));
  await page.waitForTimeout(800);
  await phase('backdropOn', async () => watched(() => page.getByTestId('backdrop-switch').click()));
  await page.waitForTimeout(2500);
  await unfold('Desenfoque de fondo');
  await phase('restoreFold', async () => ({ firstMs: await fold('Restaurar foto') }));
  await honest('look.faces');
  await phase('restoreOn', async () => {
    await mark();
    const look = await watched(() => page.getByTestId('restore-panel').getByRole('radio').or(page.getByTestId('restore-panel').getByRole('button')).nth(1).click());
    return { ...look, ...(await sharp()) };
  });
  await phase('restorePreview', async () => watched(() => page.getByTestId('restore-preview').click()));
  await page.waitForTimeout(2500);
  await page.keyboard.press('Control+z');
  await page.waitForTimeout(1500);
});
await shot('photo-end');
await finish('photo');
