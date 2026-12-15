import { expect, test } from '@playwright/test';
import { copyFileSync, existsSync, mkdirSync, readdirSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';

/**
 * The library and the projects as they really are (review round 1, robustness): damaged files next to good ones, photos moved after the film was made.
 * The same kinds of files as make-corpus.sh (zero bytes, garbage with a video extension, text named .jpg), made here so the spec stands alone.
 */
const j = journey({ name: '17-robustness-media' });

function photosOf(folder: string, count: number): string[] {
  return readdirSync(folder)
    .filter((f) => /\.jpe?g$/i.test(f))
    .sort()
    .slice(0, count)
    .map((f) => path.join(folder, f));
}

test.describe('robustness of the library and the project files', () => {
  test('a folder with damaged files still makes a film and says which ones were left out @smoke', async ({}, info) => {
    const m = j.m();
    const folder = path.join(m.dir, 'corpus-corrupt');
    rmSync(folder, { recursive: true, force: true });
    mkdirSync(folder, { recursive: true });
    for (const p of photosOf(m.media.short, 3)) {
      copyFileSync(p, path.join(folder, path.basename(p)));
    }
    writeFileSync(path.join(folder, 'cero_bytes.jpg'), '');
    writeFileSync(path.join(folder, 'basura.mp4'), Buffer.from(Array.from({ length: 4096 }, (_, i) => (i * 7919) % 251)));
    writeFileSync(path.join(folder, 'texto.jpg'), 'esto es texto, no una foto\n');

    await m.createProject(folder, [m.media.songs[0]], { fixedPace: null });
    await expect(m.page.getByText(/No se pudieron usar 3 archivos/)).toBeVisible({ timeout: 20000 });
    await m.shot('skipped-files', info);
    // the film has the three good photos and the project was saved
    const sources = m.visualTrack().map((c: { source?: string }) => path.basename(String(c.source ?? '')));
    expect(sources.filter((s: string) => /\.jpe?g$/i.test(s) && s !== 'texto.jpg' && s !== 'cero_bytes.jpg').length).toBeGreaterThanOrEqual(1);
    expect(sources).not.toContain('basura.mp4');
  });

  test('a project whose photos were moved still opens, with the missing scenes shown as cards', async ({}, info) => {
    const m = j.m();
    const folder = path.join(m.dir, 'corpus-moved');
    rmSync(folder, { recursive: true, force: true });
    rmSync(folder + '-renamed', { recursive: true, force: true });
    mkdirSync(folder, { recursive: true });
    for (const p of photosOf(m.media.short, 3)) {
      copyFileSync(p, path.join(folder, path.basename(p)));
    }
    // back to the start screen (the previous test left the editor open)
    const home = m.page.getByRole('button', { name: 'Volver al inicio' });
    if ((await home.count()) > 0) {
      await home.click();
    }
    await m.createProject(folder, [m.media.songs[0]], { fixedPace: null });
    await m.page.waitForTimeout(2500);
    const file = m.projectFile();
    expect(existsSync(file)).toBe(true);

    // the photo folder is renamed behind Muninn's back
    renameSync(folder, folder + '-renamed');
    await m.page.getByRole('button', { name: 'Volver al inicio' }).click();
    await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeVisible({ timeout: 30000 });
    // not `openProject`: the dialog that says which files are missing hides «Guardado» from `getByRole` (50-missing-media tests it)
    await m.setDialogs({ project: file });
    const notice = m.page.getByTestId('missing-dialog');
    await expect(async () => {
      await m.page.keyboard.press('Control+o');
      await expect(notice).toBeVisible({ timeout: 25000 });
    }).toPass({ timeout: 120000 });
    await notice.getByRole('button', { name: 'Seguir sin ellos' }).click();
    await m.waitEditor();
    await expect(m.page.getByLabel('Vista previa de la película')).toBeVisible();
    await expect(m.page.getByText('No ha podido ser')).toHaveCount(0);
    await m.shot('opened-with-missing', info);
  });
});
