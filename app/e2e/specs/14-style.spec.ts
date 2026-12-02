import { expect, test } from '@playwright/test';
import { existsSync, readdirSync } from 'node:fs';
import path from 'node:path';
import { cacheDir } from '../lib/env';
import { journey } from '../lib/app';
import { frameAt } from '../lib/media-tools';

/** "Estilo artístico": the picker shows the user's own photo in every style, choosing writes the look, "Quitar" clears it, and the export paints the photo. Skips itself when the style models are not installed. */
const j = journey({ name: '14-style' }, async (m) => {
  await m.createProject(m.media.short, [m.media.songs[0]]);
});

const lookOf = (m: ReturnType<typeof j.m>, i: number): any => m.visualTrack()[i]?.look ?? {};
let photoScene = -1;

test.describe('artistic style', () => {
  test('the picker shows the photo in each style @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    photoScene = m.visualTrack().findIndex((c: any) => c.kind === 'photo');
    expect(photoScene).toBeGreaterThanOrEqual(0);
    await m.tiles().nth(photoScene).click();
    await page.waitForTimeout(1200);
    const fold = page.getByRole('button', { name: /^Estilo artístico/ });
    test.skip((await fold.count()) === 0, 'the style section is not in this build');
    await fold.click();
    const missing = page.getByTestId('style-missing');
    const panel = page.getByTestId('style-panel');
    await expect(panel.or(missing)).toBeVisible({ timeout: 20000 });
    test.skip(await missing.isVisible(), 'the style models are not installed here (tools/export-models/setup_models.sh)');
    await m.shot('style-skeleton', info);
    for (const id of ['mosaic', 'candy', 'udnie', 'rain-princess', 'pointilism']) {
      await expect(page.getByTestId(`style-card-${id}`)).toHaveAttribute('data-state', 'ready', { timeout: 120000 });
    }

    await m.shot('style-picker', info);
    await expect(page.getByTestId('style-card-none')).toHaveAttribute('aria-pressed', 'true');
  });

  test('choosing a style writes the look, the slider changes the strength and Quitar clears it @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const card = page.getByTestId('style-card-mosaic');
    test.skip((await card.count()) === 0, 'the style models are not installed here');
    await card.click();
    await m.settle();
    await expect.poll(() => lookOf(m, photoScene).artStyle).toBe('mosaic');
    await expect(card).toHaveAttribute('aria-pressed', 'true');
    await m.shot('style-chosen', info);
    const slider = page.getByRole('slider', { name: 'Intensidad del estilo' });
    await slider.focus();
    await page.keyboard.press('ArrowLeft');
    await page.keyboard.press('ArrowLeft');
    await m.settle();
    await expect.poll(() => lookOf(m, photoScene).artStyleAmount).toBeCloseTo(0.75, 5);
    await page.getByTestId('style-remove').click();
    await m.settle();
    await expect.poll(() => lookOf(m, photoScene).artStyle).toBeUndefined();
    expect(lookOf(m, photoScene).artStyleAmount).toBeUndefined();
    await expect(page.getByTestId('style-card-none')).toHaveAttribute('aria-pressed', 'true');
  });

  test('the export paints the photo with the style @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    test.skip((await page.getByTestId('style-card-udnie').count()) === 0, 'the style models are not installed here');
    await page.getByTestId('style-card-pointilism').click();
    await m.settle();
    await expect.poll(() => lookOf(m, photoScene).artStyle).toBe('pointilism');
    // the app paints photos in the background for the preview; wait for its badge to go away
    await expect(page.getByTestId('photos-processing')).toHaveCount(0, { timeout: 300000 });
    const file = await m.exportMp4(/Alta calidad/, 'style');
    const plan = await m.plan();
    const offset = plan.clips.length - m.visualTrack().length;
    const clip = plan.clips[photoScene + offset]!;
    const frame = frameAt(file, clip.at + clip.len / 2, { png: path.join(m.dir, 'frames', 'style-pointilism.png') });
    expect(frame.meanLuma).toBeGreaterThan(8);
    const painted = path.join(cacheDir(), 'photos-style');
    expect(existsSync(painted)).toBe(true);
    expect(readdirSync(painted).filter((f) => f.endsWith('.png') && !f.includes('.part')).length).toBeGreaterThan(0);
  });
});
