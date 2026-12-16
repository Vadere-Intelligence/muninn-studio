import { expect, test } from '@playwright/test';
import { copyFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { folderWith, hasFacePhoto, hasWideVideo, NO_FACE_PHOTO, WIDE_VIDEO, wideLeftPhoto } from '../lib/faces';
import { fractionNear, frameAt, probe } from '../lib/media-tools';

/** With E2E_VERTICAL_SHOTS=<folder>, copies the screenshots there (review material). */
const keep = (file: string, name: string): void => {
  const dir = process.env.E2E_VERTICAL_SHOTS;
  if (dir) {
    mkdirSync(dir, { recursive: true });
    copyFileSync(file, path.join(dir, name));
  }
};

test.skip(!hasFacePhoto(), NO_FACE_PHOTO);

const MAGENTA: [number, number, number] = [255, 0, 255];

/** The vertical film: «Recorte inteligente» follows the people, «Centro» crops the middle, «Con bandas» keeps the whole picture. */
const j = journey({ name: '30-smart-vertical' }, async (m) => {
  const wide = wideLeftPhoto(path.join(m.dir, 'wide'));
  const folder = folderWith(path.join(m.dir, 'media'), [wide, ...(hasWideVideo() ? [WIDE_VIDEO] : [])]);
  await m.createProject(folder, [m.media.songs[1]]);
});

/** The film settings (the gear in the top bar), with the «Formato» block open. */
async function openFormat(m: ReturnType<typeof j.m>): Promise<void> {
  const page = m.page;
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Ajustes' }).click();
  await page.waitForTimeout(500);
  await m.settingsFold('Formato');
}

const sceneOf = (m: ReturnType<typeof j.m>, part: string): number => m.visualTrack().findIndex((c: any) => String(c.source ?? '').includes(part));

test.describe('smart vertical', () => {
  test('the vertical canvas crops the wide photo around the person and the video follows its subject', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await openFormat(m);
    await expect(page.getByTestId('canvas-picker')).toBeVisible();
    await page.getByTestId('canvas-9:16').click();
    await expect.poll(() => m.project().output.aspect, { timeout: 600000 }).toBe('9:16');
    await m.settle(600000);
    const project = m.project();
    expect(project.output.aspect).toBe('9:16');
    expect(project.reframe, 'a vertical film starts with the smart crop').toBe('smart');
    const photo = m.visualTrack()[sceneOf(m, 'wide-left')];
    expect(photo.fit).toBe('cover');
    expect(photo.reframe, 'the crop of the photo is placed on the face').toBeTruthy();
    expect(photo.reframe.keys[0].x, 'the person is on the left of the wide photo').toBeLessThan(0.3);
    if (hasWideVideo()) {
      const video = m.visualTrack()[sceneOf(m, path.basename(WIDE_VIDEO))];
      expect(video.fit).toBe('cover');
      expect(video.reframe.keys.length, 'the video has a crop path').toBeGreaterThan(5);
      // The path glides: no jump between two keys bigger than what the speed limit allows.
      const keys = video.reframe.keys as { t: number; x: number }[];
      const speeds = keys.slice(1).map((k, i) => Math.abs(k.x - keys[i]!.x) / Math.max(1e-6, k.t - keys[i]!.t));
      expect(Math.max(...speeds)).toBeLessThanOrEqual(0.23);
      // The asset of the video keeps the whole picture, so the renderer can move the crop.
      const planned = (await m.plan()).raw.clips.find((c: any) => c.id === video.id);
      expect(planned.reframe.keys.length).toBeGreaterThan(5);
      expect(planned.assetWidth).toBeGreaterThan(planned.assetHeight * 0.9);
    }
    await m.size(1280, 800);
    for (const theme of ['light', 'dark'] as const) {
      await m.theme(theme);
      keep(await m.shot(`vertical-canvas-${theme}`, info), `vertical-canvas-${theme}.png`);
    }
  });

  test('the three ways of fitting', async () => {
    const m = j.m();
    const page = m.page;
    const picker = page.getByTestId('reframe-picker');
    await expect(picker).toBeVisible();
    await picker.getByRole('radio', { name: 'Centro' }).click();
    await expect.poll(() => m.project().reframe, { timeout: 600000 }).toBe('centre');
    await m.settle(600000);
    let photo = m.visualTrack()[sceneOf(m, 'wide-left')];
    expect(m.project().reframe).toBe('centre');
    expect(photo.fit).toBe('cover');
    expect(photo.reframe ?? null).toBeNull();
    await picker.getByRole('radio', { name: 'Con bandas' }).click();
    await expect.poll(() => m.project().reframe, { timeout: 600000 }).toBe('bands');
    await m.settle(600000);
    photo = m.visualTrack()[sceneOf(m, 'wide-left')];
    expect(m.project().reframe).toBe('bands');
    expect(photo.fit).toBe('contain-blur');
    await picker.getByRole('radio', { name: 'Recorte inteligente' }).click();
    await expect.poll(() => m.project().reframe, { timeout: 600000 }).toBe('smart');
    await m.settle(600000);
    photo = m.visualTrack()[sceneOf(m, 'wide-left')];
    expect(m.project().reframe).toBe('smart');
    expect(photo.fit).toBe('cover');
    expect(photo.reframe).toBeTruthy();
  });

  test('exports «Para el móvil» with the person in frame, not the empty middle', async ({}, info) => {
    const m = j.m();
    const file = await m.exportMp4(/Para el móvil/, 'vertical');
    const p = probe(file);
    expect([p.video?.width, p.video?.height]).toEqual([1080, 1920]);
    const plan = await m.plan();
    const index = m.visualTrack().findIndex((c: any) => String(c.source ?? '').includes('wide-left'));
    const clip = m.sceneClip(plan, index);
    const frame = frameAt(file, clip.at + Math.min(1.5, clip.len / 2), { width: 135, png: path.join(m.dir, 'vertical-smart.png') });
    keep(path.join(m.dir, 'vertical-smart.png'), 'vertical-smart-frame.png');
    expect(fractionNear(frame, MAGENTA, 90), 'the empty magenta part of the wide photo is not what the film shows').toBeLessThan(0.12);
  });

  test('from a horizontal film, the export dialog offers the choice and shows the shape in the preview', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    // Back to horizontal, then export for the phone: the dialog asks how to cut what does not fit.
    await openFormat(m);
    await page.getByTestId('canvas-16:9').click();
    await expect.poll(() => m.project().output.aspect, { timeout: 600000 }).toBe('16:9');
    await m.settle(600000);
    await m.openExport('En el móvil', 'En vertical');
    const choice = page.getByTestId('export-reframe');
    await expect(choice).toBeVisible();
    await expect(choice).toContainText('Fotos y vídeos horizontales');
    await expect(choice.getByRole('radio', { name: 'Seguir a las personas' })).toHaveAttribute('data-state', 'on');
    await m.size(1280, 800);
    for (const theme of ['light', 'dark'] as const) {
      await m.theme(theme);
      keep(await m.shot(`vertical-export-${theme}`, info), `vertical-export-${theme}.png`);
    }
    await page.getByTestId('export-preview-shape').click();
    await expect.poll(() => m.project().output.aspect, { timeout: 600000 }).toBe('9:16');
    await m.closeDialogs();
    await m.settle(600000);
    expect(m.visualTrack()[sceneOf(m, 'wide-left')].reframe).toBeTruthy();
  });
});
