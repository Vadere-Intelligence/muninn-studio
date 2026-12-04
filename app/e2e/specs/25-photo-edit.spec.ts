import { expect, test } from '@playwright/test';
import path from 'node:path';
import { journey } from '../lib/app';
import { frameAt, frameDiff } from '../lib/media-tools';

/** Manual photo editing: a tone-curve point and a radial local mask; the export proves the pixels moved only where they should. */
const j = journey({ name: '25-photo-edit' }, (m) => m.openBaseProject().then(() => undefined));

const clipLook = (m: ReturnType<typeof j.m>, i: number): any => m.visualTrack()[i]?.look ?? null;

test.describe('photo editing', () => {
  test('a curve point and a radial mask change the export only where they should @smoke', async ({}, info) => {
    test.setTimeout(900000);
    const m = j.m();
    const page = m.page;
    const framePng = (n: string) => path.join(m.dir, 'frames', `${n}.png`);

    // Baseline export before any edit.
    const before = await m.exportMp4(/Para el móvil/, 'edit-before');
    const plan = await m.plan();
    const photos = plan.clips.filter((c) => c.kind === 'photo');
    const mid = (c: { at: number; len: number }) => c.at + c.len / 2;
    // plan clip 0 is the opening slide: visual scene i is plan clip i + 1
    const curveScene = 1;
    const maskScene = 3;
    const b1 = frameAt(before, mid(photos[curveScene + 1]), { png: framePng('curve-before') });
    const b3 = frameAt(before, mid(photos[maskScene + 1]), { png: framePng('mask-before') });

    // Curve: lift the midtones of scene 1.
    await m.tiles().nth(curveScene).click();
    await m.inspectorTab('Aspecto');
    await page.getByRole('button', { name: 'Curva', exact: true }).click();
    const svg = page.getByRole('img', { name: 'Curva de tonos' });
    await svg.scrollIntoViewIfNeeded();
    const box = (await svg.boundingBox())!;
    await page.mouse.move(box.x + box.width * 0.5, box.y + box.height * 0.5);
    await page.mouse.down();
    await page.mouse.move(box.x + box.width * 0.5, box.y + box.height * 0.3, { steps: 6 });
    await page.mouse.up();
    await m.settle();
    await expect.poll(() => JSON.stringify(clipLook(m, curveScene)?.curve ?? null)).toContain('master');
    await m.shot('curve-editor', info);

    // Radial mask on scene 3, brighter in the middle.
    await m.tiles().nth(maskScene).click();
    await m.inspectorTab('Aspecto');
    await page.getByRole('button', { name: 'Ajustes locales', exact: true }).click();
    await page.getByTestId('mask-add-radial').click();
    await m.settle();
    await expect.poll(() => (clipLook(m, maskScene)?.masks ?? []).length).toBe(1);
    expect(clipLook(m, maskScene).masks[0].kind).toBe('radial');
    await page.getByTestId('mask-overlay').click();
    await page.waitForTimeout(500);
    await m.shot('radial-mask-overlay', info);
    await page.getByTestId('mask-overlay').click();

    const after = await m.exportMp4(/Para el móvil/, 'edit-after');
    const a1 = frameAt(after, mid(photos[curveScene + 1]), { png: framePng('curve-after') });
    const a3 = frameAt(after, mid(photos[maskScene + 1]), { png: framePng('mask-after') });
    expect(frameDiff(b1, a1), 'the curve changed the whole picture').toBeGreaterThan(2);
    const centre = frameDiff(b3, a3, { x: 0.4, y: 0.4, w: 0.2, h: 0.2 });
    const corners = Math.max(frameDiff(b3, a3, { x: 0, y: 0, w: 0.12, h: 0.12 }), frameDiff(b3, a3, { x: 0.88, y: 0.88, w: 0.12, h: 0.12 }));
    info.annotations.push({ type: 'mask', description: `centre=${centre.toFixed(2)} corners=${corners.toFixed(2)}` });
    expect(centre, 'the mask brightened the middle').toBeGreaterThan(3);
    expect(corners, 'the corners stay as they were').toBeLessThan(1.5);
  });
});
