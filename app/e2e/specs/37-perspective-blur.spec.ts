import { expect, test } from '@playwright/test';
import path from 'node:path';
import { journey } from '../lib/app';
import { frameAt, frameDiff } from '../lib/media-tools';

/**
 * «Perspectiva» and «Desenfoque de fondo»: the sliders and «Automático» write the look, and the export (the same shader as the preview) shows the
 * building straightened and the background of a photo blurred while the rest of the picture stays as it was.
 * Scene 0 is a building photographed from the street; scene 6 is a photo with a clear subject.
 */
const j = journey({ name: '37-perspective-blur' }, (m) => m.openBaseProject().then(() => undefined));

const clipLook = (m: ReturnType<typeof j.m>, i: number): any => m.visualTrack()[i]?.look ?? null;

test.describe('perspective and background blur', () => {
  test('Automático straightens the building and the blur softens the background @smoke', async ({}, info) => {
    test.setTimeout(1200000);
    const m = j.m();
    const page = m.page;
    const framePng = (n: string) => path.join(m.dir, 'frames', `${n}.png`);

    const before = await m.exportMp4(/Para el móvil/, 'persp-before');
    const plan = await m.plan();
    const photos = plan.clips.filter((c) => c.kind === 'photo');
    const mid = (c: { at: number; len: number }) => c.at + c.len / 2;
    const buildingScene = 0;
    const subjectScene = 6;
    const b0 = frameAt(before, mid(photos[buildingScene + 1]), { png: framePng('building-before') });
    const b6 = frameAt(before, mid(photos[subjectScene + 1]), { png: framePng('subject-before') });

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
    if (await sw.isDisabled()) {
      // No subject model on this machine: the panel says so and nothing is written.
      await expect(page.getByTestId('backdrop-panel')).toContainText('modelo de selección del sujeto');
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
    const a0 = frameAt(after, mid(photos[buildingScene + 1]), { png: framePng('building-after') });
    const a6 = frameAt(after, mid(photos[subjectScene + 1]), { png: framePng('subject-after') });
    expect(frameDiff(b0, a0), 'the correction changed the building').toBeGreaterThan(4);
    if (clipLook(m, subjectScene)?.backgroundBlur?.enabled) {
      const whole = frameDiff(b6, a6);
      info.annotations.push({ type: 'blur', description: `whole-frame difference ${whole.toFixed(2)}` });
      expect(whole, 'the blur changed the photo').toBeGreaterThan(0.4);
      expect(whole, 'but not beyond recognition').toBeLessThan(40);
    }
  });
});
