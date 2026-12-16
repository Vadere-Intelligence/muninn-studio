// @vitest-environment happy-dom
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { ZoomState } from '../src/components/photo/useZoomPan';
import { PictureTiles } from '../src/player/PictureTiles';
import { unevenSize } from '../src/player/Player';

const at = (x: number, scale = 4): ZoomState => ({ view: { scale, x, y: 0 }, viewport: { w: 1000, h: 600 }, fitted: { w: 900, h: 600 } });
const wait = (ms: number): Promise<void> => new Promise((r) => setTimeout(r, ms));
let canvases: [HTMLCanvasElement, HTMLCanvasElement];
let box: HTMLDivElement;
const seen = (): boolean => canvases.some((c) => c.style.visibility !== 'hidden');

beforeEach(() => {
  vi.stubGlobal('muninn', { call: async (_m: string, p: { tiles?: unknown[] }) => ({ width: 4608, height: 3072, tile: 512, levels: 2, files: (p.tiles ?? []).map((_t, i) => `/t/${i}.jpg`) }), cancel: () => undefined, onEvent: () => () => undefined });
  vi.stubGlobal('fetch', async () => ({ ok: true, blob: async () => ({}) }));
  vi.stubGlobal('createImageBitmap', async () => ({ width: 512, height: 512, close: () => undefined }));
  vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue({ drawImage: () => undefined } as never);
  canvases = [document.createElement('canvas'), document.createElement('canvas')];
  canvases.forEach((c) => (c.style.visibility = 'hidden'));
  box = document.createElement('div');
  box.append(...canvases);
});
afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

async function sharp(software: boolean): Promise<PictureTiles> {
  const tiles = new PictureTiles(canvases, () => undefined, undefined, () => software);
  tiles.setZoom(at(0));
  tiles.setPhoto('/p/a.jpg', []);
  await vi.waitFor(() => expect(seen()).toBe(true), { timeout: 3000 });
  await wait(software ? 450 : 150);
  return tiles;
}

it('without a graphics card only the plain picture moves, and the pixels of the photo come back at rest', async () => {
  const tiles = await sharp(true);
  for (let x = 1; x <= 5; x++) {
    tiles.setZoom(at(x * 10));
    // the next step of the hand comes late: the window is drawn some twelve times per second
    await wait(120);
    expect(seen()).toBe(false);
    expect(box.style.willChange).toBe('transform');
  }
  await wait(400);
  expect(seen()).toBe(true);
  expect(box.style.willChange).toBe('');
  // the photo lined up with the screen is not a gesture: nothing flickers
  tiles.setZoom(at(50.4));
  expect(seen()).toBe(true);
  tiles.setZoom(at(50.4, 4.5));
  expect(seen()).toBe(false);
  await wait(500);
  expect(seen()).toBe(true);
  tiles.dispose();
});

it('where two photos share the box that moves, that box is the layer', async () => {
  const moved = document.createElement('div');
  moved.setAttribute('data-zoom-box', '');
  moved.append(box);
  const tiles = await sharp(true);
  tiles.setZoom(at(10));
  expect(moved.style.willChange).toBe('transform');
  expect(box.style.willChange).toBe('');
  await wait(500);
  expect(moved.style.willChange).toBe('');
  expect(seen()).toBe(true);
  tiles.dispose();
});

it('with one, they are never taken away', async () => {
  const tiles = await sharp(false);
  tiles.setZoom(at(80));
  expect(seen()).toBe(true);
  tiles.setZoom(at(80, 6));
  expect(seen()).toBe(true);
  tiles.dispose();
});

for (const software of [true, false]) {
  it(`a retouch that arrives while the photo moves, half a pixel off, does not leave it blurred (${software ? 'without' : 'with'} a graphics card)`, async () => {
    // 100 %: a pixel of the photo takes one of the screen
    const full = at(0, 4608 / 900);
    let now = full;
    let left = 0;
    box.getBoundingClientRect = () => new DOMRect(left, 0, 4608, 3072);
    const move = (x: number): void => {
      now = { ...full, view: { ...full.view, x } };
      left = x;
      tiles.setZoom(now);
    };
    const tiles: PictureTiles = new PictureTiles(canvases, () => undefined, (dx) => move(now.view.x + dx), () => software);
    tiles.setZoom(now);
    tiles.setPhoto('/p/a.jpg', []);
    await vi.waitFor(() => expect(seen()).toBe(true), { timeout: 3000 });
    await wait(500);
    move(-1300.5);
    expect(seen()).toBe(!software);
    await wait(100);
    tiles.setPhoto('/p/a.jpg', [{ path: '/r/1.png', region: { x: 0.1, y: 0.1, w: 0.1, h: 0.1 } }]);
    await wait(1200);
    expect(seen()).toBe(true);
    expect(box.style.willChange).toBe('');
    expect(Number.isInteger(left)).toBe(true);
    tiles.dispose();
  });
}

it('without a graphics card, the tiles that arrive in the middle of a gesture wait for the rest', async () => {
  vi.stubGlobal('fetch', async () => {
    await wait(350);
    return { ok: true, blob: async () => ({}) };
  });
  const tiles = new PictureTiles(canvases, () => undefined, undefined, () => true);
  tiles.setZoom(at(0));
  tiles.setPhoto('/p/a.jpg', []);
  // at rest for long enough to ask for them
  await wait(60);
  for (let x = 1; x <= 12; x++) {
    tiles.setZoom(at(x * 10));
    await wait(100);
    expect(seen()).toBe(false);
  }
  await vi.waitFor(() => expect(seen()).toBe(true), { timeout: 3000 });
  expect(box.style.willChange).toBe('');
  tiles.dispose();
});

it('a photo with a side that is a power of two is read a pixel smaller there, and any other as it is', () => {
  expect(unevenSize(2048, 1536)).toMatchObject({ resizeWidth: 2047, resizeHeight: 1536 });
  expect(unevenSize(1024, 1024)).toMatchObject({ resizeWidth: 1023, resizeHeight: 1023 });
  expect(unevenSize(1536, 1024)).toMatchObject({ resizeWidth: 1536, resizeHeight: 1023 });
  expect(unevenSize(1280, 853)).toEqual({});
});
