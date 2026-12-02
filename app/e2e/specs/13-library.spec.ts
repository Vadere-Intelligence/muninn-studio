import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { copyFileSync, existsSync, mkdirSync, readdirSync } from 'node:fs';
import path from 'node:path';
import { journey, type Muninn } from '../lib/app';

/**
 * Library (watched folders, search, stars, tags, albums, «Nueva película») and import from a camera (a fake one: MUNINN_FAKE_CAMERA is a folder
 * that pretends to be a mounted card). The library and the import folder of the spec are its own (see lib/app.ts).
 */
const cameraRoot = (m: Muninn): string => path.join(m.dir, 'camera');
const j = journey({ name: '13-library', env: { MUNINN_FAKE_CAMERA: '' } }, async (m) => {
  // the fake card: four of the trip photos (so their dates and places are real) under DCIM, like a camera writes them
  const card = path.join(cameraRoot(m), 'DCIM', '100TEST');
  mkdirSync(card, { recursive: true });
  for (const f of ['trip_00.jpg', 'trip_05.jpg', 'trip_10.jpg', 'trip_15.jpg']) {
    copyFileSync(path.join(m.media.trip, f), path.join(card, f.replace('trip_', 'IMG_')));
  }
});

/** Review screenshots go to out/review/lot6g when E2E_REVIEW_DIR is set. */
function keep(file: string, name: string): void {
  const dir = process.env.E2E_REVIEW_DIR;
  if (dir) {
    mkdirSync(dir, { recursive: true });
    copyFileSync(file, path.join(dir, name));
  }
}

const cells = (page: Page) => page.getByTestId('library-cell');
const count = (page: Page) => page.getByTestId('library-count');
/** How many results the library reports (the grid only mounts the cells in view, so cells are not a count). */
const results = (page: Page, n: number, options?: { timeout?: number }) => expect(count(page)).toContainText(new RegExp(`(^|\\D)${n} ${n === 1 ? 'resultado' : 'resultados'}`), options);

