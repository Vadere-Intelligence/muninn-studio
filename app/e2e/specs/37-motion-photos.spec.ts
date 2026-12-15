import { expect, test } from '@playwright/test';
import { spawnSync } from 'node:child_process';
import { readdirSync, writeFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { journey, type Muninn } from '../lib/app';
import { BLOCK_RGB, makeMotionFolder, type MotionFolder } from '../lib/motion';
import { frameAt, fractionNear, probe } from '../lib/media-tools';

/**
 * Motion photos (Samsung, Google and Apple Live Photos): the library marks them, the inspector gives each scene «Foto fija», «Movimiento» or
 * «Movimiento y foto», the film has a default for all of them, the clip plays in the preview and in the exported file, and its sound can be kept.
 * The photos are made by the spec: ordinary pictures with a clip glued to them the way each phone does it; the clip has a cyan block that
 * crosses the picture (the still photo has none), so what is on screen says whether the clip or the photo is showing.
 */
let folder: MotionFolder;

/** The picture with little colour: the cyan of the block must be nowhere else, and the test cards of the library made with ffmpeg have it. */
function muted(photo: string, dir: string): string {
  mkdirSync(dir, { recursive: true });
  const out = path.join(dir, path.basename(photo));
  const r = spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', photo, '-vf', 'hue=s=0.3', '-frames:v', '1', '-q:v', '2', out]);
  if (r.status !== 0) {
    throw new Error(`could not mute ${photo}: ${r.stderr}`);
  }
  return out;
}

const j = journey({ name: '37-motion-photos' }, async (m) => {
  const photos = readdirSync(m.media.short)
    .filter((f) => /\.jpe?g$/i.test(f))
    .sort()
    .map((f) => muted(path.join(m.media.short, f), path.join(m.dir, 'muted')));
  folder = makeMotionFolder(path.join(m.dir, 'motion'), photos);
});

const SCENE = 5;

/** Writes the film: plain photo, the Samsung photo, the Pixel photo, a plain photo. Every scene is 5 s with a 1 s fade. */
function writeFilm(m: Muninn, name: string): string {
  const visual: any[] = [];
  const add = (file: string, extra: Record<string, unknown> = {}): void => {
    visual.push({ id: `c${String(visual.length + 1).padStart(3, '0')}`, kind: 'photo', source: file, sourceWidth: 1600, sourceHeight: 1067, duration: SCENE, fit: 'contain-blur', transition: { name: 'fade', duration: 1 }, ...extra });
  };
  const spec = (f: typeof folder.samsung, kind: string): Record<string, unknown> => ({ kind, offset: f.offset, length: f.length, keyTime: f.keyTime, seconds: f.seconds, hasAudio: true, width: f.width, height: f.height, fps: 15, sound: false, volume: 1, stabilize: false });
  add(folder.plain[0]!);
  add(folder.samsung.path, { motion: spec(folder.samsung, 'samsung') });
  add(folder.pixel.path, { motion: spec(folder.pixel, 'google') });
  add(folder.plain[1]!);
  visual[visual.length - 1].transition = null;
  const film = {
    id: 'f1',
    name,
    tracks: { visual, audio: [{ id: 'music', kind: 'music', volume: 1, crossfade: 0, songs: [{ file: m.media.songs[0], duration: 20 }] }] },
    chapters: [],
    timing: { photoSeconds: SCENE, snapToBeat: false, transitionSeconds: 1 },
    excluded: [],
    fadeIn: 0,
    fadeOut: 0.3,
  };
  const project = { version: 1, name, seed: 1, style: 'soft', output: { width: 1280, height: 720, fps: { num: 25, den: 1 } }, films: [film] };
  mkdirSync(m.projectsDir, { recursive: true });
  const file = path.join(m.projectsDir, `${name}.muninn.json`);
  writeFileSync(file, JSON.stringify(project, null, 2));
  return file;
}

/** What the preview shows at `at` seconds: the fraction of the preview that is the cyan block. */
async function block(m: Muninn, at: number, label: string): Promise<number> {
  await m.seek(at, 1500);
  const shot = await m.shot(label);
  const box = await m.page.getByLabel('Vista previa de la película').boundingBox();
  if (!box) {
    throw new Error('the preview is not on screen');
  }
  const [innerWidth] = (await m.page.evaluate(() => [window.innerWidth])) as [number];
  const imageWidth = probe(shot).video!.width;
  const k = imageWidth / innerWidth;
  const file = path.join(m.dir, 'frames', `${label}.png`);
  mkdirSync(path.dirname(file), { recursive: true });
  const crop = `crop=${Math.round(box.width * k)}:${Math.round(box.height * k)}:${Math.round(box.x * k)}:${Math.round(box.y * k)}`;
  const r = spawnSync('ffmpeg', ['-v', 'error', '-y', '-i', shot, '-vf', crop, '-frames:v', '1', file]);
  if (r.status !== 0) {
    throw new Error(`could not crop the preview: ${r.stderr}`);
  }
  return fractionNear(frameAt(file, 0, { width: 320 }), BLOCK_RGB, 70);
}

/** Where scene `index` starts in the film (seconds), from the plan the server computes. */
async function startOf(m: Muninn, index: number): Promise<number> {
  return m.sceneClip(await m.plan(), index).at;
}

const modeRadio = (m: Muninn, name: string) => m.page.getByRole('radio', { name, exact: true });

test.describe('motion photos', () => {
  test('the library marks the photos that carry a clip and counts them @smoke', async ({}, info) => {
    const m = j.m();
    await m.passCheck();
    await m.page.getByRole('button', { name: /Biblioteca/ }).click();
    await m.setDialogs({ folder: folder.dir });
    await m.page.getByRole('button', { name: /Añadir una carpeta/ }).first().click();
    await expect(m.page.getByTestId('library-count')).toContainText(/(^|\D)6 resultados/, { timeout: 60000 });
    await expect(m.page.getByRole('status').filter({ hasText: /Mirando|Leyendo|Aprendiendo|Agrupando/ })).toHaveCount(0, { timeout: 240000 });
    await expect(m.page.getByTestId('motion-summary')).toContainText('3 fotos en movimiento');
    // the Samsung, the Pixel and the Live Photo have the mark; the plain photos and the MOV do not
    await expect(m.page.getByRole('img', { name: 'Foto en movimiento' })).toHaveCount(3);
    await m.shot('library-motion-badges-dark', info);
    await m.theme('light');
    await m.shot('library-motion-badges-light', info);
    await m.theme('dark');
    await m.page.getByTestId('library-cell').first().click();
    await m.page.waitForTimeout(400);
  });

  test('a scene that carries a clip is a photo until the person chooses otherwise', async ({}, info) => {
    const m = j.m();
    await m.openProject(writeFilm(m, 'movimiento'));
    await expect(m.tiles()).toHaveCount(4);
    // nothing in the film plays a clip: no badge, and the project says nothing about it
    await expect(m.page.getByRole('img', { name: 'Reproduce su clip', exact: true })).toHaveCount(0);
    expect(m.project().films[0].motionPhotos ?? null).toBeNull();
    await m.tiles().nth(1).click();
    await m.page.waitForTimeout(800);
    await m.inspectorTab('Básico');
    await expect(m.page.getByText('Foto en movimiento', { exact: true }).first()).toBeVisible();
    await expect(modeRadio(m, 'Foto fija')).toBeChecked();
    await m.shot('inspector-motion-still-dark', info);
    await m.theme('light');
    await m.shot('inspector-motion-still-light', info);
    await m.theme('dark');
    // the plain photo has no such section
    await m.tiles().nth(0).click();
    await m.page.waitForTimeout(600);
    await expect(m.page.getByText('Foto en movimiento', { exact: true })).toHaveCount(0);
    const second = await startOf(m, 1);
    const still = await block(m, 0.5, 'still-photo');
    expect(still, 'the photo is a photo: no block anywhere').toBeLessThan(0.002);
    await m.tiles().nth(1).click();
    await m.page.waitForTimeout(600);
    const stillScene = await block(m, second + 1.3, 'samsung-as-still');
    expect(stillScene, 'in «Foto fija» the clip does not play').toBeLessThan(0.002);
  });

  test('«Movimiento y foto»: the clip plays, then the scene holds on the photo', async ({}, info) => {
    const m = j.m();
    await m.tiles().nth(1).click();
    await m.page.waitForTimeout(600);
    await modeRadio(m, 'Movimiento y foto').click();
    await m.settle();
    expect(m.visualTrack()[1].motion.mode).toBe('motion-still');
    expect(m.visualTrack()[2].motion.mode ?? null, 'the other scene is not touched').toBeNull();
    await expect(m.page.getByRole('img', { name: 'Reproduce su clip y luego la foto', exact: true })).toHaveCount(1);
    await expect(m.page.getByText(/dura como mínimo lo que el clip/)).toBeVisible();
    await m.shot('inspector-motion-then-still', info);
    // the scene starts where the first one's fade into it begins; the clip is clear of the fade after a second
    const second = await startOf(m, 1);
    const during = await block(m, second + 1.3, 'samsung-clip-playing');
    expect(during, 'the block of the clip is on screen while the clip plays').toBeGreaterThan(0.003);
    await m.shot('preview-clip-playing', info);
    const after = await block(m, second + 4.0, 'samsung-holding');
    expect(after, 'after the clip only the photo is left').toBeLessThan(0.002);
    await m.shot('preview-holding-on-the-photo', info);
    // the scene lasts at least as long as its clip and a short hold
    const clip = m.visualTrack()[1];
    expect(clip.duration).toBeGreaterThanOrEqual(3.8);
  });

  test('«Movimiento»: the clip is the scene, and its last frame holds if the scene is longer', async ({}, info) => {
    const m = j.m();
    await modeRadio(m, 'Movimiento').click();
    await m.settle();
    expect(m.visualTrack()[1].motion.mode).toBe('motion');
    await expect(m.page.getByRole('img', { name: 'Reproduce su clip', exact: true })).toHaveCount(1);
    const second = await startOf(m, 1);
    const playing = await block(m, second + 1.3, 'motion-playing');
    expect(playing).toBeGreaterThan(0.003);
    // the clip (3 s) is over and its last frame, with the block at the edge, is still there
    const held = await block(m, second + 4.0, 'motion-last-frame-held');
    expect(held, 'in «Movimiento» the scene keeps the last frame of the clip').toBeGreaterThan(0.001);
    await m.shot('preview-motion-last-frame', info);
  });

  test('a time given by hand is never shorter than the clip', async ({}, info) => {
    const m = j.m();
    await m.inspectorTab('Básico');
    const slider = m.page.getByRole('slider', { name: 'Duración' });
    await slider.focus();
    await m.page.keyboard.press('Home');
    await m.settle();
    const clips: any[] = m.visualTrack();
    const visible = clips[1].duration - (clips[0].transition?.duration ?? 0) / 2 - (clips[1].transition?.duration ?? 0) / 2;
    expect(visible, 'the scene lasts at least as long as the clip of «Movimiento»').toBeGreaterThanOrEqual(2.95);
    await m.shot('duration-at-its-minimum', info);
  });

  test('the film has a default for every motion photo, and a scene can go back to following it', async ({}, info) => {
    const m = j.m();
    await m.page.keyboard.press('Escape');
    await m.page.getByRole('button', { name: 'Ajustes' }).click();
    await m.page.waitForTimeout(500);
    await m.settingsFold('Fotos en movimiento');
    const fold = m.page.getByTestId('fold-motion');
    await expect(fold).toBeVisible();
    await fold.getByRole('radio', { name: 'Movimiento y foto', exact: true }).click();
    await m.settle();
    expect(m.project().films[0].motionPhotos).toBe('motion-still');
    // the Pixel scene had no choice of its own: it follows the film; the Samsung scene kept «Movimiento»
    expect(m.visualTrack()[2].motion.mode ?? null).toBeNull();
    expect(m.visualTrack()[1].motion.mode).toBe('motion');
    await expect(m.page.getByRole('img', { name: 'Reproduce su clip y luego la foto', exact: true })).toHaveCount(1);
    await expect(m.page.getByRole('img', { name: 'Reproduce su clip', exact: true })).toHaveCount(1);
    await m.shot('film-default-motion-then-still', info);
    const third = await startOf(m, 2);
    expect(await block(m, third + 1.3, 'pixel-follows-the-film'), 'the Pixel clip plays because the film says so').toBeGreaterThan(0.003);

    await m.tiles().nth(1).click();
    await m.page.waitForTimeout(600);
    await m.page.getByRole('button', { name: 'Seguir a la película' }).click();
    await m.settle();
    expect(m.visualTrack()[1].motion.mode ?? null).toBeNull();
    await expect(m.page.getByRole('img', { name: 'Reproduce su clip y luego la foto', exact: true })).toHaveCount(2);

    await m.page.keyboard.press('Escape');
    await m.page.getByRole('button', { name: 'Ajustes' }).click();
    await m.page.waitForTimeout(500);
    await m.settingsFold('Fotos en movimiento');
    await m.page.getByTestId('fold-motion').getByRole('radio', { name: 'Fijas', exact: true }).click();
    await m.settle();
    expect(m.project().films[0].motionPhotos ?? null).toBeNull();
    await expect(m.page.getByRole('img', { name: /Reproduce su clip/ })).toHaveCount(0);
  });

  test('the clip keeps its sound only when asked, and the film gets its original track', async ({}, info) => {
    const m = j.m();
    await m.tiles().nth(1).click();
    await m.page.waitForTimeout(600);
    await modeRadio(m, 'Movimiento y foto').click();
    await m.settle();
    expect(m.project().films[0].tracks.audio.some((t: any) => t.kind === 'original')).toBe(false);
    const sound = m.page.getByRole('switch', { name: 'Conservar el sonido' });
    await expect(sound).not.toBeChecked();
    await sound.click();
    await m.settle();
    expect(m.visualTrack()[1].motion.sound).toBe(true);
    expect(m.project().films[0].tracks.audio.some((t: any) => t.kind === 'original')).toBe(true);
    await expect(m.page.getByRole('slider', { name: 'Volumen del clip' })).toBeVisible();
    await m.shot('inspector-motion-sound', info);
    await m.page.getByRole('switch', { name: 'Estabilizar' }).click();
    await m.settle();
    expect(m.visualTrack()[1].motion.stabilize).toBe(true);
  });

  test('the exported film plays the clip, holds on the photo and carries the sound @smoke', async ({}, info) => {
    test.setTimeout(900000);
    const m = j.m();
    const file = await m.exportMp4(/Alta calidad/, 'motion');
    const p = probe(file);
    expect(p.audio, 'the file has sound').not.toBeNull();
    expect(p.duration).toBeGreaterThan(12);
    const second = await startOf(m, 1);
    const playing = fractionNear(frameAt(file, second + 1.3, { width: 320, png: path.join(m.dir, 'frames', 'export-playing.png') }), BLOCK_RGB, 70);
    const holding = fractionNear(frameAt(file, second + 4.0, { width: 320, png: path.join(m.dir, 'frames', 'export-holding.png') }), BLOCK_RGB, 70);
    expect(playing, 'the clip is in the exported film').toBeGreaterThan(0.003);
    expect(holding, 'and then only the photo').toBeLessThan(0.002);
    await m.shot('export-done', info);
  });

  test('at 1280x720 the inspector fits in both themes', async ({}, info) => {
    const m = j.m();
    await m.size(1280, 720);
    await m.tiles().nth(1).click();
    await m.page.waitForTimeout(700);
    await m.inspectorTab('Básico');
    await m.shot('inspector-1280-dark', info);
    await m.theme('light');
    await m.shot('inspector-1280-light', info);
    await m.theme('dark');
  });
});
