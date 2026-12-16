// @vitest-environment happy-dom
import type { PhotoView, PlanClip, RenderPlan } from 'muninn-renderer';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

// The real player with a renderer that only writes down what it is asked for.
const asked = vi.hoisted(() => [] as string[]);
const card = vi.hoisted(() => ({ compiled: false, waits: 0 }));
vi.mock('muninn-renderer', async (original) => ({
  ...(await original<object>()),
  warmUp: () => null,
  warmUpView: () => null,
  viewReady: () => card.compiled,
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
vi.mock('@/lib/lookPreview', () => ({ cardIdle: async () => void card.waits++, drawnBySoftware: () => false }));

import { PhotoZoom, type ZoomedPlayer } from '../src/player/PhotoZoom';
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
  Object.assign(card, { compiled: false, waits: 0 });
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

it('after an edit the first picture is already the part: the player before this one had its shader compiled', async () => {
  card.compiled = true;
  player.setPhotoView({ x: 0.4, y: 0.4, w: 0.2, h: 0.2, frameWidth: 4800, frameHeight: 2700, width: 960, height: 540 });
  await until(() => asked.includes('part'));
  expect(asked).toEqual(['whole', 'part']);
});

it('a whole frame waits for the card only while it compiles what draws the parts', async () => {
  const frames = async (n: number): Promise<void> => {
    const from = asked.length;
    for (let i = 1; i <= n; i++) {
      player.setLookOverrides({ film: { exposure: i / 10 } });
      await until(() => asked.length >= from + i);
    }
  };
  await frames(3);
  expect(card.waits).toBe(0);
  player.preparePhotoView();
  await until(() => !player.photoPartBusy);
  card.waits = 0;
  await frames(5);
  expect(card.waits).toBe(0);
});

describe('closing the big editor', () => {
  it('gives nothing of the photo to the player of the film, which is made before the editor says that the photo is gone', () => {
    const told: string[] = [];
    const player = (name: string): ZoomedPlayer => ({ setPhotoView: (v) => void told.push(`${name} view ${v ? 'part' : 'whole'}`), setPhotoDetails: () => void told.push(`${name} details`), preparePhotoView: () => void told.push(`${name} prepare`), photoPartBusy: false });
    const zoom = new PhotoZoom(() => undefined);
    zoom.attach(player('photo'), null);
    const clip = { id: 'a', kind: 'photo', asset: '/a.jpg', assetWidth: 1280, assetHeight: 853, startFrame: 0, frames: 100, fit: 'cover' } as PlanClip;
    zoom.setScene({ plan: { width: 1536, height: 864, fps: { num: 25, den: 1 }, look: null, clips: [clip] } as unknown as RenderPlan, clipId: 'a', frame: 0, hold: false, files: {} });
    expect(told).toContain('photo prepare');
    told.length = 0;
    zoom.attach(player('film'), null, false);
    expect(told).toEqual([]);
    // and the next one of the photo gets it all again
    zoom.attach(player('photo'), null);
    expect(told[0]).toBe('photo prepare');
  });
});

describe('opening the big editor again', () => {
  it('tells the new player what is already known of the photo', async () => {
    vi.stubGlobal('muninn', { call: async () => ({ width: 4608, height: 3072, tile: 512, levels: 2, files: [] }), cancel: () => undefined, onEvent: () => () => undefined });
    const details: (readonly string[])[] = [];
    const player = (): ZoomedPlayer => ({ setPhotoView: () => undefined, setPhotoDetails: (d) => void details.push([...d].map(([id, v]) => `${id} ${v.photoWidth}x${v.photoHeight}`)), preparePhotoView: () => undefined, photoPartBusy: false });
    const clip = { id: 'a', kind: 'photo', asset: '/a.jpg', assetWidth: 1280, assetHeight: 853, startFrame: 0, frames: 100, fit: 'cover' } as PlanClip;
    const scene = { plan: { width: 1536, height: 864, fps: { num: 25, den: 1 }, look: null, clips: [clip] } as unknown as RenderPlan, clipId: 'a', frame: 0, hold: false, files: { a: { path: '/p/a.jpg' } } };
    const zoom = new PhotoZoom(() => undefined);
    zoom.attach(player(), null);
    zoom.setScene(scene);
    await until(() => details.at(-1)?.[0] === 'a 4608x3072');
    // closed: the player of the film, and then no photo
    zoom.attach(player(), null, false);
    zoom.setScene(null);
    // and open again: the player comes first, as in the editor
    details.length = 0;
    zoom.attach(player(), null);
    zoom.setScene(scene);
    expect(details.at(-1)).toEqual(['a 4608x3072']);
    vi.unstubAllGlobals();
  });
});
