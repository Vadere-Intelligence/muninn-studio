import { expect, test } from '@playwright/test';
import { chmodSync, copyFileSync, existsSync, mkdirSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { readProjectFile } from '../lib/projectFile';
import { WEBGL_RENDERER_SCRIPT } from '../../electron/graphics';
import { journey, Muninn } from '../lib/app';
import { cacheDir } from '../lib/env';

/**
 * Things that must hold when the user is quicker than the app or the machine misbehaves (review round 1, FE-01 … FE-11, SE-1, SE-4):
 * quick edits one after the other, leaving or closing right after an edit, editing while a long operation runs, the graphics card
 * dropping the preview, an engine that does not start, shortcuts over form controls.
 */
const j = journey({ name: '16-robustness' }, (m) => m.openBaseProject().then(() => undefined));

const titleButton = (m: Muninn) => m.page.getByRole('button', { name: /Nombre de la película/ });

async function rename(m: Muninn, name: string): Promise<void> {
  await titleButton(m).click();
  await m.page.keyboard.press('Control+a');
  await m.page.keyboard.type(name);
  await m.page.keyboard.press('Enter');
}

/** The project file as it is on disk right now. */
const onDisk = (file: string): any => readProjectFile(file);

test.describe('robustness', () => {
  test('Ctrl+Z with nothing to undo keeps the preview playing (FE-10)', async () => {
    const m = j.m();
    await m.page.keyboard.press('Escape');
    await expect(m.page.getByRole('button', { name: 'Deshacer' })).toBeDisabled();
    // The first play compiles the shaders, seconds each without a card, and this short film can be over meanwhile: play its beginning until it moves.
    await expect(async () => {
      await m.seek(0.3, 300);
      await m.page.evaluate(() => window.__muninn!.play());
      const start = (await m.stats()).framesDrawn;
      await m.page.waitForTimeout(1500);
      expect((await m.stats()).framesDrawn, 'the film plays').toBeGreaterThan(start + 5);
    }).toPass({ timeout: 180000 });
    await m.seek(0.3, 300);
    await m.page.evaluate(() => window.__muninn!.play());
    await m.page.waitForTimeout(600);
    const before = await m.stats();
    await m.page.keyboard.press('Control+z');
    await m.page.waitForTimeout(1200);
    const after = await m.stats();
    expect(after.framesDrawn, 'the same player keeps drawing (it was not rebuilt)').toBeGreaterThan(before.framesDrawn);
    expect(after.t, 'and it is still playing').toBeGreaterThan(before.t + 0.5);
    await m.page.evaluate(() => window.__muninn!.pause());
  });

  test('a duration change followed at once by a rename keeps both (FE-01)', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.tiles().nth(2).click();
    await m.inspectorTab('Básico');
    const slider = page.getByRole('slider', { name: 'Duración' });
    await expect(slider).toBeVisible();
    const start = Number(await slider.getAttribute('aria-valuenow'));
    await slider.focus();
    for (let i = 0; i < 5; i++) {
      await page.keyboard.press('ArrowRight');
    }
    const wanted = Number(await slider.getAttribute('aria-valuenow'));
    expect(wanted).toBeGreaterThan(start);
    // no wait for "Guardado": the second edit comes while the first is still being fitted
    await rename(m, 'FE01 rápido');
    await m.settle();
    await expect.poll(() => m.project().name, { timeout: 20000 }).toBe('FE01 rápido');
    // the server may round the length to the beat, but it must not fall back to where it was before the first edit
    await expect.poll(async () => Number(await slider.getAttribute('aria-valuenow')), { message: 'the duration asked for survives the rename', timeout: 20000 }).toBeGreaterThan(start + (wanted - start) / 2);
    expect(m.visualTrack().some((c: any) => c.durationLocked), 'and its lock is stored').toBe(true);
    await m.shot('fe01-both-kept', info);
  });

  test('"Volver al inicio" right after an edit saves it first (FE-02)', async ({}, info) => {
    const m = j.m();
    const file = m.projectFile();
    await m.page.keyboard.press('Escape');
    await rename(m, 'FE02 antes de salir');
    await m.page.getByRole('button', { name: 'Volver al inicio' }).click();
    await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeVisible({ timeout: 30000 });
    await expect.poll(() => onDisk(file).name, { message: 'the rename reached the file', timeout: 15000 }).toBe('FE02 antes de salir');
    await m.shot('fe02-home', info);
    await m.openProject(file);
  });

  test('an edit still on its way when photos are added keeps the edit and the photos (FE-03)', async ({}, info) => {
    const m = j.m();
    await m.page.keyboard.press('Escape');
    const before = await m.tiles().count();
    await m.setDialogs({ pick: m.media.extraPhotos.slice(0, 1) });
    // the rename has not been saved yet when the photos are asked for (while they are added, the notice over the window lets nothing else start)
    await rename(m, 'FE03 mientras añade');
    await m.page.getByRole('button', { name: 'Añadir fotos o vídeos' }).click();
    await expect(m.page.getByText(/Añadida a la película/).first()).toBeVisible({ timeout: 90000 });
    await m.settle();
    await expect.poll(() => m.tiles().count(), { timeout: 30000 }).toBe(before + 1);
    await expect.poll(() => m.project().name, { message: 'the rename made just before the long operation is kept', timeout: 20000 }).toBe('FE03 mientras añade');
    expect(m.visualTrack().length, 'and the photo is in the saved project').toBeGreaterThanOrEqual(before + 1);
    await expect(titleButton(m)).toContainText('FE03 mientras añade');
    await m.shot('fe03-both-kept', info);
  });

  test('"Variar las transiciones" is a real, undoable change (FE-09)', async () => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Ajustes' }).click();
    await page.waitForTimeout(500);
    const names = () => m.visualTrack().map((c: any) => c.transition?.name ?? '').join(',');
    const before = names();
    await page.getByRole('button', { name: 'Variar las transiciones' }).click();
    await m.settle();
    await expect.poll(names, { timeout: 15000 }).not.toBe(before);
    // the header's button: the notice of the change before may still be there with its own «Deshacer»
    await expect(page.getByRole('button', { name: 'Deshacer' }).first()).toBeEnabled();
    await page.keyboard.press('Escape');
    await page.keyboard.press('Control+z');
    await m.settle();
    await expect.poll(names, { message: 'undo brings the transitions back', timeout: 15000 }).toBe(before);
  });

  test('single-key shortcuts leave a focused select alone (FE-08)', async () => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    const scenes = await m.tiles().count();
    await page.getByRole('button', { name: 'Sonido', exact: true }).click();
    await page.getByRole('radio', { name: 'Mezcla', exact: true }).click();
    // a native select of the mix panel (the sound preset of the song)
    const select = page.getByRole('combobox', { name: 'Ajuste rápido del sonido' }).first();
    await select.focus();
    await m.seek(3, 300);
    const t0 = await m.time();
    await page.keyboard.press('s');
    await page.keyboard.press('ArrowRight');
    await page.waitForTimeout(800);
    await expect(page.getByText('Aquí no se puede dividir')).toHaveCount(0);
    expect(await m.tiles().count(), 'S did not split a scene').toBe(scenes);
    expect(Math.abs((await m.time()) - t0), 'the arrow did not jump the playhead 5 s').toBeLessThan(1);
    // the arrow may have changed the preset in the select itself: that is its own edit
    await m.settle();
    await page.getByRole('button', { name: 'Sonido', exact: true }).click();
  });

  test('a double click on "Empezar a grabar" never leaves the microphone open (FE-07)', async () => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await page.evaluate(() => {
      const w = window as any;
      w.__streams = [];
      const original = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices);
      navigator.mediaDevices.getUserMedia = async (c) => {
        const s = await original(c);
        w.__streams.push(s);
        return s;
      };
    });
    await page.getByRole('button', { name: 'Sonido', exact: true }).click();
    await page.getByRole('radio', { name: 'Voz', exact: true }).click();
    await page.getByRole('button', { name: 'Empezar a grabar' }).dblclick();
    const stop = page.getByRole('button', { name: 'Parar la grabación' });
    if (await stop.waitFor({ timeout: 8000 }).then(() => true, () => false)) {
      await page.waitForTimeout(600);
      await stop.click();
      await page.getByRole('textbox', { name: 'Nombre del sonido' }).waitFor({ timeout: 60000 });
      await m.settle();
      await page.getByRole('button', { name: 'Volver al panel de sonido' }).click();
    } else if (await page.getByRole('button', { name: 'Cancelar' }).isVisible()) {
      await page.getByRole('button', { name: 'Cancelar' }).click();
    }
    await expect
      .poll(() => page.evaluate(() => ((window as any).__streams as MediaStream[]).flatMap((s) => s.getTracks()).filter((t) => t.readyState === 'live').length), { message: 'no microphone track is left open', timeout: 10000 })
      .toBe(0);
    expect(await page.evaluate(() => (window as any).__streams.length), 'one press opens the microphone once').toBeLessThanOrEqual(1);
    await page.getByRole('button', { name: 'Sonido', exact: true }).click();
  });

  test('Ctrl+S only says "Guardado" when it really saved (FE-11)', async () => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    const file = m.projectFile();
    const dir = path.dirname(file);
    const toasts = page.locator('[data-sonner-toast]');
    try {
      chmodSync(file, 0o444);
      chmodSync(dir, 0o555);
      await page.keyboard.press('Control+s');
      await expect(toasts.filter({ hasText: 'No se ha podido guardar' }).first()).toBeVisible({ timeout: 20000 });
      await expect(toasts.filter({ hasText: /^Guardado$/ })).toHaveCount(0);
      await expect(toasts.filter({ hasText: 'No hay permiso para escribir en esa carpeta.' }).first(), 'the reason is in plain Spanish').toBeVisible();
    } finally {
      chmodSync(dir, 0o755);
      chmodSync(file, 0o644);
    }
    await page.waitForTimeout(500);
    await page.keyboard.press('Control+s');
    await expect(toasts.filter({ hasText: /^Guardado$/ }).first()).toBeVisible({ timeout: 20000 });
  });

  test('the main process refuses writes the user did not choose, and muninn-file:// stays in the cache (SE-1, SE-4)', async () => {
    const m = j.m();
    const evil = path.join(m.dir, 'not-chosen.muninn.json');
    const refused = await m.page.evaluate(async (target) => {
      try {
        await window.muninn.call('project.save', { path: target, project: { name: 'x' } }, 990001);
        return 'saved';
      } catch (e) {
        return String(e);
      }
    }, evil);
    expect(refused).toMatch(/no puede guardar en|can’t save to/);
    expect(existsSync(evil)).toBe(false);
    // A photo inside the cache loads; the same photo outside it, reached through a symbolic link inside the cache, does not.
    // (The page's CSP blocks fetch() to the scheme, so the check is what an <img> gets, as the app itself loads them.)
    const linkDir = path.join(cacheDir(), 'e2e-guard');
    rmSync(linkDir, { recursive: true, force: true });
    mkdirSync(linkDir, { recursive: true });
    const photo = m.media.extraPhotos[0]!;
    const outside = path.join(m.dir, 'outside.jpg');
    copyFileSync(photo, outside);
    copyFileSync(photo, path.join(linkDir, 'inside.jpg'));
    symlinkSync(outside, path.join(linkDir, 'link.jpg'));
    const loads = (p: string) =>
      m.page.evaluate(
        (u) =>
          new Promise<boolean>((resolve) => {
            const img = new Image();
            img.onload = () => resolve(true);
            img.onerror = () => resolve(false);
            img.src = u;
          }),
        'muninn-file://local' + encodeURI(p),
      );
    expect(await loads(path.join(linkDir, 'inside.jpg')), 'a photo of the cache').toBe(true);
    expect(await loads(path.join(linkDir, 'link.jpg')), 'a link out of the cache').toBe(false);
    expect(await loads(linkDir), 'a folder').toBe(false);
    expect(await m.page.evaluate(() => new Promise<boolean>((resolve) => { const img = new Image(); img.onload = () => resolve(true); img.onerror = () => resolve(false); img.src = 'muninn-file://local/%E0%A4%A'; })), 'a malformed address').toBe(false);
    rmSync(linkDir, { recursive: true, force: true });
    // The refused loads above are what this test asks for: their "404" console lines are not problems of the app.
    const kept = m.problems.filter((p) => !/status of 404|e2e-guard|%E0%A4%A/.test(p));
    m.problems.splice(0, m.problems.length, ...kept);
  });

  test('the name of what draws is known: the page may ask for it under its Content Security Policy (R1-1)', async () => {
    // the very script of the main process: a worker that does not start answers '', and that looks like «software» on a computer without a card
    const name = await j.m().app.evaluate(({ BrowserWindow }, script) => BrowserWindow.getAllWindows()[0].webContents.executeJavaScript(script), WEBGL_RENDERER_SCRIPT);
    expect(name).not.toBe('');
  });

  test('the preview comes back after the graphics card drops it (FE-04)', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    const lose = () =>
      page.evaluate(() => {
        const canvas = document.querySelector('canvas[aria-label="Vista previa de la película"]') as HTMLCanvasElement;
        (canvas.getContext('webgl2') as WebGL2RenderingContext).getExtension('WEBGL_lose_context')!.loseContext();
      });
    const alive = () =>
      page.evaluate(() => {
        const canvas = document.querySelector('canvas[aria-label="Vista previa de la película"]') as HTMLCanvasElement | null;
        const gl = canvas?.getContext('webgl2') as WebGL2RenderingContext | null;
        return !!gl && !gl.isContextLost() && (window.__muninn?.stats() as any)?.framesDrawn > 0;
      });
    await lose();
    await expect.poll(alive, { message: 'a new preview draws again', timeout: 15000 }).toBe(true);
    await expect(page.getByTestId('preview-problem')).toHaveCount(0, { timeout: 10000 });
    // dropped again straight away: no endless loop, a message with a way to try again
    await lose();
    await expect(page.getByRole('button', { name: 'Volver a intentarlo' })).toBeVisible({ timeout: 10000 });
    // the last way out is offered too (not pressed here: it would close the app)
    await expect(page.getByTestId('preview-problem').getByRole('button', { name: 'Reiniciar Muninn' })).toBeEnabled();
    await m.shot('fe04-retry', info);
    await page.getByRole('button', { name: 'Volver a intentarlo' }).click();
    await expect.poll(alive, { message: 'Volver a intentarlo brings it back', timeout: 15000 }).toBe(true);
    await expect(page.getByTestId('preview-problem')).toHaveCount(0);
    // The context loss is what this test does on purpose: its GL warnings are not problems of the app.
    const kept = m.problems.filter((p) => !/CONTEXT_LOST|context lost/i.test(p));
    m.problems.splice(0, m.problems.length, ...kept);
  });

  test('a second project opened while the first is loading wins (FE-06)', async () => {
    const m = j.m();
    const file = m.projectFile();
    const second = path.join(m.projectsDir, 'second.muninn.json');
    const data = onDisk(file);
    data.name = 'SECOND-PROJECT';
    writeFileSync(second, JSON.stringify(data));
    // the first one can end loading at the very moment the second is asked for: several rounds, because that moment lasts a few milliseconds
    for (let round = 0; round < 8; round++) {
      await m.setDialogs({ project: file });
      const asked = await m.timesAsked();
      await m.page.keyboard.press('Control+o');
      // the first one is on its way as soon as its file is chosen (a quick opening shows no notice: there is nothing on screen to wait for)
      await expect.poll(() => m.timesAsked(), { timeout: 15000, intervals: [10] }).toBe(asked + 1);
      await m.setDialogs({ project: second });
      // while the notice of the last save is up the window takes no keys: press until the second is asked for
      await expect(async () => {
        if ((await m.timesAsked()) < asked + 2) {
          await m.page.keyboard.press('Control+o');
        }
        expect(await m.timesAsked()).toBeGreaterThanOrEqual(asked + 2);
      }).toPass({ timeout: 30000, intervals: [100] });
      // from the second round on the film of the round before has this name too: give the two openings time to end
      await m.page.waitForTimeout(1000);
      await m.waitEditor(240000);
      await m.settle();
      await expect(titleButton(m)).toContainText('SECOND-PROJECT', { timeout: 20000 });
    }
  });

  test('closing the window right after an edit saves it (FE-02)', async () => {
    const m = j.m();
    const file = m.projectFile();
    await m.page.keyboard.press('Escape');
    await rename(m, 'FE02 antes de cerrar');
    await m.close();
    expect(onDisk(file).name, 'the window waited for the save').toBe('FE02 antes de cerrar');
  });
});

test.describe('engine that does not start', () => {
  test('the check screen says so instead of waiting for ever (FE-05)', async ({}, info) => {
    const m = await Muninn.launch({ name: '16-robustness-noengine', env: { MUNINN_DOTNET: '/nonexistent/dotnet' } });
    try {
      await expect(m.page.getByText(/el motor de Muninn no arranca/)).toBeVisible({ timeout: 20000 });
      await expect(m.page.getByRole('button', { name: 'Comprobar de nuevo' })).toBeVisible();
      // the main process is alive (no "uncaught exception" box)
      expect(await m.app.evaluate(({ app }) => app.isReady())).toBe(true);
      await m.shot('fe05-no-engine', info);
      expect(m.problems).toEqual([]);
    } finally {
      await m.close();
    }
  });
});
