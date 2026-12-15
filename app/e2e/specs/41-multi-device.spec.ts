import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync } from 'node:fs';
import path from 'node:path';
import { isProjectFileName, readProjectFile } from '../lib/projectFile';
import { journey, type Muninn } from '../lib/app';
import { ensureMultiDeviceMedia, PHONES, type MultiDeviceMedia } from '../lib/multi-device-media';

/**
 * «Fotos de varios móviles»: a trip shot by three phones whose clocks disagree (see lib/multi-device-media.ts). The library reads the camera of every
 * photo, the notice appears when a selection comes from several phones, the review dialog shows the offset found for each (two hours and one hour),
 * the pairs of photos that prove it and the same-moment groups, the offsets can be edited, and the film made from the selection carries the clocks.
 * With E2E_REVIEW_DIR the screenshots are copied there.
 */
let media: MultiDeviceMedia;
const j = journey({ name: '41-multi-device' }, async () => {
  media = ensureMultiDeviceMedia();
});

function keep(file: string, name: string): void {
  const dir = process.env.E2E_REVIEW_DIR;
  if (dir) {
    mkdirSync(dir, { recursive: true });
    copyFileSync(file, path.join(dir, name));
  }
}

const notice = (page: Page) => page.getByTestId('devices-notice');
const dialog = (page: Page) => page.getByTestId('devices-dialog');
const rowOf = (page: Page, key: string) => page.locator(`[data-testid="devices-row"][data-device="${key}"]`);