test.describe('library', () => {
  test('the start screen leads to an inviting empty library @smoke', async ({}, info) => {
    const m = j.m();
    // the fake camera is switched on for the whole app from the first launch: the library tests do not care about it
    await m.passCheck();
    await expect(m.page.getByRole('button', { name: /Biblioteca/ })).toBeVisible();
    await expect(m.page.getByRole('button', { name: /Importar/ })).toBeVisible();
    await m.page.getByRole('button', { name: /Biblioteca/ }).click();
    await expect(m.page.getByRole('heading', { name: 'Tus fotos, siempre a mano' })).toBeVisible();
    await expect(m.page.getByRole('button', { name: /Añadir una carpeta/ }).first()).toBeVisible();
    await m.shot('library-empty', info);
    keep(await m.shot('library-empty-1280', info), 'library-empty-dark-1280x720.png');
  });

  test('add a folder: every photo appears, in the grid, with dates and places', async ({}, info) => {
    const m = j.m();
    await m.setDialogs({ folder: m.media.trip });
    await m.page.getByRole('button', { name: /Añadir una carpeta/ }).first().click();
    await results(m.page, 16, { timeout: 60000 });
    await results(m.page, 16);
    // the library works in the background until the dates, places and (with models) the faces are in
    await expect(m.page.getByRole('status').filter({ hasText: /Mirando|Leyendo|Aprendiendo|Agrupando/ })).toHaveCount(0, { timeout: 240000 });
    await m.shot('library-trip', info);
    // the folder is listed on the left with its count
    await expect(m.page.getByRole('button', { name: 'Carpeta trip', exact: true })).toContainText('16');
  });

  test('search by date and place narrows the grid (and says what it understood)', async ({}, info) => {
    const m = j.m();
    const search = m.page.getByRole('textbox', { name: 'Buscar en la biblioteca' });
    await search.fill('agosto 2026');
    await expect(count(m.page)).toContainText('16 resultados');
    await expect(m.page.getByText(/He entendido: .*agosto/)).toBeVisible();
    // «Madrid» only works when the offline place data (GeoNames) is installed
    await search.fill('Madrid');
    await m.page.waitForTimeout(900);
    const text = (await count(m.page).textContent()) ?? '';
    const found = Number(text.match(/(\d+)/)?.[1] ?? '0');
    test.skip(found === 16, 'no GeoNames data here: places are not known');
    expect(found).toBeGreaterThan(0);
    expect(found).toBeLessThan(16);
    await m.shot('library-search-madrid', info);
    await search.fill('zzzz qqqq 1999');
    await expect(m.page.getByTestId('library-no-results')).toBeVisible();
    await m.shot('library-no-results', info);
    await m.page.getByRole('button', { name: 'Quitar los filtros' }).click();
    await results(m.page, 16);
  });

  test('stars and tags of a photo are kept, and filter the grid', async ({}, info) => {
    const m = j.m();
    await cells(m.page).first().click();
    const panel = m.page.getByTestId('library-detail');
    await expect(panel).toBeVisible();
    await panel.getByRole('button', { name: '4 estrellas' }).click();
    const tags = panel.getByLabel('Añadir etiquetas');
    await tags.fill('viaje, verano');
    await tags.press('Enter');
    await expect(panel.getByText('verano', { exact: true })).toBeVisible();
    await m.shot('library-detail', info);
    // from the filter bar: at least four stars
    await m.page.getByRole('group', { name: 'Estrellas mínimas' }).getByRole('button', { name: '4 estrellas' }).click();
    await results(m.page, 1);
    await m.page.getByRole('button', { name: 'Quitar filtros' }).click();
    await results(m.page, 16);
    // from the tag chip on the left
    await m.page.getByRole('navigation', { name: 'Biblioteca' }).getByRole('button', { name: /^viaje/ }).click();
    await results(m.page, 1);
    await m.page.getByRole('button', { name: 'Quitar filtros' }).click();
    // they are in the database: the detail is read again from the server
    await cells(m.page).first().click();
    await cells(m.page).first().click();
    await expect(m.page.getByTestId('library-detail').getByText('viaje', { exact: true })).toBeVisible();
  });

  test('select a range, make an album of it, and a smart album of a search', async ({}, info) => {
    const m = j.m();
    await m.page.keyboard.press('Escape');
    await cells(m.page).nth(0).click();
    await cells(m.page).nth(3).click({ modifiers: ['Shift'] });
    const panel = m.page.getByTestId('library-detail');
    await expect(panel.getByRole('heading', { name: '4 seleccionadas' })).toBeVisible();
    await panel.getByRole('combobox', { name: 'Añadir a un álbum' }).selectOption('new');
    const dialog = m.page.getByRole('dialog', { name: 'Nombre del álbum nuevo' });
    await dialog.getByRole('textbox').fill('Primer día');
    await dialog.getByRole('button', { name: 'Crear' }).click();
    const album = m.page.getByRole('button', { name: 'Álbum Primer día', exact: true });
    await expect(album).toContainText('4');
    await album.click();
    await results(m.page, 4);
    await m.shot('library-album', info);
    await album.click();
    // a smart album keeps a search and fills itself
    await m.page.getByRole('textbox', { name: 'Buscar en la biblioteca' }).fill('agosto');
    await expect(count(m.page)).toContainText('16 resultados');
    await m.page.getByRole('button', { name: 'Guardar como álbum inteligente' }).click();
    const smart = m.page.getByRole('dialog', { name: 'Nombre del álbum inteligente' });
    await smart.getByRole('textbox').fill('Todo agosto');
    await smart.getByRole('button', { name: 'Crear' }).click();
    await expect(m.page.getByRole('button', { name: 'Álbum Todo agosto', exact: true })).toContainText('16');
  });

  test('people: a named face is recognised (needs the face models)', async ({}, info) => {
    const m = j.m();
    const nav = m.page.getByRole('navigation', { name: 'Biblioteca' });
    const unnamed = nav.getByRole('button', { name: /^Persona Persona/ });
    test.skip((await unnamed.count()) === 0, 'no face clusters in these photos (or no models): covered by the xUnit tests');
    await unnamed.first().hover();
    await nav.getByRole('button', { name: 'Ponerle nombre' }).first().click();
    await nav.getByRole('textbox', { name: 'Nombre de la persona' }).fill('Marta');
    await nav.getByRole('textbox', { name: 'Nombre de la persona' }).press('Enter');
    await expect(nav.getByRole('button', { name: 'Persona Marta', exact: true })).toBeVisible();
    await m.shot('library-people', info);
  });

  test('«Nueva película» from a selection opens the start screen with that folder', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('button', { name: 'Álbum Primer día', exact: true }).click();
    await results(m.page, 4);
    await cells(m.page).nth(0).click();
    await cells(m.page).nth(3).click({ modifiers: ['Shift'] });
    await m.page.getByRole('button', { name: /Nueva película con 4/ }).click();
    await expect(m.page.getByRole('button', { name: 'Cambiar la carpeta de fotos' })).toBeVisible({ timeout: 20000 });
    await expect(m.page.getByText(/4 fotos y 0 vídeos|Primer día/).first()).toBeVisible();
    await m.page.waitForTimeout(1200);
    keep(await m.shot('library-new-film-start', info), 'library-new-film-start-1280x720.png');
    await m.setDialogs({ songs: m.media.songs });
    await m.page.getByRole('radio', { name: 'Mis canciones' }).click();
    await m.page.getByText('Arrastra tus canciones aquí').click();
    await m.page.waitForTimeout(1500);
    await m.page.getByRole('button', { name: /Crear película/ }).click();
    await m.waitEditor(900000);
    await m.settle();
    expect(await m.tiles().count(), 'the film is made of the selected photos').toBeGreaterThan(0);
    expect(await m.tiles().count()).toBeLessThanOrEqual(5);
    // back to the library through the start screen
    await m.page.getByRole('button', { name: /Inicio|Volver/ }).first().click().catch(() => undefined);
  });
});

