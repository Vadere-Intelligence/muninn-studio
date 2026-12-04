import { expect, test } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { frameAt } from '../lib/media-tools';

/** Luma transitions ("Cortinillas"): their own picker family with live previews, a picture imported as a user mask, and the export drawing the mask. */
const j = journey({ name: '19-cortinillas' }, (m) => m.openBaseProject().then(() => undefined));

const shotsDir = process.env.E2E_SHOTS_DIR;

test.describe('cortinillas (luma masks)', () => {
  test('the family is in the picker with live previews, both themes, and one can be picked @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await m.chips().nth(2).click();
    await page.waitForTimeout(2500);
    const search = page.getByRole('searchbox', { name: 'Buscar transición' });
    await search.fill('Cortinillas');
    await page.waitForTimeout(2000);
    const grid = page.locator('[aria-label="Transiciones"] button[data-transition]');
    expect(await grid.count()).toBeGreaterThanOrEqual(30);
    for (const theme of ['dark', 'light'] as const) {
      await m.theme(theme);
      await page.waitForTimeout(900);
      const file = await m.shot(`cortinillas-${theme}`, info);
      if (shotsDir) {
        mkdirSync(shotsDir, { recursive: true });
        copyFileSync(file, path.join(shotsDir, `cortinillas-${theme}.png`));
      }
    }
    await search.fill('Espiral');
    await page.waitForTimeout(1200);
    await grid.first().click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack())).toContain('LumaSpiral');
  });

  test('a picture imported in the picker becomes a luma transition under Mis efectos', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const mask = path.join(m.dir, 'barrido-gris.png');
    execFileSync('ffmpeg', ['-v', 'error', '-y', '-f', 'lavfi', '-i', 'nullsrc=s=1280x720', '-vf', "geq=lum='X*255/W':cb=128:cr=128", '-frames:v', '1', mask]);
    await page.keyboard.press('Escape');
    await m.chips().nth(3).click();
    await page.waitForTimeout(2000);
    await m.setDialogs({ shader: mask });
    await page.getByTestId('import-transition').click();
    await expect(page.getByText('Transición importada')).toBeVisible({ timeout: 15000 });
    await page.waitForTimeout(1500);
    const mine = page.locator('[aria-label="Transiciones"]').getByRole('button', { name: 'Barrido gris', exact: true });
    await expect(mine).toBeVisible({ timeout: 10000 });
    await m.shot('mis-efectos-mask', info);
    await mine.click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack())).toContain('user:barrido-gris');
  });

  test('the export carries the masks and draws the wipe', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    const file = await m.exportMp4(/Alta calidad/, 'cortinillas');
    const plan = await m.plan();
    const raw: any = plan.raw;
    const masks: Record<string, string> = raw.transitionMasks ?? {};
    expect(Object.keys(masks)).toEqual(expect.arrayContaining(['LumaSpiral', 'user:barrido-gris']));
    for (const f of Object.values(masks)) {
      expect(existsSync(f), `mask ${f} exists`).toBe(true);
    }
    const t = (raw.transitions ?? []).find((x: any) => x.name === 'LumaSpiral');
    expect(t, 'the plan has the spiral transition').toBeTruthy();
    const fps = raw.fps.num / raw.fps.den;
    const mid = frameAt(file, (t.startFrame + t.frames / 2) / fps, { png: path.join(m.dir, 'frames', 'spiral-mid.png') });
    expect(mid.meanLuma).toBeGreaterThan(3);
    info.annotations.push({ type: 'frames', description: 'spiral-mid saved to frames/' });
  });
});
