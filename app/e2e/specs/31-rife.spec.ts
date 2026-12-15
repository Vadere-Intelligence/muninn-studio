import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';
import type { Muninn } from '../lib/app';
import { frameAt, probe } from '../lib/media-tools';

/** AI slow motion (RIFE): pick «IA» as the slow-motion quality, see it stored, and export the scene. Skips without the optional model. */
const j = journey({ name: '31-rife' }, async (m) => {
  await m.openBaseProject();
});

const RIFE_MS = 20 * 60 * 1000;

const video = (m: Muninn): any => m.visualTrack().filter((c: any) => c.kind === 'video').at(-1);

test.describe('AI slow motion', () => {
  test('the quality picker offers IA for a slowed scene and the export uses it', async ({}, info) => {
    test.setTimeout(60 * 60 * 1000);
    const m = j.m();
    await m.closeDialogs();
    await m.page.locator('[aria-label$=", vídeo"]').last().click();
    await m.page.waitForTimeout(1200);
    await m.inspectorTab('Básico');
    const tool = m.page.getByRole('button', { name: /^Velocidad/ }).first();
    await expect(tool).toBeVisible();
    if ((await tool.getAttribute('aria-expanded')) !== 'true') {
      await tool.click();
    }
    await expect(m.page.getByTestId('slow-quality')).toHaveCount(0);
    // one step down (0,75x): as little as the model has to make, because without a graphics card every picture takes seconds
    const slider = m.page.getByRole('slider', { name: 'Velocidad' });
    await slider.focus();
    await slider.press('ArrowLeft');
    await m.settle(RIFE_MS);
    await expect.poll(() => video(m).video?.speed ?? video(m).speed, { timeout: 15000 }).toBeLessThan(1);
    const picker = m.page.getByRole('radiogroup', { name: 'Calidad de la cámara lenta' });
    await expect(picker).toBeVisible();
    await picker.getByRole('radio', { name: 'IA' }).click();
    await m.settle(RIFE_MS);
    await expect.poll(() => video(m).video?.slowQuality ?? video(m).slowQuality, { timeout: 15000 }).toBe('rife');
    const missing = await m.page.getByTestId('model-offer-slow-motion').count();
    test.skip(missing > 0, 'the RIFE model is not installed here');
    await m.shot('slow-quality-rife', info);
    const file = await m.exportMp4(/Alta calidad/, 'rife');
    const p = probe(file);
    expect(Math.abs(p.duration - (await m.duration()))).toBeLessThan(1.5);
    const plan = await m.plan();
    const clip = plan.clips.filter((c) => c.kind === 'video').at(-1)!;
    // the sample video goes to black between shots: the picture is looked for in several moments of the scene
    const lumas = [0.1, 0.3, 0.5, 0.7, 0.9].map((k) => frameAt(file, clip.at + clip.len * k).meanLuma);
    expect(Math.max(...lumas), `the slowed scene has a picture (${lumas.map((l) => l.toFixed(1)).join(', ')})`).toBeGreaterThan(10);
  });
});