test.describe('import', () => {
  test('a fake camera shows what is new, copies it into a dated folder and skips what it has already copied', async ({}, info) => {
    const m = j.m();
    await m.app.close();
    // the fake card must be mounted from the start of the process: relaunch with the variable set
    const { Muninn } = await import('../lib/app');
    const again = await Muninn.launch({ name: '13-library', env: { MUNINN_FAKE_CAMERA: cameraRoot(m) } });
    try {
      await again.passCheck();
      await again.page.getByRole('button', { name: /Importar/ }).click();
      await expect(again.page.getByRole('heading', { name: 'Importar de la cámara o el móvil' })).toBeVisible();
      const device = again.page.getByTestId('import-device');
      await expect(device).toContainText('Cámara de prueba');
      await expect(device).toContainText('4 archivos nuevos');
      await again.page.waitForTimeout(2500);
      await again.shot('import-device', info);
      keep(await again.shot('import-device-1280', info), 'import-device-dark-1280x720.png');
      await device.getByRole('button', { name: /Importar 4/ }).click();
      await expect(again.page.getByTestId('import-done')).toContainText('4 archivos copiados', { timeout: 60000 });
      await again.shot('import-done', info);
      const dated = readdirSync(path.join(again.dir, 'imported'));
      expect(dated, 'one dated folder').toHaveLength(1);
      expect(dated[0]).toMatch(/^\d{4}-\d{2}-\d{2}$/);
      expect(readdirSync(path.join(again.dir, 'imported', dated[0]!)).sort()).toEqual(['IMG_00.jpg', 'IMG_05.jpg', 'IMG_10.jpg', 'IMG_15.jpg']);
      // the card is untouched, and a second look finds nothing new
      expect(existsSync(path.join(cameraRoot(again), 'DCIM', '100TEST', 'IMG_00.jpg'))).toBe(true);
      await expect(device).toContainText('Todo importado ya', { timeout: 20000 });
      await expect(device.getByRole('button', { name: 'Nada nuevo' })).toBeDisabled();
      // the destination is watched from the library now
      await again.page.getByRole('button', { name: /Biblioteca/ }).click();
      await results(again.page, 20, { timeout: 120000 });
      await again.shot('library-after-import', info);
      // the scanner: either SANE is there or the card says how to get it
      await again.page.getByRole('button', { name: /Importar de cámara/ }).click();
      await expect(again.page.getByRole('region', { name: 'Escáner' })).toContainText(/SANE|escáner/i, { timeout: 60000 });
      await again.shot('import-scanner', info);
    } finally {
      await again.close();
    }
  });

  test('no camera: the screen explains how to connect one', async ({}, info) => {
    const empty = await (await import('../lib/app')).Muninn.launch({ name: '13-library-nocam', env: { MUNINN_FAKE_CAMERA: '' } });
    try {
      await empty.passCheck();
      await empty.page.getByRole('button', { name: /Importar/ }).click();
      await expect(empty.page.getByTestId('import-empty')).toContainText('Transferir archivos');
      await expect(empty.page.getByRole('region', { name: 'Escáner' })).toBeVisible({ timeout: 60000 });
      await empty.shot('import-empty', info);
      keep(await empty.shot('import-empty-1280', info), 'import-empty-dark-1280x720.png');
    } finally {
      await empty.close();
    }
  });
});

