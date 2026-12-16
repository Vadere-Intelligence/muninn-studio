// @vitest-environment happy-dom
import type { PhotoView, RenderPlan } from 'muninn-renderer';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';

// The real player with a renderer that only writes down what it is asked for.
const asked = vi.hoisted(() => [] as string[]);
vi.mock('muninn-renderer', async (original) => ({
  ...(await original<object>()),
  warmUp: () => null,
  warmUpView: () => null,
  FrameRenderer: class {
    renderFrame = async (): Promise<void> => void asked.push('frame');
    renderView = async (_s: unknown, _m: unknown, view: PhotoView): Promise<void> => void asked.push(view.w === 1 ? 'whole' : 'part');
    present = (): void => undefined;
    presentView = (): void => undefined;
    setLookOverrides = (): void => undefined;
    retainOnly = (): void => undefined;
    dispose = (): void => undefined;
  },
}));
vi.mock('@/lib/lookPreview', () => ({ cardIdle: async () => undefined, drawnBySoftware: () => false }));

import { Player, type PreviewSurface } from '../src/player/Player';

let player: Player;
let copies = 0;
const until = async (there: () => boolean): Promise<void> => {
  for (let i = 0; i < 200 && !there(); i++) {
    await new Promise((r) => setTimeout(r, 5));
  }
  expect(there()).toBe(true);
};

beforeEach(() => {
  asked.length = 0;
  copies = 0;
  const canvas = document.createElement('canvas');
  const clip = { id: 'a', kind: 'photo', asset: '/a.jpg', assetWidth: 960, assetHeight: 640, startFrame: 0, frames: 100, fit: 'cover', kenBurns: null };
  const plan = { version: 1, filmId: 'x', width: 960, height: 540, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4, fadeInFrames: 0, fadeOutFrames: 0, clips: [clip], transitions: [], titles: [] } as unknown as RenderPlan;
  player = new Player({ canvas, gl: {} } as unknown as PreviewSurface, plan, null, { onTick: () => undefined, onWhole: () => copies++ });
});
afterEach(() => player.dispose());

it('the whole frame is copied behind the photo only when a part of it is drawn, not with each step of a slider', async () => {
  for (let step = 1; step <= 5; step++) {
    player.setLookOverrides({ film: { exposure: step / 10 } });
    await until(() => asked.length >= step);
  }
  expect(asked.every((a) => a === 'frame')).toBe(true);
  expect(copies).toBe(0);

  const part: PhotoView = { x: 0.4, y: 0.4, w: 0.2, h: 0.2, frameWidth: 4800, frameHeight: 2700, width: 960, height: 540 };
  player.setPhotoView(part);
  await until(() => asked.includes('part'));
  expect(copies).toBe(1);
  expect(asked.indexOf('whole')).toBe(asked.indexOf('part') - 1);

  // another part: the copy is still good
  asked.length = 0;
  player.setPhotoView({ ...part, x: 0.5 });
  await until(() => asked.includes('part'));
  expect(asked).not.toContain('whole');
  expect(copies).toBe(1);

  // back to the whole photo, with another look, and in again: the copy is of now
  player.setPhotoView(null);
  player.setLookOverrides({ film: { exposure: 1 } });
  await until(() => asked.includes('frame'));
  expect(copies).toBe(1);
  player.setPhotoView(part);
  await until(() => asked.includes('whole'));
  await until(() => copies === 2);
});
