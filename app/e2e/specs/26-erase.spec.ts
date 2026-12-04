import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';

/** "Borrar objetos": click an object, see the mask, remove it, compare before / after and keep it as a non-destructive removal. Skips without the models. */
const j = journey({ name: '26-erase' }, async (m) => {
  await m.createProject(m.media.bw, [m.media.songs[1]]);
});

test.describe('erase objects', () => {
  test('select, remove, compare and apply', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const scene = m.visualTrack().findIndex((c: any) => String(c.source ?? '').includes('colour-1'));
    expect(scene).toBeGreaterThanOrEqual(0);
    await m.tiles().nth(scene).click();
    await page.waitForTimeout(800);
    await m.inspectorTab('Más');
    await page.getByRole('button', { name: /^Borrar objetos/ }).click();
    const open = page.getByTestId('erase-open');
    await expect(open).toBeVisible();
    await page.waitForTimeout(1500);
    test.skip(await open.isDisabled(), 'the inpainting model is not installed here');
    await open.click();
    const stage = page.getByTestId('erase-stage');
    await expect(stage).toBeVisible();
    await expect(page.getByTestId('erase-hint')).toContainText('Haz clic en lo que quieras quitar');
    const b = (await stage.boundingBox())!;
    await page.mouse.click(b.x + b.width * 0.5, b.y + b.height * 0.5);
    await expect(page.getByTestId('erase-overlay')).toBeVisible({ timeout: 120000 });
    await m.shot('erase-selected', info);
    await page.getByTestId('erase-run').click();
    await expect(page.getByTestId('erase-result')).toBeVisible({ timeout: 240000 });
    await m.shot('erase-compare', info);
    await page.getByTestId('erase-apply').click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack()[scene].look ?? {})).toMatch(/"erase"/);
    await expect(page.getByTestId('erase-list')).toBeVisible();
    await m.shot('erase-list', info);
  });
});
