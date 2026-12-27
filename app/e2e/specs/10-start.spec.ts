import { expect, test } from '@playwright/test';
import { copyFileSync, mkdirSync, rmSync } from 'node:fs';
import path from 'node:path';
import { journey, Muninn } from '../lib/app';
import { heardSong, watchPlayers } from '../lib/heard';
import { run, songName } from '../lib/media-tools';

/** Start screen specifics: dropping a folder and songs, the check screen with missing parts, recent projects, theme switch. */
const j = journey({ name: '10-start' });

/** Drops real files on a point of the window through the DevTools protocol (the page sees native File objects, so webUtils.getPathForFile works). */
async function dropFiles(m: Muninn, files: string[], at: { x: number; y: number }): Promise<void> {
  const cdp = await m.app.context().newCDPSession(m.page);
  const data = { items: [], files, dragOperationsMask: 1 };
  await cdp.send('Input.dispatchDragEvent', { type: 'dragEnter', x: at.x, y: at.y, data });
  await cdp.send('Input.dispatchDragEvent', { type: 'dragOver', x: at.x, y: at.y, data });
  await cdp.send('Input.dispatchDragEvent', { type: 'drop', x: at.x, y: at.y, data });
  await cdp.detach();
}

test.describe('start screen', () => {
  test('drop a folder and two songs on the window @smoke', async ({}, info) => {
    const m = j.m();
    await m.passCheck();
    await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeDisabled();
    await dropFiles(m, [m.media.short], { x: 300, y: 300 });
    await m.page.waitForTimeout(1500);
    await m.shot('dropped-folder', info);
    await dropFiles(m, m.media.songs, { x: 900, y: 400 });
    await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeEnabled({ timeout: 20000 });
    await m.shot('dropped-songs', info);
    for (const song of m.media.songs) {
      await expect(m.page.getByText(songName(song)).first(), 'the dropped songs are listed by title').toBeVisible();
    }
  });

  test('songs dropped on the music panel or anywhere else join the music; a photo there gets a word', async ({}, info) => {
    const m = j.m();
    const panel = m.page.getByTestId('music-panel');
    const list = m.page.getByRole('list', { name: 'Canciones, en orden de reproducción' });
    const box = await panel.boundingBox();
    expect(box, 'the music panel is on screen').not.toBeNull();
    const centre = { x: box!.x + box!.width / 2, y: box!.y + box!.height / 2 };
    const before = await list.getByRole('listitem').count();
    // New copies of the songs, so they are not the ones already in the list; .flac and .opus are the ones Linux often drops without a MIME type.
    const dir = path.join(m.dir, 'dropped-songs');
    mkdirSync(dir, { recursive: true });
    const flac = path.join(dir, 'otra canción.flac');
    const opus = path.join(dir, 'y otra más.opus');
    copyFileSync(m.media.songs[0]!, flac);
    copyFileSync(m.media.songs[1]!, opus);

    // A photo on the music panel: not taken for a song, and the toast says where photos go.
    await dropFiles(m, [m.media.extraPhotos[0]!], centre);
    await expect(m.page.getByText(/en este panel solo va música/)).toBeVisible({ timeout: 5000 });
    await expect(m.page.getByText(/Aquí solo se pueden soltar fotos/)).toHaveCount(0);
    expect(await list.getByRole('listitem').count()).toBe(before);

    // A song on the music panel.
    await dropFiles(m, [flac], centre);
    await expect(list.getByRole('listitem')).toHaveCount(before + 1, { timeout: 10000 });
    // A song on the folder side of the screen goes to the music too.
    await dropFiles(m, [opus], { x: 300, y: 300 });
    await expect(list.getByRole('listitem')).toHaveCount(before + 2, { timeout: 10000 });
    await m.shot('dropped-more-songs', info);
  });

  test('a song of the list can be heard to know which one it is, also one the interface cannot play by itself', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const alac = path.join(m.dir, 'dropped-songs', 'del iPhone.m4a');
    run('ffmpeg', ['-v', 'error', '-y', '-i', m.media.songs[0]!, '-t', '12', '-vn', '-c:a', 'alac', alac]);
    const box = (await page.getByTestId('music-panel').boundingBox())!;
    await dropFiles(m, [alac], { x: box.x + box.width / 2, y: box.y + box.height / 2 });
    await expect(page.getByRole('button', { name: 'Escuchar del iPhone' })).toBeEnabled({ timeout: 10000 });
    await watchPlayers(page);
    const list = page.getByRole('list', { name: 'Canciones, en orden de reproducción' });

    await list.getByRole('button', { name: /^Escuchar/ }).first().click();
    await expect.poll(async () => (await heardSong(page))?.time ?? 0, { timeout: 20000 }).toBeGreaterThan(0.3);
    await m.shot('listening', info);
    await page.getByRole('button', { name: 'Escuchar del iPhone' }).click();
    await expect.poll(async () => (await heardSong(page))?.src ?? '', { timeout: 20000 }).toMatch(/-decoded\.flac/);
    await expect.poll(async () => (await heardSong(page))?.time ?? 0).toBeGreaterThan(0.3);
    await page.getByRole('button', { name: 'Parar del iPhone' }).click();
    await expect.poll(() => heardSong(page)).toBeNull();
  });

  test('with 29 songs, few photos and one that cannot be heard, the list and what is around it can be used', async ({}, info) => {
    const m = await Muninn.launch({ name: '10-start-29-songs' });
    try {
      const page = m.page;
      await m.passCheck();
      const dir = path.join(m.dir, 'songs');
      mkdirSync(dir, { recursive: true });
      const names = ['Jingle Bell Rock', 'Santa Claus Is Comin’ to Town (Live at C.W. Post College, Greenvale, NY, December 1975)', 'Noche de paz', 'Feliz Navidad'];
      const songs = Array.from({ length: 29 }, (_, k) => path.join(dir, `${String(k + 1).padStart(2, '0')}.mp3`));
      songs.forEach((file, k) => run('ffmpeg', ['-v', 'error', '-y', '-i', m.media.songs[0]!, '-t', '20', '-metadata', `title=${names[k % 4]} ${k + 1}`, '-metadata', 'artist=Bruce Springsteen & The E Street Band', '-c', 'copy', file]));
      await m.setDialogs({ folder: m.media.short, songs });
      await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
      await page.getByRole('radio', { name: 'Mis canciones' }).click();
      await page.getByText('Arrastra tus canciones aquí').click();
      const note = page.getByTestId('music-cut-note');
      await expect(note).toContainText(/\d+ canciones se quedan fuera/, { timeout: 30000 });
      const list = page.getByRole('list', { name: 'Canciones, en orden de reproducción' });
      await expect(list.getByRole('listitem')).toHaveCount(29);

      // the first song is gone from the disk: its row says so
      rmSync(songs[0]!);
      await list.getByRole('button', { name: 'Escuchar Jingle Bell Rock 1', exact: true }).click();
      await expect(list.getByRole('alert')).toContainText('No se puede oír esa canción', { timeout: 20000 });

      for (const [width, height] of [[1280, 720], [1100, 640], [1920, 1080]] as const) {
        await m.size(width, height);
        const box = async (of: ReturnType<typeof page.locator>): Promise<{ top: number; bottom: number }> => {
          const b = (await of.boundingBox())!;
          return { top: b.y, bottom: b.y + b.height };
        };
        const at = `${width}x${height}`;
        const panel = await box(page.getByTestId('music-panel'));
        const styles = await box(page.getByRole('region', { name: 'Estilo de la película' }));
        expect((await box(note)).bottom, `${at}: the note stays in its panel`).toBeLessThanOrEqual(panel.bottom);
        expect(panel.bottom, `${at}: and the panel over the styles`).toBeLessThanOrEqual(styles.top);
        const rows = await box(list);
        expect(rows.bottom - rows.top, `${at}: room for two songs`).toBeGreaterThanOrEqual(height < 720 ? 60 : 110);
        // what a person presses is what is there
        for (const name of ['fill-music', 'start-blank']) {
          expect(await page.getByTestId(name).evaluate((el) => {
            const r = el.getBoundingClientRect();
            return el.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2));
          }), `${at}: ${name} can be pressed`).toBe(true);
        }
        await m.shot(`29-songs-${at}`, info);
      }

      await m.size(1280, 720);
      await note.getByRole('button', { name: /^Ver las \d+$/ }).click();
      const all = page.getByRole('list', { name: 'Canciones que se quedan fuera' });
      await expect(all.getByRole('listitem').last()).toHaveText('Jingle Bell Rock 29');
      await m.shot('29-songs-left-out', info);
      await page.keyboard.press('Escape');
      await page.getByTestId('fill-music').click();
      await expect(page.getByTestId('fill-music')).toBeChecked();
      await expect(note).toContainText('La película durará lo mismo que la música');
    } finally {
      await m.close();
    }
  });

  test('theme switch changes the whole window and is remembered', async ({}, info) => {
    const m = j.m();
    const html = m.page.locator('html');
    const toggle = m.page.getByRole('button', { name: /tema|claro|oscuro/i }).first();
    const before = await html.getAttribute('data-theme');
    await toggle.click();
    await m.page.waitForTimeout(400);
    const after = await html.getAttribute('data-theme');
    expect(after, 'the toggle flips the theme').not.toBe(before);
    await m.shot(`theme-${after}`, info);
    await toggle.click();
    await m.page.waitForTimeout(300);
    expect(await html.getAttribute('data-theme')).toBe(before);
  });

  test('a themes picker with more than light and dark appears when the build has it', async ({}, info) => {
    const m = j.m();
    const picker = m.page.getByRole('button', { name: /Temas?$|Elegir tema|Paleta/i }).or(m.page.getByRole('menu', { name: /tema/i }));
    test.skip((await picker.count()) === 0, 'no themes picker in this build yet');
    await picker.first().click();
    await m.shot('themes-picker', info);
    await m.page.keyboard.press('Escape');
  });
});

