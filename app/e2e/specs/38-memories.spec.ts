import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { copyFileSync, existsSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { journey, type Muninn } from '../lib/app';
import { ensureMemoriesMedia, type MemoriesMedia } from '../lib/memories-media';

/**
 * «Recuerdos»: the library proposes ready-made films. The library of the spec is made of real JPEGs with dates and GPS (see lib/memories-media.ts):
 * a trip to Lisbon, a big day, a summer and this week last year. The spec looks at the cards (dark and light, wide and narrow), tags the big day as a
 * wedding, hides one suggestion for good (a rescan does not bring it back) and starts a film from a card: the folder and the theme arrive on the
 * start screen. With E2E_REVIEW_DIR the screenshots are copied there.
 */
let media: MemoriesMedia;
const j = journey({ name: '38-memories' }, async (m) => {
  media = ensureMemoriesMedia(m.dir);
});

function keep(file: string, name: string): void {
  const dir = process.env.E2E_REVIEW_DIR;
  if (dir) {
    mkdirSync(dir, { recursive: true });
    copyFileSync(file, path.join(dir, name));
  }
}

const cards = (page: Page) => page.getByTestId('memory-card');
const card = (page: Page, title: RegExp | string) => cards(page).filter({ has: page.getByRole('heading', { name: title }) });

async function openLibrary(m: Muninn): Promise<void> {
  const library = m.page.getByRole('button', { name: /Biblioteca/ }).first();
  if ((await library.count()) > 0 && (await library.isVisible())) {
    await library.click();
  }
  await expect(m.page.getByRole('heading', { name: 'Biblioteca', exact: true })).toBeVisible({ timeout: 30000 });
}

/** The row starts folded on a short window (and a window that is still being resized counts as short): open it. */
async function unfold(m: Muninn): Promise<void> {
  const toggle = m.page.getByTestId('memories-library').getByRole('button', { name: /Mostrar los recuerdos|Ocultar los recuerdos/ });
  if ((await toggle.count()) > 0 && (await toggle.getAttribute('aria-expanded')) === 'false') {
    await toggle.click();
  }
}

async function backToStart(m: Muninn): Promise<void> {
  await m.page.getByRole('button', { name: /Volver|Inicio/ }).first().click();
  await expect(m.page.getByRole('heading', { name: /Tus fotos, hechas película/ })).toBeVisible();
}

/** The scan is over and every photo is read and analysed (asked of the server, so there is no race with the progress line). */
async function indexed(m: Muninn, items: number): Promise<void> {
  await expect
    .poll(
      async () =>
        m.page.evaluate(async () => {
          const s = (await window.muninn.call('library.status', {}, 9001)) as { counts: { items: number; pending: number; pendingAi: number }; scan: { running: boolean } };
          return `${s.counts.items}|${s.counts.pending}|${s.counts.pendingAi}|${s.scan.running}`;
        }),
      { timeout: 600000, intervals: [1000] },
    )
    .toBe(`${items}|0|0|false`);
}

test.describe('memories', () => {
  // the library looks at every photo before it answers: without the photo models that work stays waiting for them
  test.beforeEach(async ({}, info) => {
    test.skip(!(await j.m().hasPhotoModels()) && !info.title.startsWith('an empty library'), 'the photo models are not installed here: the library never finishes looking at the photos');
  });

  test('an empty library shows no section, only a soft hint on a tall start screen', async ({}, info) => {
    const m = j.m();
    await m.passCheck();
    await m.size(1920, 1080);
    await expect(m.page.getByRole('heading', { name: /Tus fotos, hechas película/ })).toBeVisible();
    await expect(m.page.getByTestId('memories-start')).toHaveCount(0);
    await expect(m.page.getByTestId('memories-library')).toHaveCount(0);
    await expect(m.page.getByTestId('memories-hint')).toBeVisible();
    await expect(m.page.getByTestId('memories-hint')).toContainText('Añade una carpeta');
    keep(await m.shot('start-empty-1920', info), 'memories-start-empty-dark-1920x1080.png');
    // a short window has no room for it
    await m.size(1280, 720);
    await expect(m.page.getByTestId('memories-hint')).toBeHidden();
    await expect(m.page.getByTestId('memories-button')).toHaveCount(0);
  });

  test('watch the folders: the library works out the suggestions', async ({}, info) => {
    const m = j.m();
    await openLibrary(m);
    await expect(m.page.getByTestId('memories-library')).toHaveCount(0);
    await m.setDialogs({ folder: media.fixed });
    await m.page.getByRole('button', { name: /Añadir una carpeta/ }).first().click();
    await indexed(m, 113);
    await m.setDialogs({ folder: media.lastYear });
    await m.page.getByRole('button', { name: /Añadir una carpeta/ }).first().click();
    await indexed(m, 131);
    await expect(m.page.getByTestId('library-count')).toContainText(/(^|\D)131 resultados/, { timeout: 60000 });
    await m.shot('library-indexed', info);
  });

  test('the library shows the cards: title, dates, counts, thumbnails, theme and reason', async ({}, info) => {
    const m = j.m();
    await m.size(1920, 1080);
    // a fresh start of the screen so the list is asked for again after the indexing
    await backToStart(m);
    await openLibrary(m);
    const section = m.page.getByTestId('memories-library');
    await expect(section).toBeVisible({ timeout: 30000 });
    await expect(section.getByRole('heading', { name: 'Recuerdos' })).toBeVisible();
    await unfold(m);
    const trip = card(m.page, /Viaje a Lisboa · mayo 2025/);
    await expect(trip, 'the trip, named with the offline place names').toBeVisible({ timeout: 30000 });
    await expect(trip).toContainText('10–14 may 2025');
    await expect(trip).toContainText('15 fotos');
    await expect(trip).toContainText(/tema Viaje/i);
    await expect(trip).toContainText(/km de casa/);
    await expect(card(m.page, 'Hace un año')).toBeVisible();
    await expect(card(m.page, /El verano de 2025/)).toBeVisible();
    // a season card is labelled with its season, not «Estación»
    await expect(card(m.page, /El verano de 2025/)).toContainText('Verano');
    await expect(card(m.page, /Un gran día · 14 de junio de 2025/)).toBeVisible();
    // 3 or 4 pictures in each card, loaded
    await expect.poll(async () => trip.locator('img').count(), { timeout: 30000 }).toBeGreaterThanOrEqual(3);
    expect(await cards(m.page).count()).toBeLessThanOrEqual(8);
    await m.shot('library-memories-dark-1920', info);
    keep(await m.shot('library-memories-dark-1920b', info), 'memories-library-dark-1920x1080.png');
    await m.theme('light');
    keep(await m.shot('library-memories-light-1920', info), 'memories-library-light-1920x1080.png');
    await m.theme('dark');
  });

  test('a narrow window keeps the row inside the window and the cards readable', async ({}, info) => {
    const m = j.m();
    for (const [w, h] of [[1280, 800], [960, 800]] as const) {
      await m.size(w, h);
      for (const theme of ['dark', 'light'] as const) {
        await m.theme(theme);
        await m.page.waitForTimeout(300);
        const overflow = await m.page.evaluate(() => ({ sw: document.documentElement.scrollWidth, cw: document.documentElement.clientWidth }));
        expect(overflow.sw, `${theme} ${w}x${h}: no horizontal page scroll`).toBeLessThanOrEqual(overflow.cw + 1);
        const first = cards(m.page).first();
        const box = (await first.boundingBox())!;
        expect(box.x, `${theme} ${w}x${h}: the first card is inside the window`).toBeGreaterThanOrEqual(0);
        expect(box.x + Math.min(box.width, 200)).toBeLessThanOrEqual(w);
        keep(await m.shot(`library-memories-${theme}-${w}x${h}`, info), `memories-library-${theme}-${w}x${h}.png`);
      }
    }
    await m.theme('dark');
  });

  test('the wedding labels: a tagged big day becomes a wedding with its theme', async ({}, info) => {
    const m = j.m();
    await m.size(1920, 1080);
    // the person tags the photos of the day; the tags come from the library, no model is needed
    await m.page.evaluate(async () => {
      const q = (await window.muninn.call('library.query', { filter: { from: '2025-06-14', to: '2025-06-14' } }, 9101)) as { items: { id: number }[] };
      await window.muninn.call('library.tag', { ids: q.items.map((i) => i.id), add: ['boda'] }, 9102);
    });
    await backToStart(m);
    await openLibrary(m);
    await unfold(m);
    const wedding = card(m.page, /Una boda · 14 de junio de 2025/);
    await expect(wedding).toBeVisible({ timeout: 30000 });
    await expect(wedding).toContainText(/tema Boda/i);
    await expect(card(m.page, /Un gran día/)).toHaveCount(0);
    await m.shot('library-memories-wedding', info);
  });

  test('«No me interesa» hides a suggestion for good, even after a rescan', async ({}, info) => {
    const m = j.m();
    const summer = card(m.page, /El verano de 2025/);
    await expect(summer).toBeVisible();
    const before = await cards(m.page).count();
    await summer.getByRole('button', { name: /No me interesa/ }).click();
    await expect(summer).toHaveCount(0);
    await expect(cards(m.page)).toHaveCount(before - 1);
    await m.shot('library-memories-dismissed', info);
    // a rescan of the folders and a new visit
    await m.page.getByRole('button', { name: /Importar|Buscar fotos nuevas|Volver a mirar/ }).first().isVisible().catch(() => false);
    await m.page.evaluate(async () => {
      await window.muninn.call('library.scan', { index: false }, 9201);
    });
    await backToStart(m);
    await openLibrary(m);
    await unfold(m);
    await expect(card(m.page, /Viaje a Lisboa/)).toBeVisible();
    await expect(card(m.page, /El verano de 2025/)).toHaveCount(0);
  });

  test('the start screen shows the row on a tall window and a «Recuerdos» button on a short one', async ({}, info) => {
    const m = j.m();
    await backToStart(m);
    await m.size(1920, 1080);
    await expect(m.page.getByTestId('memories-start')).toBeVisible({ timeout: 30000 });
    await expect(m.page.getByTestId('memories-button')).toBeHidden();
    await expect(m.page.getByRole('button', { name: /Crear película/ }).last()).toBeVisible();
    const bottom = (await m.page.getByRole('button', { name: 'Crear película', exact: true }).last().boundingBox())!;
    expect(bottom.y + bottom.height, 'the main button stays inside the window').toBeLessThanOrEqual(1080);
    for (const theme of ['dark', 'light'] as const) {
      await m.theme(theme);
      await m.page.waitForTimeout(400);
      keep(await m.shot(`start-memories-${theme}-1920`, info), `memories-start-${theme}-1920x1080.png`);
    }
    await m.theme('dark');
    await m.size(1280, 720);
    await expect(m.page.getByTestId('memories-start')).toBeHidden();
    const button = m.page.getByTestId('memories-button');
    await expect(button).toBeVisible();
    await button.click();
    await expect(m.page.getByTestId('memories-popover')).toBeVisible();
    keep(await m.shot('start-memories-popover-dark-1280', info), 'memories-start-popover-dark-1280x720.png');
    await m.theme('light');
    keep(await m.shot('start-memories-popover-light-1280', info), 'memories-start-popover-light-1280x720.png');
    await m.theme('dark');
    await m.page.keyboard.press('Escape');
  });

  test('«Crear película» brings the photos and the theme to the start screen, where the theme can be changed', async ({}, info) => {
    const m = j.m();
    await m.size(1920, 1080);
    const trip = card(m.page, /Viaje a Lisboa/);
    await trip.getByRole('button', { name: /Crear película/ }).click();
    await expect(m.page.getByRole('button', { name: 'Cambiar de carpeta' }).or(m.page.getByRole('button', { name: /carpeta/i }).first())).toBeVisible({ timeout: 30000 });
    await expect(m.page.getByText(/Viaje a Lisboa/).first()).toBeVisible({ timeout: 30000 });
    await expect(m.page.getByText(/15 fotos/).first()).toBeVisible();
    // the theme of a trip is preselected
    const theme = m.page.getByRole('radio', { name: /^Viaje/ });
    await expect(theme).toBeChecked();
    await m.page.waitForTimeout(600);
    keep(await m.shot('start-from-memory', info), 'memories-start-created-dark-1920x1080.png');
    // and it can be changed
    await m.page.getByRole('radio', { name: /^Elegante/ }).click();
    await expect(m.page.getByRole('radio', { name: /^Elegante/ })).toBeChecked();
    await expect(theme).not.toBeChecked();
    await m.page.waitForTimeout(600);
    keep(await m.shot('start-from-memory-changed', info), 'memories-start-theme-changed-dark-1920x1080.png');
  });

  test('the film starts from the staged folder like any other: the montage runs and culls as usual', async ({}, info) => {
    const m = j.m();
    await m.size(1280, 720);
    await m.setDialogs({ songs: m.media.songs });
    await m.page.getByRole('radio', { name: 'Mis canciones' }).click();
    await m.page.getByText('Arrastra tus canciones aquí').click();
    await m.page.waitForTimeout(1500);
    await m.page.getByRole('button', { name: 'Crear película', exact: true }).click();
    await m.waitEditor(900000);
    await m.settle();
    expect(existsSync(m.projectsDir)).toBe(true);
    await m.shot('film-from-memory', info);
  });
});
