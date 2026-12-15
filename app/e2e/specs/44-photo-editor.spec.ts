import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';

/**
 * The big photo editor (Pedro's points 4, 6 and 8): double click on a photo scene opens it full window, the wheel zooms and «Ajustar»
 * goes back, the camera points are on the photo, the before / after divider is dragged on the picture, and Esc closes it.
 * «Borrar objetos» chains removals with «Seguir quitando» (skipped without the models).
 */
const j = journey({ name: '44-photo-editor' }, (m) => m.openBaseProject().then(() => undefined));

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
    await expect(page.getByTestId('zoom-percent')).toHaveText('100 %');
    await page.getByTestId('zoom-fit').click();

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
