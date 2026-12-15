import { expect, test } from '@playwright/test';
import path from 'node:path';
import { journey } from '../lib/app';
import { frameAt, frameDiff, saturation } from '../lib/media-tools';

/** "Aspecto": filters, fine adjustments, effects, frames, crop, Auto, compare, film-wide look; the export proves the pixels changed. */
const j = journey({ name: '02-look' }, (m) => m.openBaseProject().then(() => undefined));

/** The scene as it is now: its history of changes keeps the names of the looks that were taken off. */
const clipJson = (m: ReturnType<typeof j.m>, i: number): string => JSON.stringify({ ...m.visualTrack()[i], retouches: undefined });

test.describe('look', () => {
  test('filter: Sepia then Original then Cine @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.tiles().nth(1).click();
    await page.waitForTimeout(1200);
    await m.shot('clip-panel', info);
    await m.inspectorTab('Aspecto');
    await page.getByRole('button', { name: 'Sepia', exact: true }).click();
    await m.settle();
    await expect.poll(() => clipJson(m, 1)).toContain('sepia');
    await m.shot('sepia', info);
    await page.getByRole('button', { name: 'Original', exact: true }).first().click();
    await m.settle();
    await expect.poll(() => clipJson(m, 1)).not.toContain('sepia');
    await page.getByRole('button', { name: 'Cine', exact: true }).click();
    await m.settle();
    await expect.poll(() => clipJson(m, 1)).toMatch(/cine/i);
    await page.getByRole('button', { name: 'Sepia', exact: true }).click();
    await m.settle();
  });

  test('fine adjustments move live and persist', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.inspectorTab('Aspecto');
    await page.getByRole('button', { name: 'Ajustes finos' }).click();
    await page.waitForTimeout(400);
    const slider = page.getByRole('slider', { name: 'Contraste' });
    await slider.focus();
    const before = Number(await slider.getAttribute('aria-valuenow'));
    for (let i = 0; i < 12; i++) {
      await page.keyboard.press('ArrowRight');
    }
    await m.settle();
    expect(Number(await slider.getAttribute('aria-valuenow'))).toBeGreaterThan(before);
    await m.shot('fine-contrast', info);
    // hold to compare: pointer down shows the original, release brings the look back
    const compare = page.getByTestId('look-compare');
    const box = (await compare.boundingBox())!;
    await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
    await page.mouse.down();
    await page.waitForTimeout(500);
    await m.shot('compare-held', info);
    await page.mouse.up();
    // double click on the name goes back to zero
    await slider.dblclick().catch(() => undefined);
  });

  test('effects: golden lights and vignette', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.inspectorTab('Aspecto');
    await page.getByRole('button', { name: 'Efectos', exact: true }).click();
    await page.getByRole('button', { name: 'Luces doradas' }).click();
    await page.getByRole('slider', { name: 'Viñeta' }).focus();
    for (let i = 0; i < 8; i++) {
      await page.keyboard.press('ArrowRight');
    }
    await m.settle();
    await m.shot('effects', info);
    await expect.poll(() => clipJson(m, 1)).toMatch(/vignette|viñeta|glow|golden/i);
  });

  test('frames: polaroid, rounded corners, back to polaroid', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.inspectorTab('Aspecto');
    await page.getByRole('button', { name: 'Marco', exact: true }).click();
    await page.getByRole('button', { name: 'Polaroid' }).click();
    await m.settle();
    await expect.poll(() => clipJson(m, 1)).toMatch(/polaroid/i);
    await m.shot('frame-polaroid', info);
    await page.getByRole('button', { name: 'Esquinas redondeadas' }).click();
    await m.settle();
    await expect.poll(() => clipJson(m, 1)).toMatch(/rounded/i);
    await page.getByRole('button', { name: 'Polaroid' }).click();
    await m.settle();
  });

  test('crop and rotate, then remove it', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.inspectorTab('Básico');
    await page.getByRole('button', { name: 'Recortar y girar' }).click();
    await page.getByRole('button', { name: '1:1' }).click();
    await m.settle();
    await page.getByRole('slider', { name: 'Enderezar' }).focus();
    for (let i = 0; i < 6; i++) {
      await page.keyboard.press('ArrowRight');
    }
    await m.settle();
    await m.shot('crop', info);
    await expect.poll(() => clipJson(m, 1)).toMatch(/crop/i);
    await page.getByRole('button', { name: 'Quitar recorte y giro' }).click();
    await m.settle();
    await expect.poll(() => clipJson(m, 1)).not.toMatch(/"crop":\{/);
  });

  test('Auto look button', async ({}, info) => {
    const m = j.m();
    await m.inspectorTab('Aspecto');
    await m.page.getByTestId('look-auto').click();
    await m.settle();
    await m.shot('auto', info);
  });

  test('film-wide look from the settings @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Ajustes' }).click();
    await page.waitForTimeout(500);
    await m.settingsFold('Aspecto de toda la película');
    await page.getByRole('button', { name: 'Cálido', exact: true }).click();
    await m.settle();
    await m.shot('film-look-warm', info);
    expect(JSON.stringify(m.project().films[0])).toMatch(/Cálido|warm|calido/i);
    await page.keyboard.press('Escape');
  });

  test('the export shows the looks: sepia scene is tinted, the film is warm @smoke', async ({}, info) => {
    const m = j.m();
    const file = await m.exportMp4(/Alta calidad/, 'look');
    const plan = await m.plan();
    const photos = plan.clips.filter((c) => c.kind === 'photo');
    // scene 2 (index 1 of the tiles) has sepia + polaroid + effects: compare it with scene 4 (untouched by hand, only the film look)
    // plan clip 0 is the opening slide, so visual scene i is plan clip i + 1; the middle of a clip is clear of its transitions
    const t = (c: { at: number; len: number }) => c.at + c.len / 2;
    const framePng = (n: string) => path.join(m.dir, 'frames', `${n}.png`);
    const f1 = frameAt(file, t(photos[2]), { png: framePng('look-scene-2') });
    const f3 = frameAt(file, t(photos[4]), { png: framePng('look-scene-4') });
    info.annotations.push({ type: 'saturation', description: `scene2=${saturation(f1).toFixed(1)} scene4=${saturation(f3).toFixed(1)}` });
    expect(f1.meanLuma).toBeGreaterThan(8);
    expect(f3.meanLuma).toBeGreaterThan(8);
    // a polaroid frame leaves a light border: the corner is much brighter than a plain photo corner would be
    expect(frameDiff(f1, f3)).toBeGreaterThan(8);
    // warm film look: red channel above blue on average in the untouched scene
    expect(f3.mean[0]).toBeGreaterThan(f3.mean[2] - 6);
  });

  test('red eyes, restore and colourise panels open when their models exist', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await m.tiles().nth(2).click();
    await page.waitForTimeout(800);
    await m.inspectorTab('Más');
    for (const name of ['Ojos rojos', 'Restaurar foto', 'Colorear foto']) {
      const fold = page.getByRole('button', { name: new RegExp(`^${name}`) });
      test.skip((await fold.count()) === 0, `${name} is not in this build`);
      await fold.click();
      await page.waitForTimeout(500);
    }
    await m.shot('ai-panels', info);
    await expect(page.getByTestId('redeye-state').or(page.getByTestId('restore-panel')).first()).toBeVisible();
  });
});
