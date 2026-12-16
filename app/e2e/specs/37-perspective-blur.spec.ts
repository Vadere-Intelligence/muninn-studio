import { expect, test } from '@playwright/test';
import { mkdirSync, readdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { journey, type Muninn } from '../lib/app';
import { FACE_PHOTO, hasFacePhoto } from '../lib/faces';
import { frameAt, frameDiff, probe, run } from '../lib/media-tools';

/**
 * «Perspectiva» and «Desenfoque de fondo»: the sliders and «Automático» write the look, and the export (the same shader as the preview) shows the
 * building straightened and the background of a photo blurred while the rest of the picture stays as it was.
 * The film is written by the spec: scene 0 is a building seen from the street (drawn: a front of pillars that lean towards each other), and scene 2 a
 * photo with a clear subject when the sample library has one.
 */
const j = journey({ name: '37-perspective-blur' }, (m) => m.openProject(writeFilm(m)));

function building(dir: string): string {
  mkdirSync(dir, { recursive: true });
  const out = path.join(dir, 'building.jpg');
  const r = run('ffmpeg', [
    '-v', 'error', '-y', '-f', 'lavfi', '-i', 'color=c=0x9aa7b5:s=1600x1200',
    '-vf', 'drawgrid=w=160:h=4000:t=24:c=0x2b333c,perspective=x0=150:y0=0:x1=W-150:y1=0:x2=0:y2=H:x3=W:y3=H:sense=destination',
    '-frames:v', '1', '-q:v', '2', out,
  ]);
  expect(r.status, r.stderr).toBe(0);
  return out;
}

function writeFilm(m: Muninn): string {
  const photos = readdirSync(m.media.short).filter((f) => /\.jpe?g$/i.test(f)).sort().map((f) => path.join(m.media.short, f));
  const sources = [building(path.join(m.dir, 'media')), photos[0]!, hasFacePhoto() ? FACE_PHOTO : photos[1]!, photos[2]!];
  const visual = sources.map((source, i) => {
    const v = probe(source).video!;
    return { id: `c00${i + 1}`, kind: 'photo', source, sourceWidth: v.width, sourceHeight: v.height, duration: 3, fit: 'contain-blur', transition: i < sources.length - 1 ? { name: 'fade', duration: 1 } : null };
  });
  const film = {
    id: 'f1', name: 'perspectiva', chapters: [], excluded: [], fadeIn: 0, fadeOut: 0.3,
    tracks: { visual, audio: [{ id: 'music', kind: 'music', volume: 1, crossfade: 0, songs: [{ file: m.media.songs[0], duration: 20 }] }] },
    timing: { photoSeconds: 3, snapToBeat: false, transitionSeconds: 1 },
  };
  const project = { version: 1, name: 'perspectiva', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [film] };
  const file = path.join(m.projectsDir, 'perspectiva.muninn.json');
  writeFileSync(file, JSON.stringify(project, null, 2));
  return file;
}

const clipLook = (m: ReturnType<typeof j.m>, i: number): any => m.visualTrack()[i]?.look ?? null;

test.describe('perspective and background blur', () => {
  test('Automático straightens the building and the blur softens the background @smoke', async ({}, info) => {
    test.setTimeout(1200000);
    const m = j.m();
    const page = m.page;
    const framePng = (n: string) => path.join(m.dir, 'frames', `${n}.png`);

    const before = await m.exportMp4(/Para el móvil/, 'persp-before');
    const plan = await m.plan();
    const mid = (c: { at: number; len: number }) => c.at + c.len / 2;
    const buildingScene = 0;
    const subjectScene = 2;
    const b0 = frameAt(before, mid(m.sceneClip(plan, buildingScene)), { png: framePng('building-before') });
    const b6 = frameAt(before, mid(m.sceneClip(plan, subjectScene)), { png: framePng('subject-before') });

    // Perspective: the fold sits in the Básico tab with the crop and the straighten angle.
    await m.tiles().nth(buildingScene).click();
    await m.inspectorTab('Básico');
    const fold = page.getByRole('button', { name: /^Recortar y girar/ });
    if ((await fold.getAttribute('aria-expanded')) !== 'true') {
      await fold.click();
    }
    const panel = page.getByTestId('perspective-panel');
    await panel.scrollIntoViewIfNeeded();
    expect(await panel.getByRole('slider').count()).toBe(3);
    await page.getByTestId('perspective-auto').click();
    await expect(page.getByTestId('perspective-message')).toBeVisible({ timeout: 60000 });
    await m.settle();
    const look = clipLook(m, buildingScene);
    info.annotations.push({ type: 'auto', description: JSON.stringify({ perspective: look?.perspective, straighten: look?.straighten }) });
    expect(look?.perspective?.vertical, 'Automático found the converging verticals of the building').toBeGreaterThan(0.1);
    await m.shot('perspective-auto', info);

    // The sliders move by keyboard and write the look; «Quitar la perspectiva» clears it, and then the correction comes back for the export.
    const horizontal = page.getByTestId('perspective-horizontal').getByRole('slider');
    await horizontal.focus();
    await page.keyboard.press('ArrowRight');
    await page.keyboard.press('ArrowRight');
    await m.settle();
    await expect.poll(() => clipLook(m, buildingScene)?.perspective?.horizontal ?? 0).toBeGreaterThan(0);
    await page.getByTestId('perspective-reset').click();
    await m.settle();
    await expect.poll(() => clipLook(m, buildingScene)?.perspective ?? null).toBeNull();
    await page.getByTestId('perspective-auto').click();
    await expect(page.getByTestId('perspective-message')).toBeVisible({ timeout: 60000 });
    await m.settle();
    await expect.poll(() => clipLook(m, buildingScene)?.perspective?.vertical ?? 0).toBeGreaterThan(0.1);

    // Background blur on a photo with a subject.
    await m.tiles().nth(subjectScene).click();
    await m.inspectorTab('Más');
    const blurFold = page.getByRole('button', { name: /^Desenfoque de fondo/ });
    if ((await blurFold.getAttribute('aria-expanded')) !== 'true') {
      await blurFold.click();
    }
    const sw = page.getByTestId('backdrop-switch');
    await sw.scrollIntoViewIfNeeded();
    if (!(await m.hasPart('mask-subject'))) {
      // No subject model on this machine: the panel offers it and nothing is written.
      await expect(sw).toBeDisabled();
      await expect(page.getByTestId('backdrop-panel')).toContainText('hace falta el extra «Sujeto y fondo»');
      info.annotations.push({ type: 'blur', description: 'skipped: the subject model is not installed' });
    } else {
      await sw.click();
      await expect(page.getByTestId('backdrop-amount')).toBeVisible({ timeout: 120000 });
      await m.settle();
      expect(clipLook(m, subjectScene)?.backgroundBlur?.enabled).toBe(true);
      expect(clipLook(m, subjectScene)?.backgroundBlur?.raster?.data?.length ?? 0).toBeGreaterThan(10);
      const amount = page.getByTestId('backdrop-amount').getByRole('slider');
      await amount.focus();
      await page.keyboard.press('End');
      await m.settle();
      expect(clipLook(m, subjectScene)?.backgroundBlur?.amount).toBe(1);
      await m.shot('background-blur', info);
    }

    const after = await m.exportMp4(/Para el móvil/, 'persp-after');
    const a0 = frameAt(after, mid(m.sceneClip(plan, buildingScene)), { png: framePng('building-after') });
    const a6 = frameAt(after, mid(m.sceneClip(plan, subjectScene)), { png: framePng('subject-after') });
    expect(frameDiff(b0, a0), 'the correction changed the building').toBeGreaterThan(4);
    if (clipLook(m, subjectScene)?.backgroundBlur?.enabled) {
      const whole = frameDiff(b6, a6);
      info.annotations.push({ type: 'blur', description: `whole-frame difference ${whole.toFixed(2)}` });
      expect(whole, 'the blur changed the photo').toBeGreaterThan(0.4);
      expect(whole, 'but not beyond recognition').toBeLessThan(40);
    }
  });
});
