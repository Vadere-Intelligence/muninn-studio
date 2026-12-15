import { expect, test } from '@playwright/test';
import { mkdirSync, readdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { probe } from '../lib/media-tools';

/**
 * The music lane of the timeline: the songs sit side by side with their crossfade marked on the seam (they used to be drawn covering each other),
 * a click selects one, dragging it or its menu reorders the playlist, and Supr takes it out with an undo. The film is written by the spec.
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
});
