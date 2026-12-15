// What a person feels in the film part of the editor: playing, seeking, the storyboard, the timeline, undo, music, sound, texts, maps, themes and
// covers. It only waits for things that version 1.1.0 shows too, so both can be measured with it.
// Usage: node app/scripts/perf-film.mjs --open project.json [--out dir] [--tag name] [--only play,board,timeline,edits,sound,texts,settings,extras] [--library dir] [--fonts dir] [--profile]
// --library is a sound library to use (a folder with its manifest.json): the container has none. --fonts, the folder of the disc menu's
// fonts (NotoSans-Regular.ttf and the rest), which it lacks too.
import path from 'node:path';

const at = process.argv.indexOf('--library');
if (at > 0) {
  process.env.MUNINN_AUDIO_LIBRARY = path.resolve(process.argv[at + 1]);
}
const fonts = process.argv.indexOf('--fonts');
if (fonts > 0) {
  process.env.MUNINN_FONT_DIR = path.resolve(process.argv[fonts + 1]);
}
// the pictures of «Exportar» and the disc menu are drawn by the renderer, with the same Electron as the app
process.env.MUNINN_ELECTRON ??= process.env.MUNINN_PERF_ELECTRON;
// launches the app, with the environment above
const { finish, openProject, opt, page, phase: plainPhase, saved, shot, stat } = await import('./perf-lib.mjs');

page.setDefaultTimeout(15000);
const only = opt('only', null)?.split(',');
const wants = (group) => !only || only.includes(group);
const cdp = await page.context().newCDPSession(page);
await cdp.send('Performance.enable');
const spent = async () => {
  const { metrics } = await cdp.send('Performance.getMetrics');
  const of = (name) => metrics.find((m) => m.name === name)?.value ?? 0;
  return { script: of('ScriptDuration'), style: of('RecalcStyleDuration') + of('LayoutDuration'), task: of('TaskDuration'), at: performance.now() };
};
/** `phase`, with the share of each second the page's thread was busy: it does not depend on the graphics card, which the container lacks. */
async function phase(name, run) {
  try {
    await plainPhase(name, async () => {
      const a = await spent();
      const extra = (await run()) ?? {};
      const b = await spent();
      const s = (b.at - a.at) / 1000;
      const per = (k) => Math.round(((b[k] - a[k]) * 1000) / s);
      return { ...extra, busyMsPerSecond: per('task'), scriptMsPerSecond: per('script'), styleMsPerSecond: per('style'), scriptMs: Math.round((b.script - a.script) * 1000), styleMs: Math.round((b.style - a.style) * 1000) };
    });
  } catch (e) {
    // one control that is not there must not lose the rest of the run
    console.log(name, 'FAILED', String(e.message).split('\n')[0]);
    await shot(`failed-${name}`);
    await page.keyboard.press('Escape');
  }
}
const painted = () => page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
/** Milliseconds from an action to the second frame after it: when its answer is on screen. */
async function shown(act) {
  const t = performance.now();
  await act();
  await painted();
  return performance.now() - t;
}
/** From an edit to the film with it being drawn, whether the notice came out, and how long the window took to answer. */
async function applied(act) {
  await page.evaluate(() => {
    window.__before = window.__muninn;
  });
  const t = performance.now();
  await act();
  await painted();
  const answeredMs = Math.round(performance.now() - t);
  let noticed = false;
  for (;;) {
    const now = await page.evaluate(() => ({ done: !!window.__muninn && window.__muninn !== window.__before && (window.__muninn.stats()?.framesDrawn ?? 0) > 0, notice: !!document.querySelector('[data-testid="working-overlay"]') }));
    noticed ||= now.notice;
    if (now.done) {
      break;
    }
    if (performance.now() - t > 30000) {
      throw new Error('the edit never reached the preview');
    }
    await page.waitForTimeout(15);
  }
  const appliedMs = Math.round(performance.now() - t);
  await saved();
  return { answeredMs, appliedMs, savedMs: Math.round(performance.now() - t), noticed };
}
/** Frames per second the page manages while `act` goes on (or just for a while). */
async function frames(ms, act) {
  const counting = page.evaluate(
    (length) =>
      new Promise((done) => {
        const gaps = [];
        const t0 = performance.now();
        let last = t0;
        const step = () => {
          const now = performance.now();
          gaps.push(now - last);
          last = now;
          if (now - t0 < length) {
            requestAnimationFrame(step);
          } else {
            done({ fps: Math.round((gaps.length / (now - t0)) * 1000), worstFrameMs: Math.round(Math.max(...gaps)) });
          }
        };
        requestAnimationFrame(step);
      }),
    ms,
  );
  await act?.();
  return counting;
}
const button = (name, exact = true) => page.getByRole('button', { name, exact }).first();
const tiles = page.locator('[aria-label^="Escena "][aria-pressed]');
const scenes = page.locator('[role="list"][aria-label="Escenas de la película"]');
const scroller = page.locator('[data-timeline="scroller"]');
const centre = async (locator) => {
  const b = await locator.boundingBox();
  return { x: b.x + b.width / 2, y: b.y + b.height / 2, w: b.width, h: b.height, left: b.x };
};
/** Moves the pressed pointer step by step; each step is timed to the second frame after it. */
async function dragBy(from, dx, steps = 24) {
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  const times = [];
  for (let i = 1; i <= steps; i++) {
    times.push(await shown(() => page.mouse.move(from.x + (dx * i) / steps, from.y)));
  }
  return stat(times);
}
const play = async (ms) => {
  await page.evaluate(() => window.__muninn.play());
  await page.waitForTimeout(1500);
  const r = await frames(ms);
  return r;
};
const pause = () => page.evaluate(() => window.__muninn.pause());

