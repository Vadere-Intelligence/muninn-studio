import { expect, test } from '@playwright/test';
import { copyFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { libraryDir } from '../lib/env';
import { compareFace, FACE_VIDEO, folderWith, hasFaceVideo } from '../lib/faces';
import { probe } from '../lib/media-tools';

/** With E2E_FACEBLUR_SHOTS=<folder>, copies the screenshots there (review material). */
const keep = (file: string, name: string): void => {
  const dir = process.env.E2E_FACEBLUR_SHOTS;
  if (dir) {
    mkdirSync(dir, { recursive: true });
    copyFileSync(file, path.join(dir, name));
  }
};

const PHOTO = path.join(libraryDir, 'photos', 'Smiling_woman_pink_shirt.jpg');

/** «Difuminar caras»: find the faces of a photo and a video, choose how and whom, correct by hand and see the faces really hidden in the exported film. */
const j = journey({ name: '29-face-blur' }, async (m) => {
  const folder = folderWith(path.join(m.dir, 'media'), [PHOTO, ...(hasFaceVideo() ? [FACE_VIDEO] : [])]);
  await m.createProject(folder, [m.media.songs[1]]);
});

const sceneOf = (m: ReturnType<typeof j.m>, part: string): number => m.visualTrack().findIndex((c: any) => String(c.source ?? '').includes(part));

test.describe('face blur', () => {
  test('a photo: find the faces, choose the style and the margin', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const scene = sceneOf(m, 'Smiling_woman');
    expect(scene).toBeGreaterThanOrEqual(0);
    await m.tiles().nth(scene).click();
    await page.waitForTimeout(800);
    await m.inspectorTab('Básico');
    const toggle = page.getByTestId('faceblur-toggle');
    await expect(toggle).toBeVisible();
    await expect(toggle).not.toBeChecked();
    await toggle.click();
    await expect(page.getByTestId('faceblur-panel')).toBeVisible({ timeout: 180000 });
    await m.settle();
    const spec = m.visualTrack()[scene].faceBlur;
    expect(spec.enabled).toBe(true);
    expect(spec.analysis.tracks.length, 'the face of the photo was found').toBeGreaterThanOrEqual(1);
    await page.getByRole('radio', { name: 'Pixelado' }).click();
    await m.settle();
    expect(m.visualTrack()[scene].faceBlur.style).toBe('pixelate');
    await page.getByRole('radio', { name: 'Desenfoque' }).click();
    await m.settle();
    expect(m.visualTrack()[scene].faceBlur.style).toBe('blur');
    await m.size(1280, 800);
    for (const theme of ['light', 'dark'] as const) {
      await m.theme(theme);
      keep(await m.shot(`faceblur-photo-${theme}`, info), `faceblur-photo-${theme}.png`);
    }
    // The render plan carries the face as a tracked ellipse the shader draws.
    const plan = await m.plan();
    const clip = plan.raw.clips.find((c: any) => c.id === m.visualTrack()[scene].id);
    expect(clip?.faceBlur.masks.length).toBeGreaterThanOrEqual(1);
    expect(clip.faceBlur.masks[0].keys[0]).toHaveLength(5);
  });

  test('correct by hand: take a box out and put it back, add a region', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const scene = sceneOf(m, 'Smiling_woman');
    await m.tiles().nth(scene).click();
    await m.inspectorTab('Básico');
    await page.getByTestId('faceblur-fix').click();
    const dialog = page.getByTestId('faceblur-dialog');
    await expect(dialog).toBeVisible();
    const area = page.getByTestId('faceblur-area');
    const trackId = m.visualTrack()[scene].faceBlur.analysis.tracks[0].id as string;
    const box = page.getByTestId(`faceblur-box-${trackId}`);
    await expect(box).toBeVisible({ timeout: 30000 });
    await expect(box).toHaveAttribute('data-hidden', 'true');
    await m.size(1280, 800);
    for (const theme of ['light', 'dark'] as const) {
      await m.theme(theme);
      keep(await m.shot(`faceblur-fix-${theme}`, info), `faceblur-fix-${theme}.png`);
    }
    // A click on the box takes it out (a false alarm), another puts it back.
    const b = (await box.boundingBox())!;
    await page.mouse.click(b.x + b.width / 2, b.y + b.height / 2);
    await expect(box).toHaveAttribute('data-hidden', 'false');
    await page.mouse.click(b.x + b.width / 2, b.y + b.height / 2);
    await expect(box).toHaveAttribute('data-hidden', 'true');
    // Drag over a spot the finder did not mark: it is added as a region of its own.
    const a = (await area.boundingBox())!;
    await page.mouse.move(a.x + a.width * 0.08, a.y + a.height * 0.7);
    await page.mouse.down();
    await page.mouse.move(a.x + a.width * 0.2, a.y + a.height * 0.85, { steps: 6 });
    await page.mouse.up();
    await page.getByTestId('faceblur-add').click();
    await dialog.getByRole('button', { name: 'Listo' }).click();
    await m.settle();
    const saved = m.visualTrack()[scene].faceBlur;
    expect(saved.manual).toHaveLength(1);
    expect(saved.manual[0].keys.length).toBeGreaterThanOrEqual(1);
    expect(saved.removed).toEqual([]);
    await expect(page.getByTestId(`faceblur-manual-${saved.manual[0].id}`)).toBeVisible();
    // Remove that region again.
    await page.getByRole('button', { name: /^Quitar la zona 1/ }).click();
    await m.settle();
    expect(m.visualTrack()[scene].faceBlur.manual).toHaveLength(0);
  });

  test('a video: the faces are found and followed, one person at a time', async ({}, info) => {
    test.skip(!hasFaceVideo(), `the face video is missing (${FACE_VIDEO})`);
    const m = j.m();
    const page = m.page;
    const scene = sceneOf(m, path.basename(FACE_VIDEO));
    expect(scene).toBeGreaterThanOrEqual(0);
    await m.tiles().nth(scene).click();
    await page.waitForTimeout(800);
    await m.inspectorTab('Básico');
    await page.getByTestId('faceblur-toggle').click();
    await expect(page.getByTestId('faceblur-panel')).toBeVisible({ timeout: 300000 });
    await m.settle();
    const spec = m.visualTrack()[scene].faceBlur;
    expect(spec.analysis.persons.length, 'several people walk in this video').toBeGreaterThanOrEqual(2);
    // «Solo estas»: the people to hide are chosen from their thumbnails.
    await page.getByRole('radio', { name: 'Solo estas' }).click();
    await m.settle();
    const first = spec.analysis.persons[0].id as string;
    const tile = page.getByTestId(`faceblur-person-${first}`);
    await expect(tile).toBeVisible();
    await tile.click();
    await m.settle();
    const only = m.visualTrack()[scene].faceBlur;
    expect(only.scope).toBe('only');
    expect(only.people).not.toContain(first);
    const planned = (await m.plan()).raw.clips.find((c: any) => c.id === m.visualTrack()[scene].id);
    expect(planned.faceBlur.masks.length).toBeLessThan(spec.analysis.tracks.length);
    await page.getByRole('radio', { name: 'Todas menos estas' }).click();
    await m.settle();
    await page.getByRole('radio', { name: 'Todas', exact: true }).click();
    await m.settle();
    expect(m.visualTrack()[scene].faceBlur.scope).toBe('all');
    await m.size(1280, 800);
    for (const theme of ['light', 'dark'] as const) {
      await m.theme(theme);
      keep(await m.shot(`faceblur-video-${theme}`, info), `faceblur-video-${theme}.png`);
    }
  });

  test('the exported film has the faces really hidden', async ({}, info) => {
    const m = j.m();
    const scene = sceneOf(m, 'Smiling_woman');
    // The photo stays still so its face is where the plan says.
    await m.tiles().nth(scene).click();
    await m.inspectorTab('Básico');
    await m.page.getByRole('radio', { name: 'Quieta' }).click();
    await m.settle();
    const file = await m.exportMp4(/Alta calidad/, 'faceblur');
    const p = probe(file);
    expect(p.video?.height).toBe(1080);
    const plan = await m.plan();
    const planned = plan.raw.clips.find((c: any) => c.id === m.visualTrack()[scene].id);
    expect(planned.faceBlur, 'the plan hides the face').toBeTruthy();
    const clipAt = (planned.startFrame as number) / plan.fps;
    const mask = planned.faceBlur.masks[0].keys[0].slice(1) as number[];
    const aspect = 2304 / 3456;
    const at = clipAt + Math.min(1, (planned.frames as number) / plan.fps / 2);
    const cmp = compareFace(file, at, 1920, 1080, PHOTO, null, aspect, mask);
    info.annotations.push({ type: 'detail', description: `inside the face: film ${cmp.exported.toFixed(1)} against ${cmp.source.toFixed(1)} in the photo` });
    expect(cmp.source, 'the face of the photo has detail').toBeGreaterThan(12);
    expect(cmp.exported, 'and the film has hidden it').toBeLessThan(cmp.source * 0.55);
  });
});
