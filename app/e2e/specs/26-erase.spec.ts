import { expect, test } from '@playwright/test';
import { copyFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';

/** With E2E_ERASE_SHOTS=<folder>, copies the light and dark screenshots there (review material). */
const keep = (file: string, name: string): void => {
  const dir = process.env.E2E_ERASE_SHOTS;
  if (dir) {
    mkdirSync(dir, { recursive: true });
    copyFileSync(file, path.join(dir, name));
  }
};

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
    await m.settingsFold('Borrar objetos');
    const open = page.getByTestId('erase-open');
    await expect(open).toBeVisible();
    await page.waitForTimeout(1500);
    test.skip(await open.isDisabled(), 'the inpainting model is not installed here');
    await open.click();
    const stage = page.getByTestId('erase-stage');
    await expect(stage).toBeVisible();
    await expect(page.getByTestId('erase-hint')).toContainText('Haz clic en lo que quieras quitar');
    const photo = stage.getByRole('img', { name: /.+/ }).first();
    await expect(photo).toBeVisible();
    const original = await photo.getAttribute('src');
    const b = (await stage.boundingBox())!;
    await page.mouse.click(b.x + b.width * 0.5, b.y + b.height * 0.5);
    await expect(page.getByTestId('erase-overlay')).toBeVisible({ timeout: 120000 });
    await m.size(1280, 800);
    for (const theme of ['light', 'dark'] as const) {
      await m.theme(theme);
      keep(await m.shot(`erase-selected-${theme}`, info), `erase-selected-${theme}.png`);
    }
    await page.getByTestId('erase-run').click();
    await expect(page.getByTestId('erase-result')).toBeVisible({ timeout: 240000 });
    // the result is looked at closely too (R1-24): its own zoom bar, the wheel zooms it and «Ajustar» goes back
    const resultView = page.getByTestId('erase-result-viewport');
    const resultBar = resultView.getByTestId('zoom-percent');
    const fittedResult = (await resultBar.textContent()) ?? '';
    const rb = (await resultView.boundingBox())!;
    await page.mouse.move(rb.x + rb.width / 2, rb.y + rb.height / 2);
    await page.mouse.wheel(0, -400);
    await expect(resultBar).not.toHaveText(fittedResult);
    await resultView.getByTestId('zoom-fit').click();
    await expect(resultBar).toHaveText(fittedResult);
    for (const theme of ['light', 'dark'] as const) {
      await m.theme(theme);
      keep(await m.shot(`erase-compare-${theme}`, info), `erase-compare-${theme}.png`);
    }
    await page.getByTestId('erase-apply').click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack()[scene].look ?? {})).toMatch(/"erase"/);
    await expect(page.getByTestId('erase-list')).toBeVisible();
    for (const theme of ['light', 'dark'] as const) {
      await m.theme(theme);
      keep(await m.shot(`erase-list-${theme}`, info), `erase-list-${theme}.png`);
    }
    // «Borrar otro» opens on the photo without what was removed, not on the original (R1-7)
    await page.getByTestId('erase-open').click();
    await expect(stage).toBeVisible();
    await expect.poll(async () => stage.getByRole('img', { name: /.+/ }).first().getAttribute('src'), { timeout: 120000 }).not.toBe(original);
    await page.keyboard.press('Escape');
  });

  test('high quality: three variants to pick from, progress and apply', async ({}, info) => {
    test.setTimeout(900000);
    const m = j.m();
    const page = m.page;
    const scene = m.visualTrack().findIndex((c: any) => String(c.source ?? '').includes('colour-1'));
    await m.tiles().nth(scene).click();
    await page.waitForTimeout(800);
    await m.inspectorTab('Más');
    await m.settingsFold('Borrar objetos');
    const open = page.getByTestId('erase-open');
    await expect(open).toBeVisible();
    await page.waitForTimeout(1500);
    test.skip(await open.isDisabled(), 'the inpainting model is not installed here');
    await open.click();
    const stage = page.getByTestId('erase-stage');
    await expect(stage).toBeVisible();
    const b = (await stage.boundingBox())!;
    await page.mouse.click(b.x + b.width * 0.3, b.y + b.height * 0.5);
    await expect(page.getByTestId('erase-overlay')).toBeVisible({ timeout: 120000 });
    const quality = page.getByTestId('erase-editor').getByRole('radio', { name: /^Alta/ });
    test.skip((await quality.count()) === 0, 'the high quality model is not installed here');
    await quality.click();
    // The other journeys run in parallel and use the graphics card too: on an 8 GB card Stable Diffusion can find it full and the dialog says so
    // («Se ha acabado la memoria…», as a person would see it). A person tries again («Reintentar») once the card is free; so does the test, every 45 s for up to
    // six minutes (the other apps free their idle models after three).
    // Any other error fails at once instead of waiting out the timeout.
    const variants = page.getByTestId('erase-variants');
    const error = page.getByTestId('erase-error');
    for (let attempt = 1; ; attempt++) {
      await page.getByTestId(attempt === 1 ? 'erase-run' : 'erase-retry').click();
      await expect(page.getByTestId('erase-progress')).toContainText('calidad alta');
      await expect(variants.or(error)).toBeVisible({ timeout: 480000 });
      if (await variants.isVisible()) {
        break;
      }
      const message = (await error.textContent()) ?? '';
      if (attempt >= 8 || !/memoria/i.test(message)) {
        throw new Error(`the high quality run failed (attempt ${attempt}): ${message}`);
      }
      await page.waitForTimeout(45000);
    }
    await expect(page.getByTestId('erase-variants').getByRole('radio')).toHaveCount(3);
    await page.getByTestId('erase-variant-1').click();
    await expect(page.getByTestId('erase-variant-1')).toHaveAttribute('aria-checked', 'true');
    keep(await m.shot('erase-variants-light', info), 'erase-variants-light.png');
    await page.getByTestId('erase-apply').click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack()[scene].look ?? {})).toMatch(/"quality":"high"/);
  });
});
