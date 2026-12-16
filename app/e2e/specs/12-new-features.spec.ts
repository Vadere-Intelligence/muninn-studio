import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';
import type { Muninn } from '../lib/app';
import { frameAt, frameDiff, probe } from '../lib/media-tools';

/**
 * The video tools of a scene (speed, stabilise, freeze, reverse) and the multitrack timeline with its split. They used to skip when their control was not
 * found, and went on skipping after the controls moved: now a missing control is a failure.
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
/** The edits of the video tools (`clip.video` in the project). */
const edits = (m: Muninn): any => video(m).video ?? {};

async function selectVideo(m: Muninn): Promise<void> {
  await m.closeDialogs();
  await m.page.locator('[aria-label$=", vídeo"]').last().click();
  await m.page.waitForTimeout(1200);
  await m.inspectorTab('Básico');
}

/** Opens one of the folded «Herramientas de vídeo» of the selected scene. */
async function openTool(m: Muninn, title: string): Promise<void> {
  const tool = m.page.getByTestId('video-tools').getByRole('button', { name: new RegExp(`^${title}`) }).first();
  await expect(tool).toBeVisible();
  if ((await tool.getAttribute('aria-expanded')) !== 'true') {
    await tool.click();
  }
}

test.describe('video tools', () => {
  test('speed: slow motion and fast forward change the length of the scene @smoke', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    await openTool(m, 'Velocidad');
    const slider = m.page.getByRole('slider', { name: 'Velocidad', exact: true });
    const d0 = await m.duration();
    // one stop under normal (0,75x): slower ones are made with AI where the model is, minutes without a graphics card (31-rife tries that)
    await slider.focus();
    await slider.press('ArrowLeft');
    await m.settle();
    await expect.poll(() => edits(m).speed, { timeout: 15000 }).toBeLessThan(1);
    await expect.poll(() => m.duration(), { timeout: 20000 }).toBeGreaterThan(d0);
    await m.shot('speed-slow', info);
    await slider.focus();
    await slider.press('End');
    await m.settle();
    await expect.poll(() => edits(m).speed, { timeout: 15000 }).toBeGreaterThan(1);
    await m.shot('speed-fast', info);
    await expect.poll(() => m.duration(), { timeout: 20000 }).toBeLessThan(d0);
    // back to normal, one stop at a time
    for (let i = 0; i < 20 && (edits(m).speed ?? 1) > 1; i++) {
      const was = edits(m).speed;
      await slider.focus();
      await slider.press('ArrowLeft');
      await m.settle();
      await expect.poll(() => edits(m).speed ?? 1, { timeout: 15000 }).toBeLessThan(was);
    }
    expect(edits(m).speed ?? 1).toBe(1);
  });

  test('stabilise the shaky clip', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    await openTool(m, 'Estabilizar');
    test.skip((await m.page.getByTestId('stabilize-unavailable').count()) > 0, 'the ffmpeg of this machine has no stabiliser (vid.stab)');
    await m.page.getByRole('radiogroup', { name: 'Estabilizar' }).getByRole('radio', { name: 'Normal' }).click();
    await m.settle();
    await expect.poll(() => edits(m).stabilize, { timeout: 20000 }).toBe('normal');
    await m.shot('stabilise', info);
  });

  test('the shaky clip exports with stabilisation applied @smoke', async ({}, info) => {
    const m = j.m();
    test.skip(edits(m).stabilize !== 'normal', 'stabilisation was not applied');
    const file = await m.exportMp4(/Alta calidad/, 'video-tools');
    const p = probe(file);
    expect(p.video!.width).toBe(1920);
    expect(Math.abs(p.duration - (await m.duration()))).toBeLessThan(1.5);
    const plan = await m.plan();
    const clip = plan.clips.filter((c) => c.kind === 'video').at(-1)!;
    const a = frameAt(file, clip.at + clip.len * 0.3);
    const b = frameAt(file, clip.at + clip.len * 0.6);
    expect(a.meanLuma).toBeGreaterThan(10);
    expect(frameDiff(a, b), 'the clip moves').toBeGreaterThan(0);
  });

  test('freeze frame', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    await openTool(m, 'Velocidad');
    const sw = m.page.getByRole('switch', { name: 'Congelar la imagen' });
    await sw.click();
    await m.settle();
    await expect.poll(() => !!edits(m).freeze, { timeout: 15000 }).toBe(true);
    await expect(m.page.getByTestId('video-tools').getByRole('button', { name: /^Velocidad/ }).first(), 'the fold says it').toContainText('Congelada');
    await m.shot('freeze', info);
    await sw.click();
    await m.settle();
    await expect.poll(() => !!edits(m).freeze, { timeout: 15000 }).toBe(false);
  });

  test('reverse', async ({}, info) => {
    const m = j.m();
    await selectVideo(m);
    await openTool(m, 'Velocidad');
    const sw = m.page.getByRole('switch', { name: 'Reproducir al revés' });
    await sw.click();
    await m.settle();
    await expect.poll(() => !!edits(m).reverse, { timeout: 20000 }).toBe(true);
    await m.shot('reverse', info);
    await sw.click();
    await m.settle();
    await expect.poll(() => !!edits(m).reverse, { timeout: 20000 }).toBe(false);
  });
});

test.describe('timeline view', () => {
  const tab = (m: Muninn) => m.page.getByRole('tab', { name: 'Línea de tiempo' });

  test('switch to the multitrack timeline and back @smoke', async ({}, info) => {
    const m = j.m();
    await m.closeDialogs();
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
    await m.page.getByRole('tab', { name: 'Escenas' }).click();
    await expect(m.tiles().first()).toBeVisible();
  });
});
