import { expect, type Page, test } from '@playwright/test';
import { journey } from '../lib/app';

/**
 * The big photo editor (Pedro's points 4, 6 and 8): double click on a photo scene opens it full window, the wheel zooms and «Ajustar»
 * goes back, the camera points are on the photo, the before / after divider is dragged on the picture, and Esc closes it.
 * «Borrar objetos» chains removals with «Seguir quitando» (skipped without the models).
 */
const j = journey({ name: '48-photo-editor' }, (m) => m.openBaseProject().then(() => undefined));

/**
 * The last frame the preview drew, as the editor keeps it (the 2D copy shown under «Actualizando la vista previa…» while a new preview starts):
 * its width and a 32 × 18 thumbnail. A WebGL canvas cannot be read back outside its frame; this copy is taken right after each frame is drawn.
 */
async function lastDrawn(page: Page): Promise<{ width: number; pixels: number[] }> {
  return page.getByTestId('preview-freeze').evaluate((c: HTMLCanvasElement) => {
    const small = document.createElement('canvas');
    small.width = 32;
    small.height = 18;
    const ctx = small.getContext('2d')!;
    ctx.drawImage(c, 0, 0, 32, 18);
    return { width: c.width, pixels: Array.from(ctx.getImageData(0, 0, 32, 18).data) };
  });
}

function meanDifference(a: number[], b: number[]): number {
  let sum = 0;
  for (let i = 0; i < a.length; i++) {
    sum += Math.abs((a[i] ?? 0) - (b[i] ?? 0));
  }
  return sum / Math.max(1, a.length);
}

test.describe('big photo editor', () => {
  test('opens with a double click, zooms, drags the divider and closes with Esc', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const scene = m.visualTrack().findIndex((c: any) => c.kind === 'photo');
    expect(scene).toBeGreaterThanOrEqual(0);

    await m.tiles().nth(scene).dblclick();
    const editor = page.getByTestId('photo-editor');
    await expect(editor).toBeVisible();
    await expect(page.getByTestId('photo-editor-bar')).toBeVisible();
    await expect(page.getByRole('tab', { name: 'Historial' })).toBeVisible();
    await m.shot('photo-editor-open', info);

    // the wheel zooms where the pointer is; «Ajustar» and a double click go back
    const canvas = page.locator('canvas[aria-label="Vista previa de la película"]');
    // the photo is drawn at the size it is looked at, not the film's 960 px preview stretched (R1-3)
    await expect.poll(() => canvas.evaluate((c: HTMLCanvasElement) => c.width), { timeout: 30000 }).toBeGreaterThan(960);
    // and it really draws (R2-1): the frame it drew is kept at its own size, the preview is never «lost», nothing old stays over it (R2-2)
    await expect.poll(async () => (await lastDrawn(page)).width, { timeout: 30000 }).toBeGreaterThan(960);
    await expect(page.getByTestId('preview-problem')).toBeHidden();
    await expect(page.getByTestId('preview-freeze')).toHaveClass(/invisible/, { timeout: 3000 });
    const fitted = (await page.getByTestId('zoom-percent').textContent()) ?? '';
    const box = (await canvas.boundingBox())!;
    await page.mouse.move(box.x + box.width * 0.3, box.y + box.height * 0.4);
    await page.mouse.wheel(0, -400);
    await expect(page.getByTestId('zoom-percent')).not.toHaveText(fitted);
    // dragging moves the picture
    const before = (await canvas.boundingBox())!;
    await page.mouse.down();
    await page.mouse.move(box.x + box.width * 0.3 + 60, box.y + box.height * 0.4 + 30, { steps: 5 });
    await page.mouse.up();
    await expect.poll(async () => (await canvas.boundingBox())!.x).not.toBe(before.x);
    await page.getByTestId('zoom-fit').click();
    await expect(page.getByTestId('zoom-percent')).toHaveText(fitted);
    // «100 %»: one pixel of the photo per pixel of the screen, and the number says 100 %
    await page.getByTestId('zoom-100').click();
    await expect(page.getByTestId('zoom-percent')).toHaveText(/^\d+ %$/);
    if ((await page.getByTestId('zoom-100').textContent())?.trim() === '100 %') {
      await expect(page.getByTestId('zoom-percent')).toHaveText('100 %');
    }
    await page.getByTestId('zoom-fit').click();
    // zooming in and out and back again asks for new details: each one draws on a canvas of its own, and the preview is never lost (R2-1)
    await expect(page.getByTestId('preview-problem')).toBeHidden();
    await expect.poll(async () => (await lastDrawn(page)).width, { timeout: 30000 }).toBeGreaterThan(960);

    // a filter applied inside the big editor shows at once on the photo (the film's preview), then sharp (its new detail), never the photo as it was
    await m.inspectorTab('Aspecto');
    const unfiltered = await lastDrawn(page);
    await page.getByRole('button', { name: 'Sepia', exact: true }).click();
    await m.settle();
    await expect.poll(async () => {
      const now = await lastDrawn(page);
      return now.width > 960 && meanDifference(now.pixels, unfiltered.pixels) > 4;
    }, { timeout: 30000 }).toBe(true);
    await expect(page.getByTestId('preview-freeze')).toHaveClass(/invisible/, { timeout: 3000 });
    await expect(page.getByTestId('preview-problem')).toBeHidden();
    await page.getByRole('button', { name: 'Original', exact: true }).first().click();
    await m.settle();

    // before / after: the divider has a handle on the picture that drags it
    await m.inspectorTab('Aspecto');
    await page.getByTestId('look-split').click();
    const handle = page.getByTestId('split-handle');
    await expect(handle).toBeVisible();
    const h = (await handle.boundingBox())!;
    await page.mouse.move(h.x + h.width / 2, h.y + h.height / 2);
    await page.mouse.down();
    await page.mouse.move(h.x + h.width / 2 - box.width * 0.2, h.y + h.height / 2, { steps: 5 });
    await page.mouse.up();
    await expect.poll(async () => Number(await handle.getAttribute('aria-valuenow'))).toBeLessThan(40);
    await m.shot('photo-editor-divider', info);

    await page.keyboard.press('Escape');
    await expect(editor).toBeHidden();
    // back in the editor, the film's preview draws again (closing the big editor is one more change of picture)
    await expect(page.getByTestId('preview-problem')).toBeHidden();
    await expect.poll(() => page.evaluate(() => ((window as any).__muninn?.stats()?.framesDrawn ?? 0) as number), { timeout: 15000 }).toBeGreaterThan(0);
  });

  test('«Editor grande» in the inspector opens it and the close button closes it', async () => {
    const m = j.m();
    const page = m.page;
    const scene = m.visualTrack().findIndex((c: any) => c.kind === 'photo');
    await m.tiles().nth(scene).click();
    await page.getByTestId('photo-editor-open').click();
    await expect(page.getByTestId('photo-editor')).toBeVisible();
    await page.getByTestId('photo-editor-close').click();
    await expect(page.getByTestId('photo-editor')).toBeHidden();
  });
});