await phase('open', openProject);
// compiling the shaders by software takes a while after opening, in every version
await page.waitForTimeout(8000);
await phase('idle', () => frames(2000));

if (wants('play')) {
  await phase('playBoard', () => play(4000));
  await pause();
  await tiles.nth(3).click();
  await page.waitForTimeout(800);
  await phase('playWithInspector', () => play(4000));
  await pause();
  await page.keyboard.press('Escape');
  await button('Sonido').click();
  await page.waitForTimeout(1200);
  await phase('playWithSound', () => play(4000));
  await pause();
  await button('Cerrar el panel de sonido').click();
  await phase('seekClick', async () => {
    const bar = await centre(page.getByRole('slider', { name: 'Posición en la película' }));
    const times = [];
    for (let i = 1; i <= 10; i++) {
      times.push(await shown(() => page.mouse.click(bar.left + (bar.w * i) / 12, bar.y)));
    }
    return { seek: stat(times) };
  });
  await phase('seekDrag', async () => {
    const bar = await centre(page.getByRole('slider', { name: 'Posición en la película' }));
    const drawn = () => page.evaluate(() => window.__muninn.stats().framesDrawn);
    const before = await drawn();
    const step = await dragBy({ x: bar.left + 20, y: bar.y }, bar.w * 0.8, 30);
    const filmFrames = (await drawn()) - before;
    await page.mouse.up();
    return { step, filmFrames };
  });
  await phase('seekKeys', async () => {
    const times = [];
    for (let i = 0; i < 12; i++) {
      times.push(await shown(() => page.keyboard.press(i < 6 ? 'ArrowRight' : 'ArrowLeft')));
    }
    return { key: stat(times) };
  });
}

if (wants('board')) {
  await phase('boardScroll', async () => {
    const c = await centre(scenes);
    await page.mouse.move(c.x, c.y);
    return frames(3000, async () => {
      for (let i = 0; i < 30; i++) {
        await page.mouse.wheel(i < 15 ? 700 : -700, 0);
        await page.waitForTimeout(80);
      }
    });
  });
  // pictures of the cards that are still empty after jumping to a far place
  await phase('boardJump', async () => {
    const t = performance.now();
    await scenes.evaluate((el) => (el.scrollLeft = el.scrollWidth * 0.6));
    await painted();
    const firstMs = Math.round(performance.now() - t);
    await page.waitForFunction(() => {
      const list = document.querySelector('[role="list"][aria-label="Escenas de la película"]');
      const box = list.getBoundingClientRect();
      const seen = [...list.querySelectorAll('img')].filter((i) => i.getBoundingClientRect().right > box.left && i.getBoundingClientRect().left < box.right);
      return seen.length > 5 && seen.every((i) => i.complete && i.naturalWidth > 0);
    }, null, { polling: 16 });
    return { firstMs, picturesMs: Math.round(performance.now() - t) };
  });
  await scenes.evaluate((el) => (el.scrollLeft = 0));
  await page.waitForTimeout(400);
  await phase('select', async () => {
    const times = [];
    for (const i of [1, 2, 3, 4, 5, 2, 4]) {
      times.push(await shown(() => tiles.nth(i).click()));
      await page.waitForTimeout(500);
    }
    return { click: stat(times) };
  });
  await phase('selectAll', async () => ({ allMs: Math.round(await shown(() => page.keyboard.press('Control+a'))) }));
  await page.waitForTimeout(800);
  await phase('selectNone', async () => ({ noneMs: Math.round(await shown(() => page.keyboard.press('Escape'))) }));
  // once more: the first time the card compiles the shaders of the filters that the panel of several photos shows
  await phase('selectAllAgain', async () => ({ allMs: Math.round(await shown(() => page.keyboard.press('Control+a'))) }));
  await page.waitForTimeout(800);
  await phase('selectNoneAgain', async () => ({ noneMs: Math.round(await shown(() => page.keyboard.press('Escape'))) }));
  await phase('boardDrag', async () => {
    const from = await centre(tiles.nth(2));
    return { step: await dragBy(from, 430) };
  });
  await phase('boardDrop', () => applied(() => page.mouse.up()));
  await phase('undo', () => applied(() => page.keyboard.press('Control+z')));
  await phase('redo', () => applied(() => page.keyboard.press('Control+Shift+z')));
  await phase('undoAgain', () => applied(() => page.keyboard.press('Control+z')));
}

