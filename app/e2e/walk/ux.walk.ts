import { test } from '@playwright/test';
import { copyFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { Muninn } from '../lib/app';
import { home, libraryDir } from '../lib/env';

/**
 * First-time journey that only takes screenshots for the UX review (no assertions): every step is tried and a failure is logged,
 * never fatal. Shots go to UX_WALK_OUT (default ~/projects/muninn-review/round1/ux-after), named like the review's `ux-shots`.
 * Media: UX_WALK_MEDIA (a folder with the trip photos), UX_WALK_EMPTY (an empty folder).
 */
const out = process.env.UX_WALK_OUT ?? path.join(home, 'projects', 'muninn-review', 'round1', 'ux-after');
const media = process.env.UX_WALK_MEDIA ?? '';
const empty = process.env.UX_WALK_EMPTY ?? '';
const songs = [path.join(libraryDir, 'music', 'kevin-macleod-carefree.mp3'), path.join(libraryDir, 'music', 'kevin-macleod-gymnopedie-no-1.mp3')];
const only = process.env.UX_WALK_ONLY ? new RegExp(process.env.UX_WALK_ONLY) : null;
const log: string[] = [];

test('ux walk', async () => {
  test.setTimeout(3 * 60 * 60 * 1000);
  mkdirSync(out, { recursive: true });
  const m = await Muninn.launch({ name: 'ux-walk', firstRun: true });
  const page = m.page;

  const shot = async (name: string): Promise<void> => {
    const file = await m.shot(name);
    copyFileSync(file, path.join(out, `${name}.png`));
  };
  const both = async (name: string, sizes: [number, number][] = [[1280, 720]]): Promise<void> => {
    for (const [w, h] of sizes) {
      for (const t of ['light', 'dark'] as const) {
        await m.size(w, h);
        await m.theme(t);
        await page.waitForTimeout(350);
        await shot(`${name}-${w}-${t}`);
      }
    }
    await m.size(1280, 720);
    await m.theme('light');
  };
  const step = async (name: string, fn: () => Promise<void>): Promise<void> => {
    if (only && !only.test(name)) {
      return;
    }
    try {
      await fn();
      log.push(`ok   ${name}`);
    } catch (e) {
      log.push(`FAIL ${name}: ${String(e).split('\n')[0]}`);
      await shot(`FAIL-${name}`).catch(() => undefined);
      await page.keyboard.press('Escape').catch(() => undefined);
    }
  };
  const btn = (name: string | RegExp) => page.getByRole('button', { name, exact: typeof name === 'string' }).first();
  const esc = async (): Promise<void> => {
    await page.keyboard.press('Escape');
    await page.waitForTimeout(400);
  };
  const tile = (i: number) => m.tiles().nth(i);

  // ---------- check and start ----------
  await step('01-check', async () => {
    await page.getByRole('button', { name: 'Empezar' }).waitFor({ timeout: 30000 });
    await both('01-check');
    await page.getByRole('button', { name: 'Empezar' }).click();
  });
  await step('02-start-empty', async () => {
    await page.waitForTimeout(800);
    await both('02-start-empty', [[1280, 720], [1920, 1080]]);
  });
  await step('40-start-empty-folder', async () => {
    await m.setDialogs({ folder: empty });
    await page.getByRole('button', { name: /carpeta de fotos/ }).first().click();
    await page.waitForTimeout(1500);
    await both('40-start-empty-folder');
  });
  await step('03-start-folder', async () => {
    await m.setDialogs({ folder: media, songs });
    await page.getByRole('button', { name: /carpeta de fotos/ }).first().click();
    await page.waitForTimeout(4000);
    await both('03-start-folder');
  });
  await step('41-start-music-library', async () => {
    await page.getByRole('radio', { name: 'Música de Muninn' }).click();
    await page.waitForTimeout(1500);
    await both('41-start-music-library', [[1280, 720], [1920, 1080]]);
  });
  await step('41b-start-no-music', async () => {
    await page.getByRole('radio', { name: 'Sin música' }).click();
    await page.waitForTimeout(600);
    await both('41b-start-no-music');
  });
  await step('04-start-ready', async () => {
    await page.getByRole('radio', { name: 'Mis canciones' }).click();
    await page.getByText('Arrastra tus canciones aquí').click();
    await page.waitForTimeout(2500);
    await both('04-start-ready', [[1280, 720], [1366, 768], [1920, 1080]]);
  });
  await step('05-start-settings', async () => {
    await btn('Ajustes').click();
    await page.waitForTimeout(600);
    await both('05-start-settings');
    await esc();
  });

  // ---------- create, premiere ----------
  await step('06-create', async () => {
    await page.getByRole('button', { name: /Crear película/ }).click();
    for (let i = 0; i < 4; i++) {
      await page.waitForTimeout(i === 0 ? 1500 : 6000);
      await shot(`06-loading-${i}-1280-light`);
    }
    await page.getByLabel('Vista previa de la película').waitFor({ timeout: 900000 }).catch(() => undefined);
    await page.waitForTimeout(2500);
    await shot('42-premiere-1280-light');
    await m.theme('dark');
    await page.waitForTimeout(3000);
    await shot('42-premiere-1280-dark');
    await m.size(1920, 1080);
    await page.waitForTimeout(1200);
    await shot('42-premiere-1920-dark');
    await m.size(1280, 720);
    await m.theme('light');
    await page.keyboard.press('Space').catch(() => undefined);
    await page.waitForTimeout(1200);
    await shot('42b-premiere-paused-1280-light');
    const retouch = btn(/Retocar/);
    if ((await retouch.count()) > 0) {
      await retouch.click();
    } else {
      await esc();
    }
    await m.settle();
  });

  // ---------- editor ----------
  await step('07-editor', async () => {
    await page.waitForTimeout(1500);
    await both('07-editor', [[1280, 720], [1920, 1080]]);
    await m.size(1100, 640);
    await shot('07-editor-1100-light');
    await m.size(1280, 720);
  });
  await step('08-inspector-photo', async () => {
    await tile(3).click();
    await page.waitForTimeout(1200);
    await both('08-inspector-photo');
    for (const tab of ['Aspecto', 'Más']) {
      const t = page.getByRole('tab', { name: tab, exact: true });
      if ((await t.count()) > 0) {
        await t.first().click();
        await page.waitForTimeout(700);
        await shot(`08-inspector-photo-${tab === 'Más' ? 'mas' : 'aspecto'}-1280-light`);
      }
    }
    const basic = page.getByRole('tab', { name: 'Básico', exact: true });
    if ((await basic.count()) > 0) {
      await basic.first().click();
    }
    await esc();
  });
  await step('09-inspector-video', async () => {
    await page.evaluate(() => {
      const list = document.querySelector('[aria-label="Escenas de la película"]');
      if (list) {
        list.scrollLeft = list.scrollWidth;
      }
    });
    await page.waitForTimeout(900);
    await page.locator('[aria-label^="Escena "][aria-label*="vídeo"]').last().click();
    await page.waitForTimeout(1200);
    await both('09-inspector-video');
    await esc();
  });
  await step('10-transition-picker', async () => {
    await m.chips().nth(2).hover();
    await page.waitForTimeout(900);
    await shot('10a-transition-hover-1280-light');
    await m.chips().nth(2).click();
    await page.waitForTimeout(1200);
    await both('10-transition-picker');
    await esc();
  });
  await step('11-inspector-intro', async () => {
    await page.evaluate(() => {
      const list = document.querySelector('[aria-label="Escenas de la película"]');
      if (list) {
        list.scrollLeft = 0;
      }
    });
    await page.waitForTimeout(600);
    await page.getByLabel('Portada con el título y la fecha').click();
    await page.waitForTimeout(1200);
    await both('11-inspector-intro');
    await esc();
  });
  await step('12-settings', async () => {
    await btn('Ajustes').click();
    await page.waitForTimeout(1000);
    await both('12-settings');
    await esc();
  });
  await step('13-add-menu', async () => {
    await btn('Añadir').click();
    await page.waitForTimeout(700);
    await both('13-add-menu');
    await esc();
    await page.waitForTimeout(600);
    await shot('13b-add-menu-closed-1280-light');
  });
  await step('14-photos-drawer', async () => {
    await btn(/^Fotos|^Fuera/).click();
    await page.waitForTimeout(1500);
    await both('14-photos-drawer');
    const search = page.getByRole('searchbox').or(page.getByRole('textbox', { name: /Buscar/ })).first();
    await search.fill('playa');
    await page.waitForTimeout(3500);
    await shot('14b-photos-search-1280-light');
    await search.fill('zzzz nada');
    await page.waitForTimeout(2500);
    await shot('14c-photos-search-empty-1280-light');
    await esc();
  });
  await step('15-sound', async () => {
    await btn('Sonido').click();
    await page.waitForTimeout(1000);
    for (const tab of ['Voz', 'Sonidos', 'Subtítulos', 'Mezcla']) {
      const t = page.getByRole('tab', { name: tab, exact: true }).or(page.getByRole('radio', { name: tab, exact: true })).first();
      if ((await t.count()) > 0) {
        await t.click();
        await page.waitForTimeout(900);
        await shot(`15-sound-${tab}-1280-light`);
      }
    }
    await m.theme('dark');
    await shot('15-sound-Mezcla-1280-dark');
    await m.theme('light');
    await btn('Sonido').click();
    await page.waitForTimeout(500);
  });
  await step('16-timeline', async () => {
    await page.getByRole('tab', { name: 'Línea de tiempo' }).click();
    await page.waitForTimeout(1500);
    await both('16-timeline', [[1280, 720], [1920, 1080]]);
    await page.getByRole('tab', { name: 'Guion gráfico' }).click();
    await page.waitForTimeout(800);
  });

  // ---------- add things ----------
  await step('22-map', async () => {
    await m.addMenu(/Mapa/);
    await page.waitForTimeout(4000);
    await m.settle();
    await shot('22-map-added-1280-light');
    await page.waitForTimeout(1500);
    await both('22-map-inspector');
    await esc();
  });
  await step('23-text', async () => {
    await m.addMenu(/Texto/);
    await page.waitForTimeout(1000);
    await shot('23-text-picker-1280-light');
    await page.locator('[role="dialog"] button, [data-template] , [aria-label^="Plantilla"]').first().click().catch(() => undefined);
    const tpl = page.getByRole('button', { name: /Título|Rótulo|Plantilla/ }).first();
    if ((await tpl.count()) > 0) {
      await tpl.click().catch(() => undefined);
    }
    await page.waitForTimeout(1800);
    await both('23-text-edit');
    await esc();
  });
  await step('24-sticker', async () => {
    await m.addMenu(/Pegatina/);
    await page.waitForTimeout(1200);
    await shot('24-sticker-1280-light');
    await esc();
  });
  await step('25-pip', async () => {
    await m.addMenu(/encima/);
    await page.waitForTimeout(1200);
    await shot('25-pip-1280-light');
    await esc();
  });
  await step('26-collage', async () => {
    await tile(4).click();
    await page.waitForTimeout(600);
    await m.addMenu(/Collage/);
    await page.waitForTimeout(1200);
    await shot('26-collage-1280-light');
    const make = page.getByRole('button', { name: /Dos fotos, lado a lado/ }).first();
    if ((await make.count()) > 0) {
      await make.click();
      await page.waitForTimeout(2500);
      await m.settle();
      await shot('26-collage-made-1280-light');
    }
    await esc();
  });
  await step('27-blur', async () => {
    await tile(5).click();
    await page.waitForTimeout(600);
    await m.addMenu(/Difuminar/);
    await page.waitForTimeout(1500);
    await both('27-blur');
    await esc();
  });
  await step('29-delete-toast', async () => {
    await tile(6).click();
    await page.waitForTimeout(500);
    await page.keyboard.press('Delete');
    await page.waitForTimeout(900);
    await shot('29-delete-toast-1280-light');
    await page.keyboard.press('Control+z');
    await page.waitForTimeout(1200);
    await shot('29b-after-undo-1280-light');
    await esc();
  });
  await step('43-fullscreen', async () => {
    await page.getByLabel('Vista previa de la película').click({ position: { x: 5, y: 5 } }).catch(() => undefined);
    await page.keyboard.press('Space');
    await page.keyboard.press('f');
    await page.waitForTimeout(2000);
    await shot('43-fullscreen-1280-dark');
    await page.keyboard.press('Escape');
    await page.keyboard.press('Space');
    await page.waitForTimeout(800);
  });
  await step('44-shortcuts', async () => {
    await page.keyboard.press('Shift+?');
    await page.waitForTimeout(900);
    await shot('44-shortcuts-1280-light');
    await esc();
  });

  // ---------- export ----------
  await step('17-export', async () => {
    await btn('Exportar').click();
    await page.waitForTimeout(1200);
    await page.getByRole('tab', { name: 'Vídeo MP4', exact: true }).or(page.getByRole('radio', { name: 'Vídeo MP4', exact: true })).first().click();
    await page.waitForTimeout(500);
    await both('17-export-mp4');
    for (const tab of ['Blu-ray', 'DVD', 'Más']) {
      const t = page.getByRole('tab', { name: tab, exact: true }).or(page.getByRole('radio', { name: tab, exact: true })).first();
      if ((await t.count()) > 0) {
        await t.click();
        await page.waitForTimeout(900);
        await shot(`17-export-${tab}-1280-light`);
      }
    }
    await esc();
  });
  await step('39-mp4-done', async () => {
    const dir = path.join(m.dir, 'exports');
    await m.saveTo(dir, { prefix: 'walk-' });
    await btn('Exportar').click();
    await page.waitForTimeout(1000);
    await page.getByRole('tab', { name: 'Vídeo MP4', exact: true }).or(page.getByRole('radio', { name: 'Vídeo MP4', exact: true })).first().click();
    await page.waitForTimeout(500);
    const go = page.getByRole('button', { name: /Guardar película|Elegir dónde guardar|Crear el vídeo/ }).first();
    await go.click();
    await page.waitForTimeout(8000);
    await shot('38-mp4-progress-1280-light');
    await page.getByText(/película está lista/i).first().waitFor({ timeout: 1500000 });
    await page.waitForTimeout(1800);
    await both('39-mp4-done');
    await esc();
  });
  await step('18-menu-editor', async () => {
    await btn('Exportar').click();
    await page.waitForTimeout(900);
    await page.getByRole('tab', { name: 'Blu-ray', exact: true }).or(page.getByRole('radio', { name: 'Blu-ray', exact: true })).first().click();
    await page.waitForTimeout(800);
    const next = page.getByRole('button', { name: /menú|Siguiente|Continuar/i }).first();
    await next.click();
    await page.waitForTimeout(2500);
    await both('18-menu-editor', [[1280, 720], [1920, 1080]]);
    const boda = page.getByRole('button', { name: /Boda/ }).or(page.getByRole('radio', { name: /Boda/ })).first();
    if ((await boda.count()) > 0) {
      await boda.click();
      await page.waitForTimeout(1500);
      await m.size(1920, 1080);
      await shot('18-menu-boda-1920-light');
      await m.size(1280, 720);
    }
    const cine = page.getByRole('button', { name: /^Cine/ }).or(page.getByRole('radio', { name: /^Cine/ })).first();
    if ((await cine.count()) > 0) {
      await cine.click();
      await page.waitForTimeout(1200);
    }
    await m.saveTo(path.join(m.dir, 'discs'), { prefix: 'walk-' });
    await page.getByRole('button', { name: /Crear el disco/ }).click();
    await page.waitForTimeout(6000);
    await shot('19-disc-progress-1280-light');
    await page.getByText(/disco está listo/i).first().waitFor({ timeout: 1800000 });
    await page.waitForTimeout(1500);
    await both('19-disc-done');
    const burn = page.getByRole('button', { name: /Grabar en disco/ }).first();
    if ((await burn.count()) > 0) {
      await burn.click();
      await page.waitForTimeout(2500);
      await both('20-burn');
    }
    await esc();
  });

  // ---------- home with recents ----------
  await step('32-start-recents', async () => {
    await btn('Volver al inicio').click();
    await page.waitForTimeout(2500);
    await both('32-start-recents', [[1280, 720], [1920, 1080]]);
  });

  console.log(log.join('\n'));
  await m.close();
});
