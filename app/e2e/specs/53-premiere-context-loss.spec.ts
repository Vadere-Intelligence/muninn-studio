import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';

/** #49: the graphics card drops the preview while a film that was just made is playing for the first time. */
const j = journey({ name: '53-premiere-context-loss' });

test('the premiere goes on when the graphics card drops the preview, and does not say it has ended (#49)', async () => {
  const m = j.m();
  const page = m.page;
  await m.passCheck();
  await m.setDialogs({ folder: m.media.short, songs: [m.media.songs[0]] });
  await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
  await page.getByRole('radio', { name: 'Mis canciones' }).click();
  await page.getByText('Arrastra tus canciones aquí').click();
  await page.waitForTimeout(1500);
  await page.getByRole('button', { name: /Crear película/ }).click();
  await page.getByLabel('Vista previa de la película').waitFor({ timeout: 900000 });
  await expect(page.getByRole('button', { name: 'Saltar', exact: true })).toBeVisible({ timeout: 60000 });
  await expect.poll(() => m.time(), { timeout: 120000 }).toBeGreaterThan(1);

  // Every state of the end screen is written down from inside the page: it could show for a moment between two looks from here.
  const before = await page.evaluate(() => {
    const w = window as unknown as { __ended: number; __muninn: { time(): number } };
    w.__ended = 0;
    new MutationObserver(() => {
      if ([...document.querySelectorAll('button')].some((b) => b.textContent?.includes('Retocarla antes'))) {
        w.__ended += 1;
      }
    }).observe(document.body, { childList: true, subtree: true });
    const canvas = document.querySelector('canvas[aria-label="Vista previa de la película"]') as HTMLCanvasElement;
    (canvas.getContext('webgl2') as WebGL2RenderingContext).getExtension('WEBGL_lose_context')!.loseContext();
    return w.__muninn.time();
  });
  await expect.poll(() => m.time().catch(() => 0), { message: 'it plays on by itself from where it was', timeout: 30000 }).toBeGreaterThan(before + 1);
  expect(await page.evaluate(() => (window as unknown as { __ended: number }).__ended), 'the end screen did not show').toBe(0);
  await expect(page.getByRole('button', { name: 'Saltar', exact: true })).toBeVisible();
  // The context loss is what this test does on purpose: its GL warnings are not problems of the app.
  const kept = m.problems.filter((p) => !/CONTEXT_LOST|context lost/i.test(p));
  m.problems.splice(0, m.problems.length, ...kept);
});