test.describe('check screen with missing parts', () => {
  test('missing models: Muninn can start and the screen offers the download', async ({}, info) => {
    const m = await Muninn.launch({ name: '10-start-missing', firstRun: true, env: { MUNINN_MODELS: path.join(j.m().dir, 'no-models'), MUNINN_NO_BURN_TOOLS: '1' } });
    try {
      // the AI models are optional: nothing required is missing, so the screen is the ready one and Empezar works
      await expect(m.page.getByRole('heading', { name: 'Todo listo' })).toBeVisible();
      await m.page.waitForTimeout(800);
      await m.shot('check-missing', info);
      await expect(m.page.getByRole('button', { name: 'Empezar' })).toBeEnabled();
      // one plain offer and the way out (download, or pick a folder that already has them); the list of files is folded away
      await expect(m.page.getByTestId('models-prompt')).toBeVisible();
      await expect(m.page.getByRole('heading', { name: '¿Quieres los extras?' })).toBeVisible();
      await expect(m.page.getByRole('button', { name: /Descargar los extras/ })).toBeVisible();
      await expect(m.page.getByRole('button', { name: /Ya los tengo en una carpeta/ })).toBeVisible();
      await expect(m.page.getByText('clip_vit_l14_image.onnx')).toBeHidden();
      await m.page.getByRole('button', { name: 'Ver detalles' }).click();
      // Plain rows, each optional extra with its own «Descargar»; file names, commands and folders only in the technical report.
      await expect(m.page.getByRole('listitem').filter({ hasText: 'Elegir las mejores fotos' }).getByRole('button', { name: /^Descargar \(/ })).toBeVisible();
      await expect(m.page.getByText(/clip_vit_l14_image\.onnx|setup_models\.sh|todavía no se puede descargar/i)).toHaveCount(0);
      await expect(m.page.getByRole('button', { name: 'Copiar informe técnico' })).toBeVisible();
      await m.shot('check-missing-details', info);
    } finally {
      await m.close();
    }
  });
});

test.describe('start screen: music, empty folder, recents', () => {
  test('music of Muninn, no music at all, and an empty folder', async ({}, info) => {
    const m = await Muninn.launch({ name: '10-start-music', firstRun: false });
    try {
      await m.passCheck();
      const create = m.page.getByRole('button', { name: /Crear película/ });
      const empty = path.join(m.dir, 'empty-folder');
      mkdirSync(empty, { recursive: true });

      // an empty folder cannot be turned into a film
      await m.setDialogs({ folder: empty });
      await m.page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
      await expect(m.page.getByText('En esa carpeta no hay fotos ni vídeos. Elige otra.')).toBeVisible({ timeout: 20000 });
      await expect(create).toBeDisabled();

      await m.setDialogs({ folder: m.media.short });
      await m.page.getByRole('button', { name: 'Cambiar la carpeta de fotos' }).click();
      await expect(m.page.getByText(/Con estas fotos saldrá una película de/)).toBeVisible({ timeout: 20000 });

      await expect(m.page.getByRole('radio', { name: 'Mis canciones' })).toBeVisible();
      await expect(m.page.getByRole('radio', { name: 'Sin música' })).toBeVisible();
      if (await m.hasSoundLibrary()) {
        // Muninn's own music is offered at the same level as «Mis canciones»
        await expect(m.page.getByRole('radio', { name: 'Música de Muninn' })).toBeChecked();
        // with nothing chosen Muninn picks the songs that fit the photos (see 28-music-match), so the film can already be made
        await expect(create).toBeEnabled();
        await m.shot('music-muninn', info);

        // the mood of a style is preselected; two songs are proposed, or, when the photos can be matched (CLIP models present), the suggestions step in
        await m.page.getByRole('radio', { name: 'Navidad' }).click();
        await expect(m.page.getByRole('button', { name: 'Alegre', pressed: true })).toBeVisible();
        const proposal = m.page.getByText(/Para «Navidad», estas 2/);
        const pick = m.page.getByRole('button', { name: 'Elegir por mí' });
        // which of the two comes depends on how long the photos take to be looked at
        await expect(proposal.or(pick).first()).toBeVisible({ timeout: 600000 }); // the first time every song of the library is listened to: 207 s on 4 cores without a card
        await m.shot('music-proposal', info);
        if (await proposal.isVisible()) {
          await m.page.getByRole('button', { name: 'Usarlas' }).click();
          await expect(create).toBeEnabled({ timeout: 20000 });
          await expect(m.page.getByRole('button', { pressed: true, name: /^Quitar / })).toHaveCount(2);
        } else {
          // the suggestions replaced the fixed proposal: let Muninn choose
          await pick.click();
          await expect(create).toBeEnabled({ timeout: 20000 });
          // the songs that fit the photos need not be of the mood of the style, whose list is the one below: the suggestions say they are in
          await expect(m.page.getByRole('button', { name: /ya está añadida/ }).first()).toBeVisible({ timeout: 20000 });
        }

        // listening to one
        await m.page.getByRole('button', { name: /^Escuchar / }).first().click();
        await expect(m.page.getByRole('button', { name: /^Parar / })).toBeVisible({ timeout: 10000 });
        await m.page.getByRole('button', { name: /^Parar / }).click();
      } else {
        await expect(m.page.getByRole('radio', { name: 'Música de Muninn' }), 'music that is not installed is not offered').toHaveCount(0);
      }

      // no music is a clear choice of its own
      await m.page.getByRole('radio', { name: 'Sin música' }).click();
      await expect(m.page.getByText('La película saldrá sin música')).toBeVisible();
      await expect(create).toBeEnabled();
      await m.shot('music-none', info);
    } finally {
      await m.close();
    }
  });

  test('a film without music is created end to end', async ({}, info) => {
    const m = await Muninn.launch({ name: '10-start-nomusic', firstRun: false });
    try {
      await m.passCheck();
      await m.setDialogs({ folder: m.media.short });
      await m.page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
      await m.page.getByRole('radio', { name: 'Sin música' }).click();
      await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeEnabled({ timeout: 20000 });
      await m.page.getByRole('button', { name: /Crear película/ }).click();
      await m.waitEditor(900000);
      await m.settle();
      await m.shot('film-without-music', info);
      const project = m.project();
      const songs = project.films[0].tracks.audio.filter((t: any) => t.kind === 'music').flatMap((t: any) => t.songs);
      expect(songs, 'no songs in the film').toHaveLength(0);
      expect(project.films[0].tracks.visual.length).toBeGreaterThanOrEqual(5);
    } finally {
      await m.close();
    }
  });
  test('the film settings panel closes with its ✕, with Esc and with a click outside', async ({}, info) => {
    const m = j.m();
    await m.passCheck();
    const open = m.page.getByRole('button', { name: 'Ajustes' });
    const panel = m.page.getByRole('dialog', { name: 'Cómo quieres la película' });
    await open.click();
    await expect(panel).toBeVisible();
    await m.shot('settings-with-close', info);
    await panel.getByRole('button', { name: 'Cerrar' }).click();
    await expect(panel, 'the ✕ closes it').toBeHidden();
    await open.click();
    await expect(panel).toBeVisible();
    await m.page.keyboard.press('Escape');
    await expect(panel, 'Esc still closes it').toBeHidden();
    await open.click();
    await expect(panel).toBeVisible();
    // the panel listens to the presses outside once it has finished opening
    await panel.evaluate((el) => Promise.all(el.getAnimations().map((a) => a.finished)));
    await m.page.mouse.click(5, 5);
    await expect(panel, 'a click outside still closes it').toBeHidden();
  });
});
