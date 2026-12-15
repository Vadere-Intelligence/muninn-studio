import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';

/**
 * Music that fits the photos: suggestions with a reason on the start screen, «Música de Muninn» with nothing chosen uses the match
 * (a fixed default never), music the person chose is never replaced, and the editor offers the same section in the music tab.
 * Needs the sound library and the CLIP models: skips without them.
 */
const j = journey({ name: '28-music-match' });

const suggested = (m: ReturnType<typeof j.m>) => m.page.getByRole('region', { name: 'Sugeridas para estas fotos' });
const songsOf = (m: ReturnType<typeof j.m>): any[] => (m.project().films[0].tracks.audio.find((t: any) => t.kind === 'music')?.songs ?? []) as any[];

test.describe('music match', () => {
  test.beforeEach(async () => {
    const m = j.m();
    test.skip(!(await m.hasSoundLibrary()) || !(await m.hasPhotoModels()), 'no sound library or no photo models on this machine');
  });

  test('the start screen suggests songs for the photos, each with its reason @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.passCheck();
    await m.setDialogs({ folder: m.media.trip });
    await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
    const list = suggested(m).getByRole('list', { name: 'Canciones sugeridas' });
    await expect(list).toBeVisible({ timeout: 240000 });
    const rows = list.getByRole('listitem');
    await expect(rows).toHaveCount(5);
    // the reason is said once, in full, in the heading; each row keeps it as its tooltip
    for (let i = 0; i < 5; i++) {
      await expect(rows.nth(i).locator('[title]').first(), 'every suggestion says why').toHaveAttribute('title', /como tus fotos/);
    }
    await expect(suggested(m)).toContainText(/Tus fotos piden música/);
    await expect(page.getByRole('button', { name: 'Elegir por mí' })).toBeEnabled();
    // nothing is chosen yet and the film can still be made: Muninn will choose
    await expect(page.getByRole('button', { name: /Crear película/ })).toBeEnabled();
    await m.shot('suggestions-dark', info);
    await m.theme('light');
    await m.shot('suggestions-light', info);
    await m.theme('dark');
  });

  test('adding a suggestion puts it in the film and removing it empties the music again', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const first = suggested(m).getByRole('listitem').first();
    const title = (await first.locator('span.font-medium').first().innerText()).trim();
    await first.getByRole('button', { name: /^Añadir / }).click();
    await expect(first.getByRole('button', { name: /ya está añadida/ })).toBeVisible({ timeout: 20000 });
    await m.shot('suggestion-added', info);
    await page.getByRole('button', { name: `Quitar ${title}` }).first().click();
    await expect(first.getByRole('button', { name: /^Añadir / })).toBeVisible({ timeout: 10000 });
  });

  test('«Elegir por mí» adds the playlist in order', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('button', { name: 'Elegir por mí' }).click();
    await expect(suggested(m).getByRole('button', { name: /ya está añadida/ }).first()).toBeVisible({ timeout: 30000 });
    await m.shot('picked-for-me', info);
    // undo it so the next test starts with nothing chosen
    for (let guard = 0; guard < 8; guard++) {
      const remove = m.page.getByRole('button', { name: /^Quitar / });
      if ((await remove.count()) === 0) {
        break;
      }
      await remove.first().click();
      await m.page.waitForTimeout(250);
    }
    await expect(suggested(m).getByRole('button', { name: /ya está añadida/ })).toHaveCount(0);
  });

  test('«Música de Muninn» with nothing chosen makes the film with the matched songs', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('button', { name: /Crear película/ }).click();
    await m.waitEditor(900000);
    await m.settle();
    const songs = songsOf(m);
    expect(songs.length, 'the film has music that Muninn chose').toBeGreaterThanOrEqual(1);
    expect(songs.every((s) => typeof s.libraryId === 'string' && s.libraryId.length > 0), 'they are library songs').toBe(true);
    expect(new Set(songs.map((s) => s.libraryId)).size, 'no song twice').toBe(songs.length);
    await m.shot('film-with-matched-music', info);
  });

  test('the editor offers the same suggestions in the music tab and never replaces the music', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const before = songsOf(m).map((s) => s.libraryId);
    await page.getByRole('button', { name: 'Sonido', exact: true }).click();
    // the «Música» tab opens on the songs (the first «Música» radio is the tab, the second the switch inside it)
    await page.getByRole('radio', { name: 'Música', exact: true }).first().click();
    await expect(page.getByRole('radio', { name: 'Música', exact: true }).nth(1)).toHaveAttribute('aria-checked', 'true');
    const panel = suggested(m);
    await expect(panel.getByRole('listitem').first()).toBeVisible({ timeout: 120000 });
    await expect(panel.getByRole('listitem').first().locator('[title]').first()).toHaveAttribute('title', /como tus fotos/);
    await m.shot('editor-suggestions', info);
    const fresh = panel.getByRole('button', { name: /^Añadir / }).first();
    await fresh.click();
    // the film is shorter than its first song, so the retimer may trim what does not fit: the add itself is what is checked
    await expect(page.getByText('Canción añadida al final de la música')).toBeVisible({ timeout: 30000 });
    await m.settle();
    expect(songsOf(m).map((s) => s.libraryId).slice(0, before.length), 'the songs that were there stay, in order').toEqual(before);
  });
});