if (wants('edits')) {
  await tiles.nth(4).click();
  await page.waitForTimeout(600);
  await phase('duplicate', () => applied(() => page.keyboard.press('Control+d')));
  await phase('remove', () => applied(() => page.keyboard.press('Delete')));
  await page.keyboard.press('Control+a');
  await page.waitForTimeout(500);
  await page.keyboard.press('Escape');
}

if (wants('timeline')) {
  await phase('timelineOpen', async () => {
    const t = performance.now();
    await page.getByRole('tab', { name: 'Línea de tiempo' }).click();
    await page.locator('[data-scene]').first().waitFor();
    await painted();
    return { openMs: Math.round(performance.now() - t) };
  });
  await page.waitForTimeout(1000);
  await phase('timelineZoom', async () => {
    const times = [];
    for (let i = 0; i < 10; i++) {
      times.push(await shown(() => button('Acercar').click()));
    }
    return { zoom: stat(times) };
  });
  await phase('timelineScroll', async () => {
    const c = await centre(scroller);
    await page.mouse.move(c.x, c.y);
    return frames(3000, async () => {
      for (let i = 0; i < 30; i++) {
        await page.mouse.wheel(i < 18 ? 500 : -500, 0);
        await page.waitForTimeout(80);
      }
    });
  });
  await phase('timelineFit', async () => ({ fitMs: Math.round(await shown(() => page.keyboard.press('\\'))) }));
  for (let i = 0; i < 6; i++) {
    await button('Acercar').click();
  }
  await scroller.evaluate((el) => (el.scrollLeft = 0));
  await page.waitForTimeout(600);
  await phase('playTimeline', () => play(4000));
  await pause();
  await scroller.evaluate((el) => (el.scrollLeft = 0));
  await page.waitForTimeout(600);
  /** The middle of a scene in view (the first ones may be under the column of names). */
  const block = (n) =>
    page.evaluate((k) => {
      const view = document.querySelector('[data-timeline="scroller"]').getBoundingClientRect();
      const seen = [...document.querySelectorAll('[data-scene]:not([data-scene="intro"])')].map((e) => e.getBoundingClientRect()).filter((b) => b.left > view.left + 150 && b.right < view.right - 20);
      const b = seen[k];
      return { x: b.x + b.width / 2, y: b.y + b.height / 2, right: b.right };
    }, n);
  await phase('timelineSelect', async () => {
    const times = [];
    for (const i of [1, 2, 3, 1]) {
      const at = await block(i);
      times.push(await shown(() => page.mouse.click(at.x, at.y)));
      await page.waitForTimeout(500);
    }
    return { click: stat(times) };
  });
  await phase('trimDrag', async () => {
    const edge = await page.evaluate(() => {
      const view = document.querySelector('[data-timeline="scroller"]').getBoundingClientRect();
      const b = [...document.querySelectorAll('[data-edge="end"][data-scene-edge]')].map((e) => e.getBoundingClientRect()).filter((r) => r.left > view.left + 220)[0];
      return { x: b.x + b.width / 2, y: b.y + b.height / 2 };
    });
    return { step: await dragBy(edge, 70) };
  });
  await phase('trimDrop', () => applied(() => page.mouse.up()));
  await phase('timelineDrag', async () => {
    return { step: await dragBy(await block(1), 320) };
  });
  await phase('timelineDrop', () => applied(() => page.mouse.up()));
  await phase('timelineUndo', () => applied(() => page.keyboard.press('Control+z')));
  await shot('timeline');
  await page.getByRole('tab', { name: 'Escenas' }).click();
  await page.keyboard.press('Escape');
  await page.waitForTimeout(600);
}

