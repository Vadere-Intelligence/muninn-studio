import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';

/**
 * "Borrar objetos del vídeo": the optional ProPainter pack (non-commercial licence). The licence line and the missing-pack notice are always checked; the
 * marking, following and filling only run when the pack and SAM 2 are installed here (they are not part of the installers) and skip otherwise.
 */
const j = journey({ name: '32-video-erase' }, (m) => m.openBaseProject().then(() => undefined));

test.describe('video erase', () => {
  test('mark an object, follow it, fill the hole and keep it as a removal of the clip', async ({}, info) => {
    test.setTimeout(1800000);
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    const video = page.locator('[aria-label$=", vídeo"]').first();
    await expect(video).toBeVisible();
    await video.click();
    // without a graphics card the first look at another scene stops the page while its shaders are compiled
    await expect(page.getByRole('tab', { name: 'Básico', exact: true })).toBeVisible({ timeout: 120000 });
    await page.waitForTimeout(800);
    await m.inspectorTab('Básico');
    const tool = page.getByRole('button', { name: /^Borrar objetos del vídeo/ }).first();
    await tool.scrollIntoViewIfNeeded();
    await tool.click();

    // The licence is always said, with or without the pack.
    await expect(page.getByTestId('video-erase-licence')).toContainText('Uso no comercial');
    const open = page.getByTestId('video-erase-open');
    await expect(open).toBeVisible();
    await page.waitForTimeout(1500);
    test.skip(await open.isDisabled(), 'the video removal pack (tools/video-erase/setup.sh) or SAM 2 is not installed here');

    await open.click();
    const stage = page.getByTestId('video-erase-stage');
    await expect(stage).toBeVisible();
    await expect(stage.locator('img').first()).toBeVisible({ timeout: 60000 });
    const b = (await stage.boundingBox())!;
    await page.mouse.click(b.x + b.width * 0.5, b.y + b.height * 0.85);
    await expect(page.getByTestId('video-erase-overlay')).toBeVisible({ timeout: 120000 });
    await page.getByTestId('video-erase-mark').click();
    await expect(page.getByTestId('video-erase-keys')).toBeVisible();
    await page.getByTestId('video-erase-follow').click();
    // (following it on the processor alone can take more than five minutes)
    await expect(page.getByTestId('video-erase-track')).toBeVisible({ timeout: 900000 });
    await page.getByTestId('video-erase-apply').click();
    // When the identity check flagged frames the first click only warns; the second one goes ahead.
    if (await page.getByTestId('video-erase-flagged-confirm').isVisible()) {
      await page.getByTestId('video-erase-apply').click();
    }

    // The job runs in the panel (progress, cancel) and the removal joins the clip when it has finished.
    await expect(page.getByTestId('video-erase-job')).toBeVisible();
    await expect(page.getByTestId('video-erase-list')).toBeVisible({ timeout: 800000 });
    await m.settle();
    const clip = m.visualTrack().find((c: any) => c.kind === 'video') as any;
    expect(clip.video?.erase?.length).toBe(1);
    expect(clip.video.erase[0].keys.length).toBeGreaterThan(0);
  });
});
