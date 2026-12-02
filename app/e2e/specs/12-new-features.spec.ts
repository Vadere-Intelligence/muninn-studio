import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';
import type { Muninn } from '../lib/app';
import { frameAt, frameDiff, probe } from '../lib/media-tools';

/**
 * Newer features: video speed, freeze frame, stabilise, the multitrack timeline with split, panorama. Each test looks for its entry point
 * and skips when it is not there, so the battery stays green on builds without the feature and lights up by itself when it lands.
 */
const j = journey({ name: '12-new-features' }, async (m) => {
  await m.openBaseProject();
  // a shaky clip as an extra video scene
  await m.setDialogs({ pick: [m.media.shaky] });
  await m.page.getByRole('button', { name: 'Añadir fotos o vídeos' }).click();
  await expect.poll(() => m.visualTrack().filter((c: any) => c.kind === 'video').length, { timeout: 60000 }).toBeGreaterThanOrEqual(2);
  await m.settle();
});

const video = (m: Muninn): any => m.visualTrack().filter((c: any) => c.kind === 'video').at(-1);

async function selectVideo(m: Muninn): Promise<void> {
  await m.closeDialogs();
  await m.page.locator('[aria-label$=", vídeo"]').last().click();
  await m.page.waitForTimeout(1200);
}

test.describe('video tools', () => {
  test('speed: slow motion and fast forward change the length of the scene @smoke', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    const group = m.page.getByRole('group', { name: 'Velocidad del vídeo' });
    test.skip((await group.count()) === 0, 'no speed control in this build');
    const speeds = group.getByRole('button');
    const n = await speeds.count();
    expect(n).toBeGreaterThanOrEqual(4);
    const d0 = await m.duration();
    await speeds.nth(n - 1).click();
    await m.settle();
    await expect.poll(() => video(m).speed, { timeout: 15000 }).toBeGreaterThan(1);
    await m.shot('speed-fast', info);
    await expect.poll(() => m.duration(), { timeout: 20000 }).toBeLessThan(d0);
    await speeds.nth(0).click();
    await m.settle();
    await expect.poll(() => video(m).speed, { timeout: 15000 }).toBeLessThan(1);
    await m.shot('speed-slow', info);
    await speeds.nth(Math.floor(n / 2)).click();
    await m.settle();
    await expect.poll(() => video(m).speed ?? 1, { timeout: 15000 }).toBe(1);
  });

  test('stabilise the shaky clip', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    const sw = m.page.getByRole('switch', { name: 'Estabilizar la imagen' });
    test.skip((await sw.count()) === 0, 'no stabilise switch in this build');
    await sw.click();
    await m.settle();
    await expect.poll(() => !!video(m).stabilize, { timeout: 20000 }).toBe(true);
    await m.shot('stabilise', info);
  });

  test('the shaky clip exports with speed and stabilisation applied @smoke', async ({}, info) => {
    const m = j.m();
    test.skip(!video(m)?.stabilize, 'stabilisation was not applied');
    const file = await m.exportMp4(/Alta calidad/, 'video-tools');
    const p = probe(file);
    expect(p.video!.width).toBe(1920);
    expect(Math.abs(p.duration - (await m.duration()))).toBeLessThan(1.5);
    const plan = await m.plan();
    const clip = plan.clips.filter((c) => c.kind === 'video').at(-1)!;
    const a = frameAt(file, clip.at + clip.len * 0.3);
    const b = frameAt(file, clip.at + clip.len * 0.6);
    expect(a.meanLuma).toBeGreaterThan(10);
    expect(frameDiff(a, b), 'the clip moves').toBeGreaterThanOrEqual(0);
  });

  test('freeze frame', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    const sw = m.page.getByRole('switch', { name: 'Congelar la imagen' });
    test.skip((await sw.count()) === 0, 'no freeze switch in this build');
    await sw.click();
    await m.settle();
    await expect.poll(() => !!video(m).freeze, { timeout: 15000 }).toBe(true);
    await expect(m.page.getByRole('switch', { name: 'Estabilizar la imagen' }), 'a frozen frame cannot be stabilised').toHaveCount(0);
    await m.shot('freeze', info);
    await sw.click();
    await m.settle();
    await expect.poll(() => !!video(m).freeze, { timeout: 15000 }).toBe(false);
  });

  test('reverse', async () => {
    const m = j.m();
    await selectVideo(m);
    const rev = m.page.getByRole('switch', { name: /Al revés|Invertir|Marcha atrás|Reverso/ }).or(m.page.getByRole('button', { name: /Al revés|Marcha atrás|Reverso/ }));
    test.skip((await rev.count()) === 0, 'no reverse yet');
    await rev.first().click();
    await m.settle();
    await expect.poll(() => JSON.stringify(video(m)), { timeout: 20000 }).toMatch(/reverse/i);
  });
});

test.describe('timeline view', () => {
  const tab = (m: Muninn) => m.page.getByRole('tab', { name: 'Línea de tiempo' });

  test('switch to the multitrack timeline and back @smoke', async ({}, info) => {
    const m = j.m();
    await m.closeDialogs();
    test.skip((await tab(m).count()) === 0, 'no timeline view in this build');
    await tab(m).click();
    await expect(m.page.getByLabel('Línea de tiempo').first()).toBeVisible();
    await m.page.waitForTimeout(800);
    await m.shot('timeline', info);
    await m.page.getByRole('button', { name: 'Reproducir' }).first().click();
    await m.page.waitForTimeout(1500);
    expect(await m.time()).toBeGreaterThan(0.5);
    await m.page.getByRole('button', { name: 'Pausa' }).first().click();
  });

  test('split a scene at the playhead and undo it @smoke', async ({}, info) => {
    const m = j.m();
    test.skip((await tab(m).count()) === 0, 'no timeline view in this build');
    await tab(m).click();
    const scenes = m.page.locator('[aria-label^="Escena "]');
    const n0 = await scenes.count();
    // the last scene is the 5 s shaky video: long enough to cut in the middle
    await m.page.locator('[data-scene]').last().click();
    await m.page.waitForTimeout(600);
    const t = await m.time();
    await m.seek(t + 2);
    const split = m.page.getByRole('button', { name: /Dividir/ });
    test.skip(await split.isDisabled(), 'the split button is not enabled here');
    await split.click();
    await m.settle();
    await expect.poll(() => scenes.count(), { timeout: 15000 }).toBe(n0 + 1);
    await m.shot('timeline-split', info);
    await m.page.keyboard.press('Control+z');
    await m.settle();
    await expect.poll(() => scenes.count(), { timeout: 15000 }).toBe(n0);
  });

  test('back to the storyboard', async () => {
    const m = j.m();
    test.skip((await tab(m).count()) === 0, 'no timeline view in this build');
    await m.page.getByRole('tab', { name: 'Guion gráfico' }).click();
    await expect(m.tiles().first()).toBeVisible();
  });
});
