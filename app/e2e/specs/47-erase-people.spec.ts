import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';

/**
 * "Borrar objetos" → "Personas": the people of the photo get an outline, a click picks one whole person (or a box drawn by hand, when the detector
 * missed them), and the fill removes them. Skips without the models (LaMa and SAM 2; Florence-2 for the outlines).
 */
const j = journey({ name: '47-erase-people' }, async (m) => {
  await m.createProject(m.media.bw, [m.media.songs[1]]);
});

test.describe('erase people', () => {
  test('pick a whole person and remove them', async ({}, info) => {
    test.setTimeout(600000);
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
    const people = page.getByTestId('erase-editor').getByRole('radio', { name: /^Personas/ });
    test.skip((await people.count()) === 0, 'the model that selects objects (SAM 2) is not installed here');
    await people.click();
    await expect(page.getByTestId('erase-hint')).toContainText('quitarla entera');
    const stage = page.getByTestId('erase-stage');
    const b = (await stage.boundingBox())!;
    // the test photos may have nobody in them: when the detector finds someone, click them; otherwise draw a box like a person would
    const first = page.getByTestId('erase-person-0');
    const none = page.getByTestId('erase-people-none').or(page.getByTestId('erase-people-error'));
    await expect(first.or(none).or(page.getByText('hace falta otro modelo'))).toBeVisible({ timeout: 180000 });
    // E2E_EXPECT_PEOPLE=1 (a library whose photo has people, with the models installed): finding nobody is a failure, not a reason to draw a box (R1-12)
    if (process.env.E2E_EXPECT_PEOPLE === '1') {
      await expect(first, 'the detector must find the people of the photo').toBeVisible();
    }
    // a box drawn by hand is drawn on the photo and a click on it takes it out again (R1-23)
    const drawBox = async (): Promise<void> => {
      await page.mouse.move(b.x + b.width * 0.35, b.y + b.height * 0.2);
      await page.mouse.down();
      await page.mouse.move(b.x + b.width * 0.55, b.y + b.height * 0.9, { steps: 8 });
      await page.mouse.up();
    };
    if (await first.isVisible()) {
      const p = (await first.boundingBox())!;
      await page.mouse.click(p.x + p.width / 2, p.y + p.height * 0.35);
      await expect(first).toHaveAttribute('data-chosen', 'true');
    } else {
      await drawBox();
      const hand = page.getByTestId('erase-person-hand');
      await expect(hand).toBeVisible();
      await page.mouse.click(b.x + b.width * 0.45, b.y + b.height * 0.5);
      await expect(hand).toHaveCount(0);
      await drawBox();
    }
    await expect(page.getByTestId('erase-overlay')).toBeVisible({ timeout: 120000 });
    await expect(page.getByTestId('erase-people-note').or(page.getByTestId('erase-warning'))).toBeVisible();
    await m.shot('erase-people-selected', info);
    await page.getByTestId('erase-run').click();
    await expect(page.getByTestId('erase-result')).toBeVisible({ timeout: 240000 });
    await page.getByTestId('erase-apply').click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack()[scene].look ?? {})).toMatch(/"erase"/);
  });
});
