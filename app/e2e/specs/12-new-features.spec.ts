import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';
import type { Muninn } from '../lib/app';
import { frameAt, frameDiff, probe } from '../lib/media-tools';

/**
 * Features that are being added while this battery is maintained: each test looks for its entry point and skips when it is not there, so
 * the battery is green today and lights up by itself. When a feature lands, tighten its selectors here.
 */
const j = journey({ name: '12-new-features' }, async (m) => {
  await m.openBaseProject();
  // a shaky clip as an extra video scene
  await m.setDialogs({ pick: [m.media.shaky] });
  await m.page.getByRole('button', { name: 'Añadir fotos o vídeos' }).click();
  await m.settle();
});

const control = (m: Muninn, re: RegExp) => m.page.getByRole('button', { name: re }).or(m.page.getByRole('switch', { name: re })).or(m.page.getByRole('slider', { name: re })).or(m.page.getByRole('radio', { name: re }));

async function selectVideo(m: Muninn): Promise<void> {
  await m.closeDialogs();
  await m.page.locator('[aria-label$=", vídeo"]').last().click();
  await m.page.waitForTimeout(1200);
}

const video = (m: Muninn): any => m.visualTrack().filter((c: any) => c.kind === 'video').at(-1);

test.describe('video tools', () => {
  test('speed', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    const speed = control(m, /Velocidad/);
    test.skip((await speed.count()) === 0, 'no speed control yet');
    const d0 = await m.duration();
    await speed.first().focus();
    await m.page.keyboard.press('End');
    await m.settle();
    await m.shot('speed', info);
    expect(await m.duration(), 'a faster clip shortens the film').toBeLessThan(d0);
  });

  test('stabilise', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    const sw = control(m, /Estabilizar|Estabilización/);
    test.skip((await sw.count()) === 0, 'no stabilise switch yet');
    await sw.first().click();
    await m.settle();
    await expect.poll(() => JSON.stringify(video(m)), { timeout: 20000 }).toMatch(/stabili[sz]/i);
    await m.shot('stabilise', info);
  });

  test('reverse', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    const rev = control(m, /Al revés|Invertir|Marcha atrás|Reverso/);
    test.skip((await rev.count()) === 0, 'no reverse control yet');
    await rev.first().click();
    await m.settle();
    await expect.poll(() => JSON.stringify(video(m)), { timeout: 20000 }).toMatch(/reverse/i);
    await m.shot('reverse', info);
  });

  test('split at the playhead', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    const split = control(m, /Dividir|Cortar aquí|Partir/);
    test.skip((await split.count()) === 0, 'no split yet');
    const n = await m.tiles().count();
    await m.seek((await m.time()) + 1.5);
    await split.first().click();
    await m.settle();
    await expect.poll(() => m.tiles().count(), { timeout: 20000 }).toBe(n + 1);
    await m.shot('split', info);
  });

  test('freeze frame', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    const freeze = control(m, /Congelar|Foto fija|Pausa en imagen/);
    test.skip((await freeze.count()) === 0, 'no freeze frame yet');
    const n = await m.tiles().count();
    await freeze.first().click();
    await m.settle();
    await expect.poll(() => m.tiles().count(), { timeout: 20000 }).toBeGreaterThan(n);
    await m.shot('freeze', info);
  });

  test('the shaky clip exports with the effects applied', async ({}) => {
    const m = j.m();
    const applied = /stabili[sz]|reverse|"speed"/i.test(JSON.stringify(video(m) ?? {}));
    test.skip(!applied, 'no video tool was applied (not in this build yet)');
    const file = await m.exportMp4(/Alta calidad/, 'video-tools');
    expect(probe(file).video!.width).toBe(1920);
    const plan = await m.plan();
    const clip = plan.clips.filter((c) => c.kind === 'video').at(-1)!;
    const a = frameAt(file, clip.at + clip.len * 0.3);
    const b = frameAt(file, clip.at + clip.len * 0.6);
    expect(frameDiff(a, b)).toBeGreaterThan(0);
  });
});

test.describe('timeline view and tracking', () => {
  test('timeline view', async ({}, info) => {
    const m = j.m();
    await m.closeDialogs();
    const entry = m.page.getByRole('button', { name: /Línea de tiempo|Timeline/i }).or(m.page.getByRole('tab', { name: /Línea de tiempo|Timeline/i })).or(m.page.getByRole('radio', { name: /Línea de tiempo|Timeline/i }));
    test.skip((await entry.count()) === 0, 'no timeline view yet');
    await entry.first().click();
    await m.page.waitForTimeout(800);
    await m.shot('timeline-view', info);
    // the film still plays from here
    await m.page.getByRole('button', { name: 'Reproducir' }).first().click();
    await m.page.waitForTimeout(1500);
    expect(await m.time()).toBeGreaterThan(0.5);
    await m.page.getByRole('button', { name: 'Pausa' }).first().click();
  });

  test('tracking (follow a subject)', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    const entry = control(m, /Seguir|Seguimiento|Tracking/);
    test.skip((await entry.count()) === 0, 'no tracking yet');
    await entry.first().click();
    await m.page.waitForTimeout(1000);
    await m.shot('tracking', info);
  });

  test('GPX route on the map', async ({}, info) => {
    const m = j.m();
    await m.closeDialogs();
    const gpx = m.page.getByRole('button', { name: /GPX/i });
    test.skip((await gpx.count()) === 0, 'GPX is only offered in the map panel of a trip project (see 04-map)');
    await m.shot('gpx', info);
  });
});
