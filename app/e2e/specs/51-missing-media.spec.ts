import { expect, test } from '@playwright/test';
import { copyFileSync, mkdirSync, readdirSync, renameSync, rmSync, utimesSync } from 'node:fs';
import path from 'node:path';
import { journey, type Muninn } from '../lib/app';
import { readProjectFile } from '../lib/projectFile';

/**
 * The `.muninn` keeps its photos outside (#46): when some (or all) are not where they were, opening the film says which ones and where they were, and
 * finds them in other folders, never taking another photo that has the same name.
 */
const j = journey({ name: '50-missing-media' });

const dialog = (m: Muninn) => m.page.getByTestId('missing-dialog');
const sources = (file: string): string[] => readProjectFile(file).films[0].tracks.visual.map((c: { source?: string }) => String(c.source ?? ''));

/** Opens the film with Ctrl+O and waits for the notice. Not `openProject`: it looks for «Guardado» behind the dialog, which hides it from `getByRole`. */
async function openWithMissing(m: Muninn, file: string): Promise<void> {
  const home = m.page.getByRole('button', { name: 'Volver al inicio' });
  if ((await home.count()) > 0) {
    await home.click();
    await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeVisible({ timeout: 30000 });
  }
  await m.setDialogs({ project: file });
  await expect(async () => {
    await m.page.keyboard.press('Control+o');
    await expect(dialog(m)).toBeVisible({ timeout: 25000 });
  }).toPass({ timeout: 120000 });
}

test.describe('a film whose photos are not where they were', () => {
  let file = '';
  let photos: string[] = [];
  const at = (...parts: string[]): string => path.join(j.m().dir, ...parts);

  test('some are missing: the notice names them, and «Seguir sin ellos» leaves the bar', async ({}, info) => {
    const m = j.m();
    const trip = at('trip');
    ['trip', 'disk1', 'disk2', 'away'].forEach((d) => rmSync(at(d), { recursive: true, force: true }));
    mkdirSync(trip, { recursive: true });
    photos = readdirSync(m.media.short).filter((f) => /\.jpe?g$/i.test(f)).sort().slice(0, 4);
    photos.forEach((f) => copyFileSync(path.join(m.media.short, f), path.join(trip, f)));
    copyFileSync(m.media.songs[0], at('song.mp3'));
    await m.createProject(trip, [at('song.mp3')], { fixedPace: null });
    file = m.projectFile();
    const used = new Set(sources(file).map((s) => path.basename(s)));
    photos = photos.filter((f) => used.has(f));
    expect(photos.length).toBeGreaterThanOrEqual(3);
    await m.page.getByRole('button', { name: 'Volver al inicio' }).click();
    await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeVisible({ timeout: 30000 });

    // two of them go to two other places; in the first there is another photo with the name of the second
    mkdirSync(at('disk1'), { recursive: true });
    mkdirSync(at('disk2'), { recursive: true });
    renameSync(path.join(trip, photos[0]), at('disk1', photos[0]));
    renameSync(path.join(trip, photos[1]), at('disk2', photos[1]));
    copyFileSync(path.join(trip, photos[2]), at('disk1', photos[1]));
    utimesSync(at('disk1', photos[1]), new Date('2020-01-01'), new Date('2020-01-01'));

    await openWithMissing(m, file);
    await expect(dialog(m)).toHaveAttribute('role', 'alertdialog');
    await expect(dialog(m)).toContainText(/Faltan 2 archivos de los \d+ de la película/);
    await expect(dialog(m).getByRole('listitem')).toHaveCount(2);
    await expect(dialog(m)).toContainText(photos[0]);
    await expect(dialog(m)).toContainText(`Estaba en ${trip}`);
    await m.page.waitForTimeout(1200); // software GL paints the dialog late
    await m.shot('some-missing', info);
    await dialog(m).getByRole('button', { name: 'Seguir sin ellos' }).click();
    await expect(dialog(m)).toBeHidden();
    await expect(m.page.getByTestId('missing-banner')).toBeVisible();
    await m.waitEditor();
  });

  test('they are found folder by folder, and another photo with the same name is not taken', async ({}, info) => {
    const m = j.m();
    // a folder that is not chosen changes nothing
    await m.setDialogs({ folder: '' });
    await m.page.getByTestId('missing-banner').getByRole('button', { name: 'Buscar archivos' }).click();
    await m.page.waitForTimeout(500);
    await expect(dialog(m)).toBeHidden();

    await m.setDialogs({ folder: at('disk1') });
    await m.page.getByTestId('missing-banner').getByRole('button', { name: 'Buscar archivos' }).click();
    await expect(m.page.getByTestId('missing-result')).toContainText('Se ha encontrado 1 archivo.');
    await expect(dialog(m)).toContainText('Falta 1 archivo de los');
    await expect(dialog(m)).toContainText('Hay un archivo con este nombre, pero no parece el mismo.');
    await m.page.waitForTimeout(1200); // software GL paints the dialog late
    await m.shot('one-found', info);

    await m.setDialogs({ folder: at('disk2') });
    await dialog(m).getByRole('button', { name: 'Buscar en otra carpeta' }).click();
    await expect(dialog(m)).toBeHidden();
    await expect(m.page.getByTestId('missing-banner')).toBeHidden();
    await m.settle();
    expect(sources(file)).toContain(at('disk1', photos[0]));
    expect(sources(file)).toContain(at('disk2', photos[1]));
    await m.shot('all-found', info);
  });

  test('all are missing: other words, and one folder brings them all back', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('button', { name: 'Volver al inicio' }).click();
    await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeVisible({ timeout: 30000 });
    // the song too: every file of the film goes to another disk, and the song with another name
    const away = at('away');
    mkdirSync(away, { recursive: true });
    ['trip', 'disk1', 'disk2'].forEach((d) => renameSync(at(d), path.join(away, d)));
    renameSync(at('song.mp3'), path.join(away, 'renamed.mp3'));
    await openWithMissing(m, file);
    await expect(dialog(m)).toContainText('No se encuentra ningún archivo de la película');
    await expect(dialog(m)).toContainText('song.mp3');
    await m.page.waitForTimeout(1200); // software GL paints the dialog late
    await m.shot('all-missing', info);

    await m.setDialogs({ folder: away });
    await dialog(m).getByRole('button', { name: 'Buscar en otra carpeta' }).click();
    await expect(dialog(m)).toBeHidden({ timeout: 60000 });
    await expect(m.page.getByText('Se han encontrado todos: ya no falta ningún archivo').last()).toBeVisible();
    await m.settle();
    expect(sources(file).filter((s) => /\.jpe?g$/i.test(s)).every((s) => s.startsWith(away))).toBe(true);
  });
});