if (wants('sound')) {
  await phase('soundPanel', async () => {
    const t = performance.now();
    await button('Sonido').click();
    await page.getByRole('complementary', { name: 'Sonido' }).waitFor();
    await painted();
    return { openMs: Math.round(performance.now() - t) };
  });
  const panel = page.getByRole('complementary', { name: 'Sonido' });
  for (const name of ['Música', 'Mezcla', 'Subtítulos', 'Voz']) {
    await phase(`soundTab:${name}`, async () => {
      const tabMs = Math.round(await shown(() => panel.getByRole('radio', { name, exact: true }).or(panel.getByRole('button', { name, exact: true })).or(panel.getByRole('tab', { name, exact: true })).first().click()));
      await page.waitForTimeout(700);
      return { tabMs };
    });
  }
  if (at > 0) {
    const tab = (name) => panel.getByRole('radio', { name, exact: true }).or(panel.getByRole('button', { name, exact: true })).or(panel.getByRole('tab', { name, exact: true })).first();
    await phase('libraryList', async () => {
      const t = performance.now();
      await tab('Música').click();
      await panel.locator('ul li').first().waitFor();
      await painted();
      return { listMs: Math.round(performance.now() - t) };
    });
    await page.waitForTimeout(1500);
    await shot('library');
    await phase('librarySounds', async () => {
      const t = performance.now();
      await panel.getByText('Efectos de sonido', { exact: true }).click();
      await panel.getByText('Sonido 1', { exact: true }).waitFor();
      await painted();
      return { listMs: Math.round(performance.now() - t) };
    });
    await phase('librarySearch', async () => {
      await panel.getByRole('textbox', { name: 'Buscar' }).click();
      const times = [];
      for (const ch of 'sonido 44') {
        times.push(await shown(() => page.keyboard.type(ch)));
      }
      const t = performance.now();
      await panel.getByText('Sonido 1', { exact: true }).waitFor({ state: 'detached' });
      return { key: stat(times), afterLastMs: Math.round(performance.now() - t) };
    });
  }
  await panel.getByRole('radio', { name: 'Mezcla' }).or(panel.getByRole('tab', { name: 'Mezcla' })).or(panel.getByRole('button', { name: 'Mezcla' })).first().click();
  await page.waitForTimeout(400);
  await phase('mixSwitch', () => applied(() => panel.getByRole('switch', { name: 'Bajar la música', exact: true }).click()));
  await phase('mixVolume', async () => {
    const thumb = panel.getByRole('slider', { name: 'Volumen de esta canción' }).first();
    await thumb.focus();
    return applied(() => page.keyboard.press('ArrowLeft'));
  });
  await button('Cerrar el panel de sonido').click();
  await phase('fitOpen', async () => ({ openMs: Math.round(await shown(() => page.getByTestId('fit-music-button').click())) }));
  if (await page.getByTestId('fit-music-apply').isEnabled().catch(() => false)) {
    await phase('fitApply', () => applied(() => page.getByTestId('fit-music-apply').click()));
  }
  await page.keyboard.press('Escape');
}

if (wants('texts')) {
  const add = async (title) => {
    await button('Añadir').click();
    await page.getByRole('menuitem', { name: new RegExp(`^${title}`) }).or(page.getByRole('button', { name: new RegExp(`^${title}`) })).first().click();
  };
  await phase('textPicker', async () => {
    const t = performance.now();
    await add('Texto');
    await page.getByRole('button', { name: /^Estilo / }).first().waitFor();
    await painted();
    return { openMs: Math.round(performance.now() - t) };
  });
  await phase('textAdd', () => applied(() => page.getByRole('button', { name: /^Estilo / }).first().click()));
  await phase('textType', async () => {
    const field = page.getByRole('textbox', { name: 'Texto', exact: true }).first();
    await field.click();
    const times = [];
    for (const ch of 'Un verano en el norte') {
      times.push(await shown(() => page.keyboard.type(ch)));
    }
    await saved();
    return { key: stat(times) };
  });
  await page.keyboard.press('Escape');
  await page.waitForTimeout(300);
  await page.keyboard.press('Escape');
  await phase('stickers', async () => {
    const t = performance.now();
    await add('Pegatina');
    await painted();
    const openMs = Math.round(performance.now() - t);
    await page.waitForTimeout(600);
    return { openMs };
  });
  await shot('stickers');
  await page.keyboard.press('Escape');
  await phase('particles', () => applied(() => add('Partículas')));
  await phase('layerRemove', () => applied(() => page.keyboard.press('Control+z')));
  await page.keyboard.press('Escape');
}

