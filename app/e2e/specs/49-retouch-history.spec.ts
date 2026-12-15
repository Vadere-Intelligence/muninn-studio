import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';

/** «Historial de retoques» (punto 7): every retouch of a photo is a step; a step can be undone, gone back to, taken out and compared; the preview never goes black. */
const j = journey({ name: '49-retouch-history' }, (m) => m.openBaseProject().then(() => undefined));

const retouches = (m: ReturnType<typeof j.m>, i: number): { steps: { kind: string }[]; position: number } | null =>
  (m.visualTrack()[i] as { retouches?: { steps: { kind: string }[]; position: number } | null }).retouches ?? null;

test.describe('retouch history', () => {
  test('filters become steps that can be undone, redone, gone back to and taken out @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.tiles().nth(1).click();
    await page.waitForTimeout(800);
    await m.inspectorTab('Aspecto');
    await page.getByRole('button', { name: 'Sepia', exact: true }).click();
    // the last good frame stays over the preview while the new one is built (no black flash)
    await expect(page.getByTestId('preview-freeze')).toBeAttached();
    await m.settle();
    // two looks picked within 1.5 s (MERGE_MS of retouchHistory.ts) are one step on purpose
    await page.waitForTimeout(1600);
    await page.getByRole('button', { name: 'Cine', exact: true }).click();
    await m.settle();
    await expect.poll(() => retouches(m, 1)?.steps.length ?? 0).toBeGreaterThanOrEqual(2);
    const steps = page.getByTestId('retouch-step');
    await expect(steps).toHaveCount(retouches(m, 1)!.steps.length);
    await m.shot('history', info);

    await page.getByTestId('retouch-undo').click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack()[1])).toContain('sepia');
    await page.getByTestId('retouch-redo').click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack()[1])).toMatch(/cine/i);

    await page.getByTestId('retouch-step-original').click();
    await m.settle();
    await expect.poll(() => retouches(m, 1)?.position).toBe(0);

    // before / after of one step, with the divider
    await steps.last().click();
    await m.settle();
    await steps.last().getByTestId('retouch-compare').click();
    await expect(page.getByTestId('retouch-compare-panel')).toBeVisible();
    // the step compares with the handle over the picture, the same one as «Antes / después» (R1-6), and that button is not on meanwhile
    await expect(page.getByTestId('split-handle')).toBeVisible();
    await expect(page.getByTestId('look-split')).toHaveAttribute('aria-pressed', 'false');
    await m.shot('step-compare', info);
    await page.getByTestId('retouch-compare-panel').getByRole('button').first().click();
    await expect(page.getByTestId('split-handle')).toHaveCount(0);

    const count = await steps.count();
    await steps.first().getByTestId('retouch-remove').click();
    await m.settle();
    await expect(steps).toHaveCount(count - 1);
  });
});