async function openLibrary(m: Muninn): Promise<void> {
  const library = m.page.getByRole('button', { name: /Biblioteca/ }).first();
  if ((await library.count()) > 0 && (await library.isVisible())) {
    await library.click();
  }
  await expect(m.page.getByRole('heading', { name: 'Biblioteca', exact: true })).toBeVisible({ timeout: 30000 });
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

async function selectAll(m: Muninn): Promise<void> {
  await m.page.getByTestId('library-cell').first().click();
  await m.page.keyboard.press('Control+a');
  await expect(m.page.getByTestId('library-detail').getByRole('heading', { name: /\d+ seleccionadas/ })).toBeVisible();
}

test.describe('several phones', () => {
  // the library looks at every photo before it answers: without the photo models that work stays waiting for them
  test.beforeEach(async () => {
    test.skip(!(await j.m().hasPhotoModels()), 'the photo models are not installed here: the library never finishes looking at the photos');
  });

  test('the library reads the camera of every photo and the first selection of three phones shows the notice', async ({}, info) => {
    const m = j.m();
    await m.passCheck();
    await m.size(1920, 1080);
    await openLibrary(m);
    await m.setDialogs({ folder: media.folder });
    await m.page.getByRole('button', { name: /Añadir una carpeta/ }).first().click();
    await indexed(m, media.count);
    // nothing is selected and nothing filtered: the notice has no scope to speak about
    await expect(notice(m.page)).toHaveCount(0);
    await selectAll(m);
    await expect(notice(m.page)).toBeVisible({ timeout: 30000 });
    await expect(notice(m.page)).toContainText('Fotos de 3 móviles: revisar las horas');
    await expect(notice(m.page)).toHaveAttribute('data-state', 'review');
    await m.theme('dark');
    keep(await m.shot('notice-review-dark', info), 'multi-device-notice-dark-1920x1080.png');
    await m.theme('light');
    keep(await m.shot('notice-review-light', info), 'multi-device-notice-light-1920x1080.png');
    await m.theme('dark');
  });

  test('the dialog shows each phone with the offset found, the pairs of photos that prove it and the groups', async ({}, info) => {
    const m = j.m();
    await notice(m.page).click();
    await expect(dialog(m.page)).toBeVisible();
    await expect(dialog(m.page).getByRole('heading', { name: 'Fotos de varios móviles' })).toBeVisible();
    await expect(m.page.getByTestId('devices-row')).toHaveCount(3, { timeout: 120000 });

    // Apple has the most photos: the reference. The others are lined up with it.
    await expect(rowOf(m.page, PHONES.apple.key)).toContainText('Reloj de referencia');
    await expect(m.page.getByTestId('devices-offset-google|pixel 8')).toHaveText('+2:00');
    await expect(m.page.getByTestId('devices-offset-samsung|sm-g991b')).toHaveText('−1:00');
    await expect(rowOf(m.page, PHONES.google.key)).toContainText(/Alineado con Apple iPhone 14/);
    await expect(rowOf(m.page, PHONES.google.key)).toContainText('Son horas exactas');
    await expect(rowOf(m.page, PHONES.google.key).getByTestId('devices-evidence-pair').first()).toBeVisible();
    expect(await rowOf(m.page, PHONES.google.key).getByTestId('devices-evidence-pair').count()).toBeLessThanOrEqual(3);

    // twelve scenes shot by both Apple and Pixel at the same moment
    await expect(m.page.getByTestId('devices-group').first()).toBeVisible();
    await expect(m.page.getByTestId('devices-groups')).toContainText('Se queda');
    await expect(m.page.getByTestId('devices-groups')).toContainText('Fuera');
    await m.page.waitForTimeout(800);
    const body = m.page.getByTestId('devices-body');
    for (const theme of ['dark', 'light'] as const) {
      await m.theme(theme);
      await body.evaluate((el) => el.scrollTo(0, 0));
      await m.page.waitForTimeout(300);
      keep(await m.shot(`dialog-${theme}`, info), `multi-device-dialog-${theme}-1920x1080.png`);
      await m.page.getByTestId('devices-groups').scrollIntoViewIfNeeded();
      await body.evaluate((el) => el.scrollTo(0, el.scrollHeight));
      await m.page.waitForTimeout(500);
      keep(await m.shot(`dialog-groups-${theme}`, info), `multi-device-dialog-groups-${theme}-1920x1080.png`);
    }
    // a small window: the dialog keeps inside it and scrolls
    await m.size(1280, 720);
    await body.evaluate((el) => el.scrollTo(0, 0));
    const box = (await dialog(m.page).boundingBox())!;
    expect(box.y).toBeGreaterThanOrEqual(0);
    expect(box.y + box.height).toBeLessThanOrEqual(720);
    expect(box.x + box.width).toBeLessThanOrEqual(1280);
    for (const theme of ['dark', 'light'] as const) {
      await m.theme(theme);
      await m.page.waitForTimeout(300);
      keep(await m.shot(`dialog-small-${theme}`, info), `multi-device-dialog-${theme}-1280x720.png`);
    }
    await m.size(1920, 1080);
    await m.theme('dark');
    await body.evaluate((el) => el.scrollTo(0, 0));
  });

  test('the offsets are editable and the groups follow them', async ({}, info) => {
    const m = j.m();
    const pixel = m.page.getByTestId('devices-offset-google|pixel 8');
    const groups = m.page.getByTestId('devices-groups');
    const count = async (): Promise<number> => Number(/(\d+) grupos?/.exec((await groups.textContent()) ?? '')?.[1] ?? '0');
    const before = await count();
    expect(before, 'twelve scenes were shot by the Apple and the Pixel at the same moment').toBeGreaterThanOrEqual(10);
    await expect(groups).toContainText('Google Pixel 8');
    const pixelRow = rowOf(m.page, PHONES.google.key);
    await pixelRow.getByRole('button', { name: 'Una hora más' }).click();
    await expect(pixel).toHaveText('+3:00');
    // with the wrong hour the Pixel no longer shot the same moment as anyone: only the Apple and the Samsung groups are left
    await expect(groups).not.toContainText('Google Pixel 8', { timeout: 20000 });
    expect(await count()).toBeLessThan(before);
    await m.shot('dialog-edited', info);
    await pixelRow.getByRole('button', { name: 'Volver a lo calculado' }).click();
    await expect(pixel).toHaveText('+2:00');
    await expect(groups).toContainText('Google Pixel 8', { timeout: 20000 });
    expect(await count()).toBe(before);
    // a minute at a time too
    await pixelRow.getByRole('button', { name: 'Un minuto menos' }).click();
    await expect(pixel).toHaveText('+1:59');
    await pixelRow.getByRole('button', { name: 'Volver a lo calculado' }).click();
    await expect(pixel).toHaveText('+2:00');
  });

  test('saving stores the clocks: the notice says the hours are aligned and the library orders by the corrected time', async ({}, info) => {
    const m = j.m();
    await m.page.getByTestId('devices-save').click();
    await expect(dialog(m.page)).toBeHidden();
    await expect(notice(m.page)).toContainText('Fotos de 3 móviles: horas alineadas', { timeout: 30000 });
    await expect(notice(m.page)).toHaveAttribute('data-state', 'aligned');
    keep(await m.shot('notice-aligned', info), 'multi-device-notice-aligned-dark-1920x1080.png');

    // the first scene of every phone is now on the same minute: the file times are two hours and one hour apart
    const firstScene = await m.page.evaluate(async () => {
      const q = (await window.muninn.call('library.query', { filter: { sort: 'date-asc' } }, 9301)) as { items: { path: string; takenAt: number | null }[] };
      const at = (name: string): number | null => q.items.find((i) => i.path.endsWith(name))?.takenAt ?? null;
      return { apple: at('apple-00.jpg'), pixel: at('pixel-00.jpg'), galaxy: at('galaxy-00.jpg') };
    });
    expect(firstScene.apple).not.toBeNull();
    expect(Math.abs(firstScene.pixel! - firstScene.apple!), 'the Pixel is within seconds of the iPhone').toBeLessThan(60);
    expect(Math.abs(firstScene.galaxy! - firstScene.apple!), 'the Galaxy is within seconds of the iPhone').toBeLessThan(60);

    // the dialog opens again with what was saved
    await notice(m.page).click();
    await expect(m.page.getByTestId('devices-offset-google|pixel 8')).toHaveText('+2:00', { timeout: 120000 });
    await m.page.keyboard.press('Escape');
    await expect(dialog(m.page)).toBeHidden();
  });

  test('a film from the selection carries the clocks of its phones and keeps the best of each moment', async ({}, info) => {
    const m = j.m();
    await selectAll(m);
    await m.page.getByRole('button', { name: /Nueva película con/ }).click();
    await expect(m.page.getByRole('button', { name: 'Cambiar la carpeta de fotos' })).toBeVisible({ timeout: 30000 });
    // the staging folder holds the clocks next to the links
    const selections = path.join(m.dir, 'library', 'selections');
    const staged = readdirSync(selections).map((n) => path.join(selections, n)).filter((p) => existsSync(path.join(p, '.muninn-devices.json')));
    expect(staged.length).toBe(1);
    // the sidecar holds the clocks and the device of every staged file (a copy or a hard link has lost the folder it came from)
    const sidecar = JSON.parse(readFileSync(path.join(staged[0]!, '.muninn-devices.json'), 'utf8')) as { clocks: { key: string; offsetSeconds: number; reference: boolean }[]; files: Record<string, string> };
    const clocks = sidecar.clocks;
    expect(Object.keys(sidecar.files).length).toBeGreaterThan(0);
    expect(clocks.map((c) => c.offsetSeconds).sort((a, b) => a - b)).toEqual([-3600, 0, 7200]);
    expect(clocks.find((c) => c.reference)?.key).toBe('apple|iphone 14');

    await m.page.waitForTimeout(800);
    await m.page.getByRole('radio', { name: 'Sin música' }).click();
    await m.page.getByRole('button', { name: 'Crear película', exact: true }).click();
    await m.waitEditor(900000);
    await m.settle();
    const project = readProjectFile(path.join(m.projectsDir, readdirSync(m.projectsDir).find(isProjectFileName)!)) as {
      devices: { key: string; offsetSeconds: number }[];
      films: { tracks: { visual: { source: string }[] }; excluded: { source: string; reasons: string[] }[] }[];
    };
    expect(project.devices.map((d) => d.key).sort()).toEqual(['apple|iphone 14', 'google|pixel 8', 'samsung|sm-g991b']);
    expect(project.devices.find((d) => d.key === 'google|pixel 8')?.offsetSeconds).toBe(7200);
    const film = project.films[0]!;
    // the twelve scenes were shot by two or three phones at the same moment: only one of each stays
    const twins = film.excluded.filter((e) => e.reasons.some((r) => r.startsWith('excluded: burst-device of')));
    expect(twins.length, 'photos left out because another phone took the same moment').toBeGreaterThanOrEqual(8);
    await m.shot('film-from-three-phones', info);
  });
});
