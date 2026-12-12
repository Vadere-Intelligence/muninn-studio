import { expect, test } from '@playwright/test';
import { mkdirSync, readdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { probe } from '../lib/media-tools';

/**
 * «Ajustar a la música»: the button beside the film length makes the film exactly as long as its music (photos and transitions scale in
 * proportion, the video never changes), the mode keeps it fitted after later edits, undo takes the fit back in one step, and an impossible
 * fit says why and offers a way out. The films are written by the spec (no analysis needed).
 */
const j = journey({ name: '36-fit-music' });

interface Fixture {
  file: string;
}

/** A film of seven photos (5 s, 1 s transitions) and one 6 s video; the music is as long as asked. */
function writeFilm(m: ReturnType<typeof j.m>, name: string, photos: number, musicSongs: number[]): Fixture {
  const dir = m.media.short;
  const files = readdirSync(dir).filter((f) => /\.jpe?g$/i.test(f)).sort();
  const visual: any[] = [];
  for (let i = 0; i < photos; i++) {
    const file = path.join(dir, files[i % files.length]);
    const v = probe(file).video!;
    visual.push({ id: `c${String(i + 1).padStart(3, '0')}`, kind: 'photo', source: file, sourceWidth: v.width, sourceHeight: v.height, duration: 5, fit: 'contain-blur', transition: { name: 'fade', duration: 1 } });
  }
  const video = probe(m.media.video).video!;
  visual.push({ id: 'c900', kind: 'video', source: m.media.video, sourceWidth: video.width, sourceHeight: video.height, in: 0, duration: 6, fit: 'cover', hasAudio: true, volume: 1, transition: null });
  const songs = musicSongs.map((seconds, k) => ({ file: m.media.songs[k % m.media.songs.length], duration: Math.min(seconds, probe(m.media.songs[k % m.media.songs.length]).duration) }));
  const film = {
    id: 'f1',
    name,
    tracks: { visual, audio: [{ id: 'music', kind: 'music', volume: 1, crossfade: 2, songs }] },
    chapters: [],
    timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' },
    excluded: [],
  };
  const project = { version: 1, name, seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [film] };
  mkdirSync(m.projectsDir, { recursive: true });
  const file = path.join(m.projectsDir, `${name}.muninn.json`);
  writeFileSync(file, JSON.stringify(project, null, 2));
  return { file };
}

/** Visible seconds of every clip and the film length, from the autosaved project. */
function numbers(m: ReturnType<typeof j.m>): { visible: number[]; total: number; music: number; kinds: string[] } {
  const film = m.project().films[0];
  const clips: any[] = film.tracks.visual;
  const visible = clips.map((c, i) => c.duration - (i > 0 ? clips[i - 1].transition?.duration ?? 0 : 0) / 2 - (i < clips.length - 1 ? c.transition?.duration ?? 0 : 0) / 2);
  const songs: any[] = film.tracks.audio.find((t: any) => t.kind === 'music').songs;
  const crossfade = film.tracks.audio.find((t: any) => t.kind === 'music').crossfade ?? 0;
  return { visible, total: visible.reduce((a, b) => a + b, 0), music: songs.reduce((s, x) => s + x.duration, 0) - crossfade * (songs.length - 1), kinds: clips.map((c) => c.kind) };
}

const panel = (m: ReturnType<typeof j.m>) => m.page.getByTestId('fit-music-panel');

test.describe('fit to the music', () => {
  test('the button fits the film to the music, proportionally, and undo takes it back in one step @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const { file } = writeFilm(m, 'fit-uno', 7, [999, 999]);
    await m.openProject(file);
    const before = numbers(m);
    expect(Math.abs(before.total - before.music), 'the film starts out of step with the music').toBeGreaterThan(5);
    await m.shot('film-before', info);
    await page.getByText('Línea de tiempo', { exact: true }).click();
    await page.waitForTimeout(600);
    await m.shot('timeline-view-button', info);
    await page.getByText('Guion gráfico', { exact: true }).click();
    await page.waitForTimeout(400);

    await page.getByTestId('fit-music-button').click();
    await expect(panel(m)).toBeVisible();
    await expect(panel(m).getByTestId('fit-music-status')).toContainText('Película');
    await m.shot('panel-open-dark', info);
    await m.theme('light');
    await m.shot('panel-open-light', info);
    await m.theme('dark');

    await panel(m).getByTestId('fit-music-apply').click();
    await m.settle();
    const after = numbers(m);
    expect(after.total, 'exactly as long as the music').toBeCloseTo(after.music, 1);
    const video = after.kinds.indexOf('video');
    expect(after.visible[video], 'the video never changes').toBeCloseTo(before.visible[video], 1);
    const ratios = after.visible.map((v, i) => v / before.visible[i]).filter((_, i) => i !== video);
    expect(Math.max(...ratios) - Math.min(...ratios), 'every photo grew by the same factor').toBeLessThan(0.08);
    expect(Math.min(...ratios), 'the music was longer, so the photos grew').toBeGreaterThan(1.05);
    await expect(panel(m).getByTestId('fit-music-status')).toContainText('Ya duran lo mismo');
    await m.shot('fitted', info);
    expect(m.project().films[0].timing.fitToMusic ?? false, 'the button alone does not turn the mode on').toBe(false);

    await page.keyboard.press('Escape');
    await page.keyboard.press('Control+z');
    await m.settle();
    const undone = numbers(m);
    expect(undone.total, 'one undo takes the whole fit back').toBeCloseTo(before.total, 1);
  });

  test('«Mantener ajustada» keeps the film fitted when photos are removed, and a time given by hand keeps its proportion', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.getByTestId('fit-music-button').click();
    await panel(m).getByRole('radio', { name: 'Fotos', exact: true }).click();
    await panel(m).getByTestId('fit-music-keep').click();
    await m.settle();
    const on = numbers(m);
    expect(m.project().films[0].timing.fitToMusic).toBe(true);
    expect(m.project().films[0].timing.fitScope).toBe('photos');
    expect(on.total).toBeCloseTo(on.music, 1);
    await m.shot('mode-on-photos', info);
    await page.keyboard.press('Escape');

    // Take a photo out: the rest stretch to fill the music again.
    await m.tiles().nth(2).click();
    await page.keyboard.press('Delete');
    await m.settle();
    const fewer = numbers(m);
    expect(fewer.kinds.length).toBe(on.kinds.length - 1);
    expect(fewer.total, 'still exactly as long as the music').toBeCloseTo(fewer.music, 1);
    expect(fewer.visible[0]).toBeGreaterThan(on.visible[0]);
    await m.shot('photo-removed-still-fitted', info);

    // Give one photo more time by hand: the others keep the same share of what is left.
    await m.tiles().nth(1).click();
    await page.waitForTimeout(500);
    await m.inspectorTab('Básico');
    const slider = page.getByRole('slider', { name: 'Duración' });
    await slider.focus();
    for (let i = 0; i < 4; i++) {
      await page.keyboard.press('ArrowRight');
    }
    await m.settle();
    const edited = numbers(m);
    expect(edited.total).toBeCloseTo(edited.music, 1);
    expect(edited.visible[1], 'the photo that was given more time has more').toBeGreaterThan(edited.visible[0]);
    await m.shot('hand-time-kept', info);

    // Turning the mode off leaves the times as they are.
    await page.keyboard.press('Escape');
    await page.getByTestId('fit-music-button').click();
    await panel(m).getByTestId('fit-music-keep').click();
    await m.settle();
    const off = numbers(m);
    expect(m.project().films[0].timing.fitToMusic).toBe(false);
    off.visible.forEach((v, i) => expect(v).toBeCloseTo(edited.visible[i], 1));
  });

  test('too many photos for the music: it says so and offers a way out', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    const { file } = writeFilm(m, 'fit-dos', 40, [14]);
    await m.openProject(file);
    await page.getByTestId('fit-music-button').click();
    // the song is cut to 14 s: the panel offers the whole song first, and the music as it sounds now below
    await expect(panel(m).getByTestId('fit-music-status')).toContainText('se cortan');
    await panel(m).getByTestId('fit-music-apply-current').click();
    await m.settle();
    const crowded = numbers(m);
    expect(crowded.total, 'it gets as close as the limits allow, never under 1 s a photo').toBeGreaterThan(crowded.music);
    crowded.visible.filter((_, i) => crowded.kinds[i] !== 'video').forEach((v) => expect(v).toBeGreaterThan(0.95));
    const problem = panel(m).getByTestId('fit-music-problem');
    await expect(problem).toBeVisible();
    await expect(problem).toContainText('Hay demasiadas fotos para esta música');
    await m.shot('too-many-photos', info);
    await m.theme('light');
    await m.shot('too-many-photos-light', info);
    await m.theme('dark');

    await panel(m).getByTestId('fit-music-drop').click();
    await m.settle();
    const fewer = numbers(m);
    expect(fewer.kinds.length).toBeLessThan(crowded.kinds.length);
    expect(Math.abs(fewer.total - fewer.music), 'after leaving some photos out the film matches the music').toBeLessThan(1.2);
    await m.shot('photos-left-out', info);
  });

  test('music shorter than the videos: the video is never cut and «Repetir la música» solves it', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    const { file } = writeFilm(m, 'fit-tres', 1, [4]);
    await m.openProject(file);
    await page.getByTestId('fit-music-button').click();
    await panel(m).getByTestId('fit-music-apply-current').click();
    await m.settle();
    const short = numbers(m);
    const video = short.kinds.indexOf('video');
    expect(short.visible[video], 'the video keeps its time').toBeCloseTo(5.5, 1);
    await expect(panel(m).getByTestId('fit-music-problem')).toContainText('La música es más corta que los vídeos');
    await m.shot('music-shorter-than-videos', info);

    await panel(m).getByTestId('fit-music-repeat').click();
    await m.settle();
    const repeated = numbers(m);
    expect(repeated.music).toBeGreaterThan(short.music);
    expect(repeated.total, 'repeating the music fits the film to it in the same step').toBeCloseTo(repeated.music, 1);
    const fitted = repeated;
    expect(fitted.visible[video], 'still the same video').toBeCloseTo(5.5, 1);
    await m.shot('after-repeating', info);
  });
});
