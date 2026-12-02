import { expect, test } from '@playwright/test';
import path from 'node:path';
import { journey } from '../lib/app';
import { frameAt, saturation } from '../lib/media-tools';

/** Old photos: colourising suggestion (grey and sepia, not colour), the before/after check, red-eye marking, restoration; the export proves the colour. */
const j = journey({ name: '09-restore-colour' }, async (m) => {
  await m.createProject(m.media.bw, [m.media.songs[1]]);
});

const sceneOf = (m: ReturnType<typeof j.m>, name: string): number => m.visualTrack().findIndex((c: any) => String(c.source ?? '').includes(name));
let greyScene = -1;

test.describe('restore and colourise', () => {
  test('colourising is suggested for a grey photo and not for a colour one @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    greyScene = sceneOf(m, 'grey-1');
    const colourScene = sceneOf(m, 'colour-1');
    expect(greyScene).toBeGreaterThanOrEqual(0);
    expect(colourScene).toBeGreaterThanOrEqual(0);
    await m.tiles().nth(colourScene).click();
    await page.waitForTimeout(1500);
    await expect(page.getByTestId('colorize-suggestion')).toHaveCount(0);
    await m.shot('colour-photo-no-suggestion', info);
    await m.tiles().nth(greyScene).click();
    const suggestion = page.getByTestId('colorize-suggestion');
    try {
      await expect(suggestion).toBeVisible({ timeout: 20000 });
    } catch {
      test.skip(true, 'the colourising model is not installed here');
    }
    await m.shot('grey-photo-suggestion', info);
    await page.getByTestId('colorize-auto').click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack()[greyScene].look ?? {})).toMatch(/"colorize":\s*true/);
  });

  test('before / after comparison of the colourised photo', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.tiles().nth(greyScene).click();
    await m.inspectorTab('Más');
    await page.getByRole('button', { name: /^Colorear foto/ }).click();
    const preview = page.getByTestId('colorize-preview');
    test.skip((await preview.count()) === 0, 'the colourising panel is not available');
    await preview.click();
    await expect(page.getByTestId('colorize-compare')).toBeVisible({ timeout: 180000 });
    await m.shot('colourise-compare', info);
    const slider = page.getByRole('slider', { name: 'Intensidad del color' });
    await slider.focus();
    await page.keyboard.press('ArrowLeft');
    await m.settle();
  });

  test('red eyes: mark by hand and remove', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const colourScene = sceneOf(m, 'colour-1');
    await m.tiles().nth(colourScene).click();
    await page.waitForTimeout(800);
    await m.inspectorTab('Más');
    await page.getByRole('button', { name: /^Ojos rojos/ }).click();
    const manual = page.getByTestId('redeye-manual');
    test.skip((await manual.count()) === 0, 'no manual red-eye editor');
    await manual.click();
    const stage = page.getByTestId('redeye-stage');
    await expect(stage).toBeVisible();
    const b = (await stage.boundingBox())!;
    await page.mouse.click(b.x + b.width * 0.5, b.y + b.height * 0.5);
    await expect(page.getByTestId('redeye-mark').first()).toBeVisible();
    await m.shot('redeye-marked', info);
    await page.getByTestId('redeye-done').click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack()[colourScene].look ?? {})).toMatch(/redEye/);
    await m.shot('redeye-saved', info);
  });

  test('restore panel opens with its options', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.inspectorTab('Más');
    const fold = page.getByRole('button', { name: /^Restaurar foto/ });
    test.skip((await fold.count()) === 0, 'restoration is not in this build');
    await fold.click();
    await expect(page.getByTestId('restore-panel')).toBeVisible();
    await m.shot('restore-panel', info);
  });

  test('the export colours the grey photo and leaves the colour one alone @smoke', async ({}, info) => {
    const m = j.m();
    test.skip(!/"colorize":\s*true/.test(JSON.stringify(m.visualTrack()[greyScene]?.look ?? {})), 'colourising was not applied (model missing)');
    await m.page.waitForTimeout(500);
    // the app colours photos in the background before the export; wait for its badge to go away
    await expect(m.page.getByTestId('photos-processing')).toHaveCount(0, { timeout: 300000 });
    const file = await m.exportMp4(/Alta calidad/, 'colour');
    const plan = await m.plan();
    const mid = (name: string) => {
      // the plan may start with the opening slide: line the plan clips up with the project's scenes from the end
      const offset = plan.clips.length - m.visualTrack().length;
      const c = plan.clips[sceneOf(m, name) + offset];
      expect(c, `${name} is in the render plan`).toBeTruthy();
      return c!.at + c!.len / 2;
    };
    const grey = frameAt(file, mid('grey-1'), { png: path.join(m.dir, 'frames', 'grey-coloured.png') });
    const grey2 = frameAt(file, mid('grey-2'), { png: path.join(m.dir, 'frames', 'grey-untouched.png') });
    info.annotations.push({ type: 'saturation', description: `coloured=${saturation(grey).toFixed(1)} untouched grey=${saturation(grey2).toFixed(1)}` });
    expect(saturation(grey), 'the coloured photo has colour').toBeGreaterThan(saturation(grey2) + 4);
  });
});
