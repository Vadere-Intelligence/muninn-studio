// @vitest-environment happy-dom
import { expect, it, vi } from 'vitest';
import type { PlanClip, RenderPlan } from 'muninn-renderer';

vi.mock('muninn-renderer', async (original) => ({
  ...(await original<object>()),
  DetailTexture: class {
    tex = {};
    constructor(_gl: unknown, readonly width: number, readonly height: number) {}
    put = (): void => undefined;
    take = (): void => undefined;
    finish = (): void => undefined;
    dispose = (): void => undefined;
  },
}));
import { PhotoZoom, type ZoomedPlayer } from '../src/player/PhotoZoom';

it('closing the big editor while tiles are on their way leaves nothing waiting, though the player of the film is never ready for parts', async () => {
  const closed: number[] = [];
  let decoded = 0;
  vi.stubGlobal('muninn', { call: async (_m: string, p: { tiles?: unknown[] }) => ({ width: 16320, height: 12240, tile: 512, levels: 3, files: (p.tiles ?? []).map((_t, i) => '/t/' + i + '.jpg') }), cancel: () => undefined, onEvent: () => () => undefined });
  vi.stubGlobal('fetch', async () => ({ ok: true, blob: async () => ({}) }));
  vi.stubGlobal('createImageBitmap', async () => (decoded++, { width: 512, height: 512, close: () => void closed.push(1) }));
  let frames = 0;
  vi.stubGlobal('requestAnimationFrame', (f: () => void) => (frames++, setTimeout(f, 1) as unknown as number));
  vi.stubGlobal('cancelAnimationFrame', (id: number) => clearTimeout(id));
  const player = (busy: boolean): ZoomedPlayer => ({ setPhotoView: () => undefined, setPhotoDetails: () => undefined, preparePhotoView: () => undefined, photoPartBusy: busy });
  const clip = { id: 'a', kind: 'photo', asset: '/a.jpg', assetWidth: 1280, assetHeight: 960, startFrame: 0, frames: 100, fit: 'contain-blur' } as PlanClip;
  const scene = { plan: { width: 1536, height: 864, fps: { num: 25, den: 1 }, look: null, clips: [clip] } as unknown as RenderPlan, clipId: 'a', frame: 0, hold: true, files: { a: { path: '/p/a.jpg' } } };
  const waiting: boolean[] = [];
  const gl = {} as WebGL2RenderingContext;
  const zoom = new PhotoZoom((w) => void waiting.push(w));
  zoom.attach(player(false), gl);
  zoom.setZoom({ view: { scale: 12, x: 0, y: 0 }, viewport: { w: 1536, h: 864 }, fitted: { w: 1536, h: 864 } });
  zoom.setScene(scene);
  await new Promise((r) => setTimeout(r, 12));
  // closed: the film's player is attached (alone = false) and then the scene goes
  zoom.attach(player(true), gl, false);
  zoom.setScene(null);
  const before = frames;
  await new Promise((r) => setTimeout(r, 400));
  const queue = (zoom as unknown as { queue: unknown[] }).queue.length;
  const making = (zoom as unknown as { sharp: { making: unknown } | null }).sharp?.making;
  expect(queue).toBe(0);
  expect(making).toBeNull();
  // nothing is asked for in each frame of the film any more, and every picture decoded is let go
  expect(frames - before).toBeLessThan(5);
  expect(closed.length).toBe(decoded);
  expect(waiting.at(-1)).toBe(false);
  zoom.dispose();
  vi.unstubAllGlobals();
});