test.describe('layout', () => {
  test('library and import fit 1280x720 and 1920x1080, dark and light', async ({}, info) => {
    const m = await (await import('../lib/app')).Muninn.launch({ name: '13-library-layout', env: { MUNINN_FAKE_CAMERA: '' } });
    try {
      await m.passCheck();
      await m.page.getByRole('button', { name: /Biblioteca/ }).click();
      await m.setDialogs({ folder: m.media.trip });
      await m.page.getByRole('button', { name: /Añadir una carpeta/ }).first().click();
      await results(m.page, 16, { timeout: 60000 });
      await expect(m.page.getByRole('status').filter({ hasText: /Mirando|Leyendo|Aprendiendo|Agrupando/ })).toHaveCount(0, { timeout: 240000 });
      await cells(m.page).nth(2).click();
      await cells(m.page).nth(5).click({ modifiers: ['Control'] });
      for (const [w, h] of [[1280, 720], [1920, 1080]] as const) {
        await m.size(w, h);
        for (const theme of ['dark', 'light'] as const) {
          await m.theme(theme);
          await m.page.waitForTimeout(600);
          const overflow = await m.page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth + 1);
          expect(overflow, `no sideways scroll at ${w}x${h} ${theme}`).toBe(false);
          keep(await m.shot(`library-${theme}-${w}`, info), `library-${theme}-${w}x${h}.png`);
        }
      }
      await m.page.getByRole('button', { name: /Importar de cámara/ }).click();
      await expect(m.page.getByTestId('import-empty')).toBeVisible();
      await expect(m.page.getByRole('region', { name: 'Escáner' })).toBeVisible({ timeout: 60000 });
      for (const [w, h] of [[1280, 720], [1920, 1080]] as const) {
        await m.size(w, h);
        for (const theme of ['dark', 'light'] as const) {
          await m.theme(theme);
          await m.page.waitForTimeout(500);
          expect(await m.page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth + 1)).toBe(false);
          keep(await m.shot(`import-${theme}-${w}`, info), `import-${theme}-${w}x${h}.png`);
        }
      }
    } finally {
      await m.close();
    }
  });
});
