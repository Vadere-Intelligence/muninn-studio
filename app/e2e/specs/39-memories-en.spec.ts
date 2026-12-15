import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { copyFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { ensureMemoriesMedia, type MemoriesMedia } from '../lib/memories-media';

/** «Recuerdos» in English (`MUNINN_LANG=en`): titles, month names, dates, buttons and the theme name come out in British English. */
let media: MemoriesMedia;
const j = journey({ name: '39-memories-en', lang: 'en' }, async (m) => {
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

test.describe('memories in English', () => {
  // the library looks at every photo before it answers: without the photo models that work stays waiting for them
  test.beforeEach(async () => {
    test.skip(!(await j.m().hasPhotoModels()), 'the photo models are not installed here: the library never finishes looking at the photos');
  });

  test('the cards say trip, a year ago, summer and a big day in English', async ({}, info) => {
    const m = j.m();
    await m.passCheck();
    await m.size(1920, 1080);
    await m.page.getByRole('button', { name: /Library/ }).first().click();
    await expect(m.page.getByRole('heading', { name: 'Library', exact: true })).toBeVisible({ timeout: 30000 });
    for (const [folder, items] of [[media.fixed, 113], [media.lastYear, 131]] as const) {
      await m.setDialogs({ folder });
      await m.page.getByRole('button', { name: /Add a folder/ }).first().click();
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
    await m.page.getByRole('button', { name: /Home|Back/ }).first().click();
    await m.page.getByRole('button', { name: /Library/ }).first().click();
    const section = m.page.getByTestId('memories-library');
    await expect(section.getByRole('heading', { name: 'Memories' })).toBeVisible({ timeout: 30000 });
    // the row starts folded on a short window (a window that has not been resized yet counts as short): open it
    const toggle = section.getByRole('button', { name: /Show memories|Hide memories/ });
    if ((await toggle.getAttribute('aria-expanded')) === 'false') {
      await toggle.click();
    }
    await m.size(1920, 1080);
    const trip = card(m.page, 'Trip to Lisbon · May 2025');
    await expect(trip).toBeVisible({ timeout: 30000 });
    await expect(trip).toContainText('10–14 May 2025');
    await expect(trip).toContainText('15 photos');
    await expect(trip).toContainText(/Travel theme/);
    await expect(trip).toContainText(/from home, over 5 days/);
    await expect(card(m.page, 'A year ago')).toBeVisible();
    await expect(card(m.page, 'Summer 2025')).toBeVisible();
    await expect(card(m.page, 'A big day · 14 June 2025')).toBeVisible();
    await expect(trip.getByRole('button', { name: /Create film/ })).toBeVisible();
    await expect(trip.getByRole('button', { name: /Not interested/ })).toBeVisible();
    keep(await m.shot('library-memories-en-dark', info), 'memories-library-en-dark-1920x1080.png');
    await m.theme('light');
    keep(await m.shot('library-memories-en-light', info), 'memories-library-en-light-1920x1080.png');
    await m.theme('dark');
  });

  test('«Create film» starts the film from the staged folder with the theme preselected', async ({}, info) => {
    const m = j.m();
    await card(m.page, 'Trip to Lisbon · May 2025').getByRole('button', { name: /Create film/ }).click();
    await expect(m.page.getByRole('heading', { name: /Your photos, made into a film/ })).toBeVisible({ timeout: 30000 });
    await expect(m.page.getByText(/Trip to Lisbon/).first()).toBeVisible();
    await expect(m.page.getByRole('radio', { name: /^Travel/ })).toBeChecked();
    await m.page.waitForTimeout(600);
    keep(await m.shot('start-from-memory-en', info), 'memories-start-created-en-dark-1920x1080.png');
    await expect(m.page.getByTestId('memories-start').getByRole('heading', { name: 'Memories' })).toBeVisible();
  });
});
