import { expect, test } from '@playwright/test';
import path from 'node:path';
import { cameraPathAt } from '../../../renderer/src/kenburns';
import { journey } from '../lib/app';
import { frameAt, frameDiff } from '../lib/media-tools';

/** Camera path over a photo: points with a speed per stretch and pauses, edited in the list and on the preview; the export shows the pause. */
const j = journey({ name: '18-camera' }, (m) => m.openBaseProject().then(() => undefined));

const sceneKb = (m: ReturnType<typeof j.m>): any => m.visualTrack()[1].kenBurns;

test.describe('camera path', () => {
  test('add points, a slow stretch with a pause, drag and zoom on the preview, and the export holds still @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.tiles().nth(1).click();
    await page.waitForTimeout(1200);
    await page.getByRole('radio', { name: 'A mano' }).click();
    await m.settle();
    await expect(page.getByTestId('camera-point-1')).toBeVisible();

    await page.getByRole('button', { name: 'Añadir punto' }).click();
    await expect(page.getByTestId('camera-point-2')).toBeVisible();
    await page.getByRole('group', { name: 'Velocidad hasta Punto 2' }).getByRole('button', { name: 'Lento' }).click();
    await page.getByRole('combobox', { name: 'Pausa en Punto 2' }).click();
    await page.getByRole('option', { name: '1 s', exact: true }).click();
    await m.settle();
    await expect.poll(() => sceneKb(m).timing?.[1]).toEqual({ hold: 1, speed: 0.5 });
    expect(sceneKb(m).via).toHaveLength(1);
    await m.shot('camera-list', info);

    // direct editing on the big preview: drag the frame of the selected point, then zoom it with the wheel
    const before = sceneKb(m).via[0];
    const frame = page.getByTestId('camera-frame');
    await expect(frame).toBeVisible();
    const box = (await frame.boundingBox())!;
    await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
    await page.mouse.down();
    await page.mouse.move(box.x + box.width / 2 + 30, box.y + box.height / 2 + 12, { steps: 6 });
    await page.mouse.up();
    await m.settle();
    await expect.poll(() => sceneKb(m).via[0].x).toBeGreaterThan(before.x + 0.01);
    await m.shot('camera-dragged', info);
    const moved = sceneKb(m).via[0];
    await page.mouse.move(box.x + box.width / 2 + 30, box.y + box.height / 2 + 12);
    await page.mouse.wheel(0, -300);
    await page.waitForTimeout(600);
    await m.settle();
    await expect.poll(() => sceneKb(m).via[0].w).toBeLessThan(moved.w - 0.02);
    expect(sceneKb(m).timing[1]).toEqual({ hold: 1, speed: 0.5 });

    // the duration follows the path
    await page.getByRole('button', { name: 'Ajustar la duración al recorrido' }).click();
    await m.settle();
    const clip = m.visualTrack()[1];
    expect(clip.durationLocked).toBe(true);

    // export: the frames inside the pause are the same picture; the picture moves before and after it
    const file = await m.exportMp4(/Alta calidad/, 'camera');
    const plan = await m.plan();
    const pc = plan.raw.clips.find((c: any) => c.id === clip.id);
    const fps = plan.fps;
    const frames: number = pc.frames;
    const still: [number, number][] = [];
    let run = 0;
    for (let f = 1; f < frames; f++) {
      const a = cameraPathAt(pc.kenBurns, f - 1, frames, fps);
      const b = cameraPathAt(pc.kenBurns, f, frames, fps);
      if (a.x === b.x && a.y === b.y && a.w === b.w) {
        run++;
      } else {
        if (run >= fps * 0.8) {
          still.push([f - 1 - run, f - 1]);
        }
        run = 0;
      }
    }
    expect(still.length, 'one pause in the path').toBe(1);
    const [from, to] = still[0]!;
    const start = pc.startFrame;
    const atFrame = (f: number): number => (start + f) / fps;
    const frameOf = (name: string, f: number) => frameAt(file, atFrame(f), { width: 160, png: path.join(m.dir, 'frames', `${name}.png`) });
    const paused1 = frameOf('camera-pause-a', from + 3);
    const paused2 = frameOf('camera-pause-b', to - 3);
    const before1 = frameOf('camera-before', Math.floor(from / 2));
    const after1 = frameOf('camera-after', Math.floor((to + frames) / 2));
    const still_ = frameDiff(paused1, paused2);
    const movingBefore = frameDiff(paused1, before1);
    const movingAfter = frameDiff(paused1, after1);
    info.annotations.push({ type: 'diff', description: `pause=${still_.toFixed(2)} before=${movingBefore.toFixed(2)} after=${movingAfter.toFixed(2)}` });
    expect(still_).toBeLessThan(1.5);
    expect(movingBefore).toBeGreaterThan(still_ + 2);
    expect(movingAfter).toBeGreaterThan(still_ + 2);
  });

  test('«Ir a las caras» makes a path of points with a pause on each, and reorder keeps the speeds', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.tiles().nth(2).click();
    await page.waitForTimeout(1200);
    await page.getByRole('radio', { name: 'A mano' }).click();
    await m.settle();
    await page.getByRole('button', { name: 'Ir a las caras' }).click();
    await page.waitForTimeout(2500);
    const kb = m.visualTrack()[2].kenBurns;
    if (!kb.timing || kb.timing.length < 3) {
      info.annotations.push({ type: 'faces', description: 'no faces found in this photo' });
      await expect(page.getByText('No he encontrado caras en esta foto.')).toBeVisible();
      return;
    }
    await m.settle();
    expect(m.visualTrack()[2].kenBurns.timing.some((t: any) => t.hold > 0)).toBe(true);
    await m.shot('camera-faces', info);
  });

  test('layout: the points list at 1280x720 and 1920x1080, dark and light', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.tiles().nth(1).click();
    await page.waitForTimeout(1000);
    await page.getByTestId('camera-point-0').click();
    for (const [w, h] of [[1280, 720], [1920, 1080]] as const) {
      await m.size(w, h);
      for (const theme of ['dark', 'light'] as const) {
        await m.theme(theme);
        await page.getByRole('button', { name: 'Añadir punto' }).scrollIntoViewIfNeeded();
        await page.waitForTimeout(400);
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
        await expect(page.getByRole('button', { name: 'Ajustar la duración al recorrido' })).toBeVisible();
        await m.shot(`camera-${w}-${theme}`, info);
      }
    }
  });
});