if (wants('settings')) {
  await phase('settingsOpen', async () => ({ openMs: Math.round(await shown(() => button('Ajustes').click())) }));
  await page.waitForTimeout(600);
  await page.getByRole('button', { name: /^Estilo/ }).first().click();
  const themes = page.getByRole('radiogroup').filter({ has: page.getByRole('radio', { name: 'Automático' }) }).getByRole('radio');
  await themes.nth(2).waitFor({ timeout: 5000 }).catch(() => undefined);
  await phase('theme', () => applied(() => themes.nth(2).click()));
  await phase('themeUndo', () => applied(() => page.keyboard.press('Control+z')));
  await shot('settings');
  await page.keyboard.press('Escape');
  await tiles.nth(1).click();
  await page.keyboard.press('Escape');
  await phase('transitionPanel', async () => ({ openMs: Math.round(await shown(() => page.locator('[data-stop^="chip:"]').nth(2).click())) }));
  await page.waitForTimeout(1500);
  await shot('transition');
  await pause();
  await page.keyboard.press('Escape');
}

if (wants('extras')) {
  await phase('exportOpen', async () => {
    const t = performance.now();
    await page.keyboard.press('Control+e');
    await page.getByRole('dialog').first().waitFor();
    await painted();
    return { openMs: Math.round(performance.now() - t) };
  });
  await shot('export');
  const go = async (...names) => {
    for (const name of names) {
      await page.getByRole('button', { name: new RegExp(`^${name}`) }).first().click();
    }
  };
  /** From opening a place of «Exportar» to each stage of it. */
  const place = async (name, path_, stages) => {
    await phase(name, async () => {
      const t = performance.now();
      await go(...path_);
      await painted();
      const out = { firstMs: Math.round(performance.now() - t) };
      for (const [key, there] of Object.entries(stages)) {
        await there();
        out[key] = Math.round(performance.now() - t);
      }
      return out;
    });
    await shot(name);
    for (let i = 0; i < 4 && (await page.getByRole('dialog').count()) > 0; i++) {
      await page.keyboard.press('Escape');
      await page.waitForTimeout(300);
    }
    await page.keyboard.press('Control+e');
    await page.getByRole('dialog').first().waitFor();
  };
  const pictures = (selector, count) => () => page.waitForFunction(([sel, n]) => [...document.querySelectorAll(sel)].filter((i) => i.complete && i.naturalWidth > 0).length >= n, [selector, count], { polling: 30, timeout: 120000 });
  await place('extraFrame', ['Más opciones', 'Foto de un momento'], { pictureMs: pictures('[data-testid="moment-picture"] img', 1) });
  await place('extraGif', ['Más opciones', 'GIF animado'], { picturesMs: pictures('[data-testid="moment-picture"] img', 2) });
  await place('covers', ['Imprimirla', 'Carátula'], { proposalsMs: () => page.getByTestId('cover-proposal').first().waitFor({ timeout: 120000 }), firstPictureMs: pictures('[data-testid="cover-proposal"] img', 1), picturesMs: pictures('[data-testid="cover-proposal"] img', 3) });
  await place('photobook', ['Imprimirla', 'Fotolibro', 'Ver las páginas'], { plannedMs: () => page.getByTestId('photobook-spread').first().waitFor({ timeout: 120000 }), firstSpreadMs: pictures('[data-testid="photobook-spread"] img', 1) });
  await place('discMenu', ['En la tele', 'En un Blu-ray', 'Siguiente: el menú'], { pictureMs: pictures('[role="application"] img', 1) });
  await place('discMenuAgain', ['En la tele', 'En un Blu-ray', 'Siguiente: el menú'], { pictureMs: pictures('[role="application"] img', 1) });
}

await finish('film');
