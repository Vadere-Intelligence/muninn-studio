import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';

/** Music during videos: the film slider in the Mix tab and the per-scene choice in the inspector, saved in the project and undone. */
const words = { sound: 'Sonido', mix: 'Mezcla', slider: 'Música durante los vídeos', basic: 'Básico', own: 'Otro nivel', film: 'Como en la película', scene: 'Música en esta escena' };
const j = journey({ name: '35-music-under-video' }, async (m) => {
  await m.openBaseProject();
});

test.describe('music during videos', () => {
  test('film slider in the Mix tab', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.closeDialogs();
    await page.getByRole('button', { name: words.sound, exact: true }).click();
    await page.getByRole('radio', { name: words.mix, exact: true }).click();
    const slider = page.getByRole('slider', { name: words.slider });
    await expect(slider).toBeVisible();
    await slider.scrollIntoViewIfNeeded();
    await slider.focus();
    await page.keyboard.press('Home');
    await m.settle();
    await expect.poll(() => m.project().films[0].musicUnderVideo).toBe(0);
    await page.keyboard.press('ArrowRight');
    await page.keyboard.press('ArrowRight');
    await m.settle();
    await m.shot('music-under-video-mix', info);
    await expect.poll(() => m.project().films[0].musicUnderVideo).toBeCloseTo(0.1, 5);
  });

  test('scene choice in the inspector', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.closeDialogs();
    const video = page.locator('[aria-label$=", vídeo"]').first();
    test.skip((await video.count()) === 0, 'no video scene in the base film');
    await video.click();
    await page.waitForTimeout(1200);
    await m.inspectorTab(words.basic);
    await expect(page.getByText(words.scene, { exact: true }).first()).toBeVisible();
    await m.shot('music-under-video-scene-film', info);
    await page.getByRole('radio', { name: words.own, exact: true }).click();
    await m.settle();
    const own = page.getByRole('slider', { name: words.scene });
    await own.focus();
    await page.keyboard.press('Home');
    await m.settle();
    await expect.poll(() => m.visualTrack().find((c: any) => c.kind === 'video').musicUnderVideo).toBe(0);
    await m.shot('music-under-video-scene-own', info);
    await page.getByRole('radio', { name: words.film, exact: true }).click();
    await m.settle();
    await expect.poll(() => m.visualTrack().find((c: any) => c.kind === 'video').musicUnderVideo ?? null).toBeNull();
  });
});
