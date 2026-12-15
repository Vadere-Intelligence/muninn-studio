import { expect, test } from '@playwright/test';
import path from 'node:path';
import { journey } from '../lib/app';
import { fractionNear, frameAt } from '../lib/media-tools';

/** Layers above the film: stickers, picture in picture, shapes and masks, chroma key, collage. */
const j = journey({ name: '05-overlays' }, (m) => m.openBaseProject().then(() => undefined));

const overlays = (m: ReturnType<typeof j.m>): any[] => m.project().films[0].overlays ?? [];

test.describe('overlays', () => {
  test('the Añadir menu lists text, picture on top, sticker and collage @smoke', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('button', { name: 'Añadir', exact: true }).click();
    await m.page.waitForTimeout(500);
    const items = await m.page.getByRole('menuitem').allTextContents();
    await m.shot('add-menu', info);
    for (const want of ['Texto', 'Foto o vídeo encima', 'Pegatina', 'Collage']) {
      expect(items.some((i) => i.startsWith(want)), `menu has ${want}: ${items.join(' | ')}`).toBe(true);
    }
    await m.page.keyboard.press('Escape');
  });

  test('sticker: add, drag, resize, rotate and animate @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.seek(2.2);
    await m.addMenu(/^Pegatina/);
    await page.waitForTimeout(600);
    await page.getByRole('button', { name: 'Pegatina Estrella', exact: true }).click();
    await m.settle();
    await expect.poll(() => overlays(m).length).toBe(1);
    await m.seek(2.4, 1500);
    const box = page.getByRole('button', { name: /^Pegatina/ }).first();
    await expect(box).toBeVisible();
    const b0 = (await box.boundingBox())!;
    const before = JSON.stringify(overlays(m)[0]);
    await page.mouse.move(b0.x + b0.width / 2, b0.y + b0.height / 2);
    await page.mouse.down();
    await page.mouse.move(b0.x - 200, b0.y + 50, { steps: 12 });
    await page.mouse.up();
    await m.settle();
    const b1 = (await box.boundingBox())!;
    expect(b1.x, 'dragging moves the sticker').toBeLessThan(b0.x - 100);
    expect(JSON.stringify(overlays(m)[0])).not.toEqual(before);
    await m.shot('sticker-moved', info);
    const handle = (await page.getByRole('slider', { name: 'Cambiar el tamaño' }).boundingBox())!;
    await page.mouse.move(handle.x + handle.width / 2, handle.y + handle.height / 2);
    await page.mouse.down();
    await page.mouse.move(handle.x + 40, handle.y + 40, { steps: 10 });
    await page.mouse.up();
    await m.settle();
    expect((await box.boundingBox())!.width, 'the corner handle enlarges it').toBeGreaterThan(b1.width + 8);
    const knob = (await page.getByRole('slider', { name: 'Girar' }).boundingBox())!;
    await page.mouse.move(knob.x + knob.width / 2, knob.y + knob.height / 2);
    await page.mouse.down();
    await page.mouse.move(knob.x + 80, knob.y + 40, { steps: 10 });
    await page.mouse.up();
    await m.settle();
    expect(Math.abs(Number(await page.getByRole('slider', { name: 'Girar' }).first().getAttribute('aria-valuenow')))).toBeGreaterThan(10);
    await page.getByRole('button', { name: 'Botar', exact: true }).click();
    await m.settle();
    await page.getByRole('button', { name: 'Flotar', exact: true }).click();
    await m.settle();
    await m.shot('sticker-final', info);
  });

  test('picture in picture: shapes, soft edge, movement, blend, gradient @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.seek(1.0);
    await m.setDialogs({ pick: [m.media.extraPhotos[0]] });
    await m.addMenu(/^Foto o vídeo encima/);
    await m.settle();
    await expect.poll(() => overlays(m).length).toBe(2);
    await m.seek(1.6, 1500);
    for (const shape of ['Corazón', 'Círculo', 'Borde suave', 'Redondeada']) {
      await page.getByRole('button', { name: shape, exact: true }).click();
      await m.settle();
      await m.shot(`pip-${shape}`, info);
    }
    await page.getByRole('switch', { name: 'Ir a otro sitio' }).click();
    await m.settle();
    await page.getByRole('radio', { name: 'Dónde empieza' }).click();
    await m.moreOptions();
    await m.choose('Mezcla con la imagen', /^Pantalla/);
    await m.settle();
    await m.choose('Mezcla con la imagen', 'Normal');
    await m.settle();
    await page.getByRole('switch', { name: 'Desvanecer por un lado' }).click();
    await m.settle();
    await m.shot('pip-gradient', info);
    expect(JSON.stringify(overlays(m)[1])).toMatch(/"motion"|"to"|"end"/);
  });

  test('chroma key: a green-screen video loses its green @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const chromaAt = 5.0;
    await m.seek(chromaAt);
    await m.setDialogs({ pick: [m.media.greenscreen] });
    await m.addMenu(/^Foto o vídeo encima/);
    await m.settle();
    await m.moreOptions();
    await m.choose('Quitar un color', 'Pantalla verde');
    await m.settle();
    await expect.poll(() => JSON.stringify(overlays(m).at(-1))).toMatch(/chroma|keyColor|green/i);
    await m.seek(chromaAt + 1.5, 1800);
    await m.shot('chroma-on', info);
    const stats = await m.stats();
    expect(stats.framesDrawn, 'the preview keeps drawing frames').toBeGreaterThan(0);
  });

  test('the lane lists every layer', async ({}, info) => {
    const m = j.m();
    await m.seek(3.0);
    const bars = await m.page.getByLabel('Textos, capas y sonidos de la película').getByRole('button').count();
    expect(bars, 'sticker, picture and green-screen video').toBeGreaterThanOrEqual(3);
    await m.shot('layers-lane', info);
  });

  test('collage replaces the picked scenes and can change template @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await m.tiles().nth(1).click();
    await m.tiles().nth(3).click({ modifiers: ['Control'] });
    const before = await m.tiles().count();
    await m.addMenu(/^Collage/);
    await page.waitForTimeout(800);
    await page.getByRole('button', { name: 'Tres polaroids', exact: true }).click();
    await m.settle();
    await expect.poll(() => m.tiles().count()).toBeLessThan(before);
    const collage = page.locator('[aria-label$=", collage"]').first();
    await expect(collage).toBeVisible();
    await m.shot('collage-made', info);
    await collage.click();
    await page.waitForTimeout(1200);
    await page.getByRole('button', { name: 'Cuatro polaroids', exact: true }).click();
    await m.settle();
    await m.shot('collage-retemplated', info);
    expect(JSON.stringify(m.visualTrack())).toMatch(/collage/);
  });

  test('the export shows the chroma-keyed layer without green and the sticker @smoke', async ({}, info) => {
    const m = j.m();
    const file = await m.exportMp4(/Alta calidad/, 'overlays');
    // the collage may have taken the scene the layer hung on: the layer stays in the film, on the collage
    const plan = await m.plan();
    const layer = overlays(m).find((o) => String(o.source).endsWith('greenscreen.mp4'));
    const drawn = plan.raw.overlays?.find((o: any) => o.id === layer?.id);
    expect(drawn, 'the green-screen layer is still in the film').toBeTruthy();
    const f = frameAt(file, (drawn.startFrame + drawn.frames / 2) / plan.fps, { png: path.join(m.dir, 'frames', 'chroma-frame.png') });
    const green = fractionNear(f, [0, 255, 0], 70);
    const red = fractionNear(f, [255, 32, 32], 80);
    info.annotations.push({ type: 'chroma', description: `green=${green.toFixed(3)} red=${red.toFixed(3)}` });
    expect(green, 'the key colour is gone').toBeLessThan(0.05);
    expect(red, 'the subject of the layer is still there').toBeGreaterThan(0.003);
  });
});
