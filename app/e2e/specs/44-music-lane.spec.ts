import { expect, test } from '@playwright/test';
import { mkdirSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { probe, run } from '../lib/media-tools';
import { heardSong, watchPlayers } from '../lib/heard';

/**
 * The music lane of the timeline: the songs sit side by side with their crossfade marked on the seam (they used to be drawn covering each other),
 * a click selects one, dragging it or its menu reorders the playlist, and Supr takes it out with an undo. The film is written by the spec.
 * Then the list of the sound panel with a long playlist: every song can be heard, moved and taken out, and the film is put together again on the new music.
 */
const j = journey({ name: '44-music-lane' });

/** Seven photos and the two library songs (20 and 15 s), fitted to the music so the playlist stays as written; a 4 s crossfade, more than a quarter of 15 s. */
function writeFilm(m: ReturnType<typeof j.m>, name: string): string {
  const dir = m.media.short;
  const files = readdirSync(dir).filter((f) => /\.jpe?g$/i.test(f)).sort();
  const visual: any[] = [];
  for (let i = 0; i < 7; i++) {
    const file = path.join(dir, files[i % files.length]);
    const v = probe(file).video!;
    visual.push({ id: `c${String(i + 1).padStart(3, '0')}`, kind: 'photo', source: file, sourceWidth: v.width, sourceHeight: v.height, duration: 5, fit: 'contain-blur', transition: { name: 'fade', duration: 1 } });
  }
  const songs = [20, 15].map((seconds, k) => ({ file: m.media.songs[k]!, duration: Math.min(seconds, probe(m.media.songs[k]!).duration) }));
  const film = {
    id: 'f1',
    name,
    tracks: { visual, audio: [{ id: 'music', kind: 'music', volume: 1, crossfade: 4, songs }] },
    chapters: [],
    timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto', fitToMusic: true },
    excluded: [],
  };
  const project = { version: 1, name, seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [film] };
  mkdirSync(m.projectsDir, { recursive: true });
  const file = path.join(m.projectsDir, `${name}.muninn.json`);
  writeFileSync(file, JSON.stringify(project, null, 2));
  return file;
}

/** 29 songs of 20 s with different tempos (one of them ALAC, which the interface cannot play as it is) under 60 scenes; the last one is cut short, as the automatic edit does. */
function writeLongFilm(m: ReturnType<typeof j.m>, name: string): { file: string; songs: string[] } {
  const file = writeFilm(m, name);
  const dir = path.join(m.dir, 'songs');
  mkdirSync(dir, { recursive: true });
  const songs = Array.from({ length: 29 }, (_, k) => {
    const alac = k === 1;
    const song = path.join(dir, `Canción ${String(k + 1).padStart(2, '0')}${k === 2 ? ' con un nombre muy largo que no cabe en el panel de sonido' : ''}.${alac ? 'm4a' : 'mp3'}`);
    const beat = 0.4 + k * 0.01;
    run('ffmpeg', ['-v', 'error', '-y', '-f', 'lavfi', '-i', `aevalsrc=0.6*sin(2*PI*${200 + k * 20}*t)*exp(-12*mod(t\\,${beat})):d=20:s=44100`, '-c:a', alac ? 'alac' : 'libmp3lame', song]);
    return song;
  });
  const project = JSON.parse(readFileSync(file, 'utf8'));
  const film = project.films[0];
  film.tracks.visual = Array.from({ length: 60 }, (_, i) => ({ ...film.tracks.visual[i % 7], id: `c${String(i + 1).padStart(3, '0')}`, duration: 8 }));
  film.tracks.audio[0].crossfade = 2;
  film.tracks.audio[0].songs = songs.map((f, k) => ({ file: f, duration: k === 28 ? 9 : 20 }));
  film.timing = { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' };
  writeFileSync(file, JSON.stringify(project, null, 2));
  return { file, songs };
}

/** Length of the film and of its music in the saved project, seconds. */
function lengths(m: ReturnType<typeof j.m>): { film: number; music: number } {
  const film = m.project().films[0];
  const clips: any[] = film.tracks.visual;
  const track = film.tracks.audio.find((t: any) => t.kind === 'music');
  return {
    film: clips.reduce((sum, c) => sum + c.duration, 0) - clips.slice(0, -1).reduce((sum, c) => sum + (c.transition?.duration ?? 0), 0),
    music: track.songs.reduce((sum: number, s: any) => sum + s.duration, 0) - (track.songs.length - 1) * (track.crossfade ?? 0),
  };
}

function music(m: ReturnType<typeof j.m>): { files: string[]; crossfade: number } {
  const track = m.project().films[0].tracks.audio.find((t: any) => t.kind === 'music');
  return { files: track.songs.map((s: any) => s.file), crossfade: track.crossfade ?? 0 };
}

test.describe('music lane of the timeline', () => {
  test('songs side by side, select, drag, menu, delete and undo @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.openProject(writeFilm(m, 'pista-musica'));
    await m.settle();
    const [first, second] = m.media.songs as [string, string];
    expect(music(m).crossfade, 'opening a film changes nothing in it').toBe(4);

    await page.getByRole('tab', { name: 'Línea de tiempo' }).click();
    const songs = page.locator('[data-song]');
    await expect(songs).toHaveCount(2);
    const a = (await songs.nth(0).boundingBox())!;
    const b = (await songs.nth(1).boundingBox())!;
    expect(a.x + a.width, 'the two songs do not cover each other').toBeLessThanOrEqual(b.x + 1);
    await expect(page.locator('[data-crossfade="0"]')).toHaveCount(1);
    await m.shot('lane', info);

    // A click selects the song.
    await songs.nth(0).click();
    await expect(songs.nth(0)).toHaveAttribute('aria-pressed', 'true');

    // Dragging the first song past the middle of the second puts it last.
    await page.mouse.move(a.x + a.width / 2, a.y + a.height / 2);
    await page.mouse.down();
    await page.mouse.move(b.x + b.width * 0.75, b.y + b.height / 2, { steps: 12 });
    await m.shot('dragging', info);
    await page.mouse.up();
    await m.settle();
    expect(music(m).files).toEqual([second, first]);
    // Once the film is edited the crossfade is at most a quarter of the shortest song, as when the director makes it.
    expect(music(m).crossfade).toBeLessThanOrEqual(15 * 0.25 + 0.01);

    // Its menu moves it back.
    await songs.nth(1).click({ button: 'right' });
    await page.getByRole('menuitem', { name: 'Mover antes' }).click();
    await m.settle();
    expect(music(m).files).toEqual([first, second]);

    // Supr takes the selected song out, with an undo.
    await songs.nth(1).click();
    await expect(songs.nth(1)).toHaveAttribute('aria-pressed', 'true');
    await page.keyboard.press('Delete');
    await expect(page.getByText(/Canción quitada/).first()).toBeVisible();
    await m.settle();
    expect(music(m).files).toEqual([first]);
    await m.shot('removed', info);
    await page.keyboard.press('Control+z');
    await m.settle();
    expect(music(m).files).toEqual([first, second]);

    // The only song left cannot be removed (the film keeps its music).
    await songs.nth(1).click();
    await page.keyboard.press('Backspace');
    await m.settle();
    await songs.nth(0).click();
    await page.keyboard.press('Delete');
    await expect(page.getByText(/Es la única canción/)).toBeVisible();
    expect(music(m).files).toEqual([first]);
  });

  test('the list of the sound panel: hear, move, take out and add songs, and the film follows the new music @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const { file, songs } = writeLongFilm(m, 'muchas-canciones');
    await m.openProject(file);
    await m.settle();
    await page.getByRole('button', { name: /^29 canciones$/ }).click();
    const box = page.getByTestId('film-songs');
    const rows = box.getByRole('listitem');
    await expect(rows).toHaveCount(29);
    await expect(rows.first()).toBeInViewport();
    await m.shot('panel', info);

    // Each song can be heard, one at a time; the ALAC one too. Playing the film stops it.
    await watchPlayers(page);
    await rows.nth(0).getByRole('button', { name: /^Escuchar/ }).click();
    await expect.poll(async () => (await heardSong(page))?.time ?? 0, { timeout: 20000 }).toBeGreaterThan(0.3);
    const first = (await heardSong(page))!.src;
    await rows.nth(1).getByRole('button', { name: /^Escuchar/ }).click();
    await expect.poll(async () => (await heardSong(page))?.src ?? first, { timeout: 20000 }).toMatch(/-decoded\.flac/);
    await expect.poll(async () => (await heardSong(page))?.time ?? 0).toBeGreaterThan(0.3);
    await expect(box.getByRole('button', { name: /^Parar/ })).toHaveCount(1);
    await m.shot('panel-listening', info);
    await page.evaluate(() => window.__muninn!.play());
    await expect.poll(() => heardSong(page)).toBeNull();
    await expect(box.getByRole('button', { name: /^Parar/ })).toHaveCount(0);
    await page.evaluate(() => window.__muninn!.pause());

    // The arrow keys move a song and keep hold of it; two quick presses are two places.
    await rows.nth(0).getByRole('button', { name: /^Mover/ }).focus();
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await expect(rows.nth(2).getByRole('button', { name: /^Mover/ })).toBeFocused();
    await m.settle();
    expect(music(m).files.slice(0, 4)).toEqual([songs[1], songs[2], songs[0], songs[3]]);
    expect(music(m).files, 'moving a song leaves none out').toHaveLength(29);
    let now = lengths(m);
    expect(Math.abs(now.film - now.music), 'the film ends with its music').toBeLessThan(0.2);

    // The last song, cut short where the pictures ended, is dragged before the third: it plays whole again and the film grows with it.
    await rows.nth(28).scrollIntoViewIfNeeded();
    const cut = m.project().films[0].tracks.audio[0].songs[28].duration;
    await rows.nth(28).dragTo(rows.nth(24));
    await m.settle();
    const moved = m.project().films[0].tracks.audio[0].songs;
    expect(moved[24].file).toBe(songs[28]);
    expect(moved[24].duration).toBeCloseTo(20, 0);
    now = lengths(m);
    expect(Math.abs(now.film - now.music)).toBeLessThan(0.2);
    // one undo takes back the song and the new cuts
    await page.keyboard.press('Control+z');
    await m.settle();
    expect(m.project().films[0].tracks.audio[0].songs[28].file).toBe(songs[28]);
    expect(m.project().films[0].tracks.audio[0].songs[28].duration).toBeCloseTo(cut, 1);
    expect(Math.abs(lengths(m).film - lengths(m).music)).toBeLessThan(0.2);

    // Taken out, with an undo.
    const before = lengths(m).film;
    await rows.nth(5).getByRole('button', { name: /^Quitar/ }).click();
    await expect(rows).toHaveCount(28);
    await m.settle();
    expect(music(m).files).not.toContain(songs[5]);
    expect(lengths(m).film, 'a film with less music is shorter').toBeLessThan(before - 5);
    await page.getByRole('button', { name: 'Deshacer', exact: true }).last().click();
    await expect(rows).toHaveCount(29);
    await m.settle();
    expect(music(m).files).toContain(songs[5]);

    // «Añadir las mías» puts a song at the end, whole, and the film takes its time.
    await m.setDialogs({ songs: [m.media.songs[1]!] });
    await box.getByRole('button', { name: 'Añadir las mías' }).click();
    await expect(rows).toHaveCount(30);
    await m.settle();
    const last = m.project().films[0].tracks.audio[0].songs.at(-1);
    expect(last.file).toBe(m.media.songs[1]);
    expect(last.duration).toBeCloseTo(25, 0);
    now = lengths(m);
    expect(now.film).toBeGreaterThan(before + 15);
    expect(Math.abs(now.film - now.music)).toBeLessThan(0.2);
    await m.shot('panel-added', info);
  });

  test('leaving right after moving a song leaves the film made on the new order, and no later edit loses a song', async () => {
    const m = j.m();
    const page = m.page;
    const { file, songs } = writeLongFilm(m, 'salir-enseguida');
    const project = JSON.parse(readFileSync(file, 'utf8'));
    // (over the scene c030: 29 scenes of 8 s, each one a second under the next)
    project.films[0].textItems = [{ id: 't1', text: 'Aquí', anchor: 'time', start: 29 * 7 + 2, duration: 1.5 }];
    writeFileSync(file, JSON.stringify(project, null, 2));
    await m.openProject(file);
    await m.settle();
    await page.getByRole('button', { name: /^29 canciones$/ }).click();
    const rows = page.getByTestId('film-songs').getByRole('listitem');
    await rows.nth(28).getByRole('button', { name: /^Mover/ }).focus();
    // the way out is pressed before the engine has had time to answer, as a quick hand would
    await page.evaluate(() => {
      const home = document.querySelector<HTMLElement>('button[aria-label="Volver al inicio"]')!;
      document.activeElement!.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true, cancelable: true }));
      home.click();
    });
    await expect(page.getByRole('button', { name: /Crear película/ })).toBeVisible({ timeout: 60000 });
    const saved = m.project().films[0].tracks.audio[0].songs;
    expect(saved.map((s: any) => s.file)).toEqual([...songs.slice(0, 27), songs[28], songs[27]]);
    expect(Math.min(...saved.map((s: any) => s.duration)), 'every song has its length').toBeGreaterThan(5);
    expect(Math.abs(lengths(m).film - lengths(m).music), 'and the film ends with them').toBeLessThan(0.2);

    await m.openProject(file);
    await m.tiles().nth(3).click();
    await page.keyboard.press('Delete');
    await m.settle();
    expect(m.project().films[0].tracks.visual).toHaveLength(59);
    expect(music(m).files).toHaveLength(29);

    // five scenes taken out and out of the film at once: what is on a later scene is still on it, in the file and when the film opens again
    const at = (film: any): { scene: string; ids: string[] } => ({ scene: film.timedTo.scenes.findLast((s: any) => s.start <= film.textItems[0].start + 0.05).id, ids: film.timedTo.scenes.map((s: any) => s.id) });
    const scenes = (film: any): string[] => film.tracks.visual.map((c: any) => c.id);
    expect(at(m.project().films[0]).scene).toBe('c030');
    await m.tiles().nth(10).click();
    await m.tiles().nth(14).click({ modifiers: ['Shift'] });
    await page.evaluate(() => {
      const home = document.querySelector<HTMLElement>('button[aria-label="Volver al inicio"]')!;
      window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Delete', bubbles: true, cancelable: true }));
      home.click();
    });
    await expect(page.getByRole('button', { name: /Crear película/ })).toBeVisible({ timeout: 60000 });
    const left = m.project().films[0];
    expect(scenes(left)).toHaveLength(54);
    expect(at(left)).toEqual({ scene: 'c030', ids: scenes(left) });
    expect(Math.abs(lengths(m).film - lengths(m).music)).toBeLessThan(0.2);

    // a file written halfway all the same (a crash) is put right when it opens, and stays right with the next edit
    const half = m.project();
    half.films[0].tracks.visual.splice(5, 8);
    // (another file: the editor may still be writing the last thing in its own)
    const crashed = path.join(m.projectsDir, 'a-medias.muninn.json');
    writeFileSync(crashed, JSON.stringify(half, null, 2));
    await m.openProject(crashed);
    await m.tiles().nth(2).click();
    await page.keyboard.press('Delete');
    await m.settle();
    const right = m.project().films[0];
    expect(scenes(right)).toHaveLength(45);
    expect(at(right)).toEqual({ scene: 'c030', ids: scenes(right) });
  });

  test('with a fixed time for the photos, a song that does not fit is said, with the way to make room for it', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const file = writeFilm(m, 'tiempo-fijo');
    const project = JSON.parse(readFileSync(file, 'utf8'));
    project.films[0].timing = { photoSeconds: 3, snapToBeat: true, transitionSeconds: 'auto' };
    project.films[0].tracks.audio[0].songs = [{ file: m.media.songs[0], duration: 21 }];
    writeFileSync(file, JSON.stringify(project, null, 2));
    await m.openProject(file);
    await m.settle();
    await page.getByRole('button', { name: /^1 canción$/ }).click();
    await m.setDialogs({ songs: [m.media.songs[1]!] });
    await page.getByTestId('film-songs').getByRole('button', { name: 'Añadir las mías' }).click();
    await expect(page.getByText(/no ha entrado: la película dura/)).toBeVisible({ timeout: 60000 });
    await m.shot('left-out', info);
    await m.settle();
    expect(music(m).files).toEqual([m.media.songs[0]]);
    await page.getByTestId('songs-left-out').getByRole('button', { name: 'Alargar la película' }).click();
    await expect(page.getByTestId('film-songs').getByRole('listitem')).toHaveCount(2);
    await m.settle();
    expect(music(m).files).toEqual([...m.media.songs]);
  });

  test('with a fixed time for the photos, a song that repeats to fill the film is said to, and is never taken for one of the songs', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const { file, songs } = writeLongFilm(m, 'se-repite');
    const project = JSON.parse(readFileSync(file, 'utf8'));
    const film = project.films[0];
    film.timing = { photoSeconds: 3, snapToBeat: true, transitionSeconds: 'auto' };
    film.tracks.visual = film.tracks.visual.slice(0, 14).map((c: any) => ({ ...c, duration: 4 }));
    film.tracks.audio[0].songs = songs.slice(0, 2).map((f) => ({ file: f, duration: 20 }));
    writeFileSync(file, JSON.stringify(project, null, 2));
    await m.openProject(file);
    await m.settle();
    await page.getByRole('button', { name: /^\d+ canci/ }).click();
    const box = page.getByTestId('film-songs');
    const rows = box.getByRole('listitem');
    const notice = page.getByTestId('songs-left-out');
    const add = async (more: string[]): Promise<void> => {
      await m.setDialogs({ songs: more });
      await box.getByRole('button', { name: 'Añadir las mías' }).click();
      await expect(notice).toBeVisible({ timeout: 60000 });
      await m.settle();
    };
    await add(songs.slice(2, 6));
    await rows.first().getByRole('button', { name: /^Quitar/ }).click();
    await m.settle();
    await expect(notice, 'the notice speaks of the list of before').toHaveCount(0);
    const saved = (): any[] => m.project().films[0].tracks.audio[0].songs;
    const own = saved().filter((s) => !s.repeat).length;
    expect(saved().length, 'the engine fills the film').toBeGreaterThan(own);
    await expect(box).toContainText(`${own} canci`);
    await expect(rows.last()).toContainText('Se repite');
    await expect(rows.last().getByRole('button')).toHaveCount(1);
    await m.shot('repeat', info);

    // an undo of a song that did not fit takes its notice away too
    await add(songs.slice(6, 8));
    await page.keyboard.press('Control+z');
    await expect(notice).toHaveCount(0);
    await m.settle();

    await add(songs.slice(3, 6));
    const before = saved().filter((s) => !s.repeat).map((s) => s.file);
    await notice.getByRole('button', { name: 'Alargar la película' }).click();
    await expect(rows.last()).not.toContainText('Se repite');
    await m.settle();
    expect(music(m).files).toEqual([...before, ...songs.slice(3, 6).filter((f) => !before.includes(f))]);
    expect(saved().some((s) => s.repeat)).toBe(false);
  });
});
