import { photoPointAt, type PhotoView, type PlanClip, type RenderPlan, type SpotOp } from 'muninn-renderer';
import { describe, expect, it } from 'vitest';
import { meanwhile, spotBox } from '../src/lib/fullPatches';
import { alignToPhoto, blockPart, coversView, joinBlocks, levelSize, missingTiles, tilesFor, unevenBlock, visiblePart, wantedView, wholeShare, MAX_TILES, MAX_VIEW_PIXELS, type PhotoInfo, type Zoomed } from '../src/lib/photoView';
import { clampView, oneToOneScale } from '../src/lib/zoomPan';
import { placementOf } from '../src/player/PhotoZoom';

/** The photo of a phone of 200 megapixels, contained in a 16:9 frame on a window of 1488 x 1008. */
const info: PhotoInfo = { width: 16320, height: 12240, tile: 512, levels: 3 };
const NATURAL = 21760;
const fitted = { w: 1488, h: 837 };
const viewport = { w: 1488, h: 1008 };
const at = (scale: number, x = 0, y = 0, dpr = 1): Zoomed => ({ view: clampView({ scale, x, y }, viewport, fitted, 100), viewport, fitted, dpr });
const oneToOne = oneToOneScale(NATURAL, fitted.w);

describe('the part of the frame on screen', () => {
  it('is all of it at «Ajustar» and a small piece when zoomed in', () => {
    expect(visiblePart(at(1))).toEqual({ x: 0, y: 0, w: 1, h: 1 });
    const p = visiblePart(at(4))!;
    expect(p.w).toBeCloseTo(0.25, 9);
    expect(p.x).toBeCloseTo(0.375, 9);
    expect(p.h).toBeCloseTo(1008 / (837 * 4), 9);
  });

  it('follows the picture: moved right, the part on screen goes left', () => {
    expect(visiblePart(at(4, 300))!.x).toBeLessThan(visiblePart(at(4))!.x);
    expect(visiblePart(at(4, 99999))!.x).toBe(0);
  });

  it('is nothing before the window is measured', () => {
    expect(visiblePart({ ...at(2), viewport: { w: 0, h: 0 } })).toBeNull();
  });
});

describe('the part that is drawn', () => {
  it('none while the whole frame has enough pixels', () => {
    expect(wantedView(at(1), NATURAL, 1536)).toBeNull();
    expect(wantedView(at(1.03), NATURAL, 1536)).toBeNull();
    expect(wantedView(at(1.2), NATURAL, 1536)).not.toBeNull();
  });

  it('at 100 % has a pixel for every pixel of the screen and of the photo, with a margin', () => {
    const v = wantedView(at(oneToOne), NATURAL, 1536)!;
    expect(v.frameWidth).toBeCloseTo(NATURAL, 6);
    expect(v.width).toBeGreaterThan(1488 * 1.49);
    expect(v.width).toBeLessThan(1488 * 1.51 + 2);
    expect(v.w * v.frameWidth).toBeCloseTo(v.width, 6);
    // whole pixels of the frame
    expect(v.x * v.frameWidth).toBeCloseTo(Math.round(v.x * v.frameWidth), 6);
    expect(coversView(v, at(oneToOne))).toBe(true);
  });

  it('past 100 % no more pixels are drawn than the photo has: the part gets smaller', () => {
    const v = wantedView(at(oneToOne * 4), NATURAL, 1536)!;
    expect(v.frameWidth).toBeCloseTo(NATURAL, 6);
    expect(v.width).toBeLessThan(600);
  });

  it('never passes the limit, also on a big and dense screen, and always covers what is seen', () => {
    for (const dpr of [1, 2, 3]) {
      for (const scale of [1.5, 3, 7, oneToOne, 40]) {
        for (const [x, y] of [[0, 0], [9999, 9999], [-9999, 300]] as const) {
          const z = { ...at(scale, x, y, dpr), viewport: { w: 1900, h: 1008 } };
          const v = wantedView(z, NATURAL, 1536);
          if (v) {
            expect(v.width * v.height).toBeLessThan(Math.max(MAX_VIEW_PIXELS, 1900 * dpr * 1008 * dpr) * 1.1);
            expect(coversView(v, z)).toBe(true);
            expect(v.x).toBeGreaterThanOrEqual(0);
            expect(v.x + v.w).toBeLessThanOrEqual(1 + 1 / v.frameWidth);
          }
        }
      }
    }
  });

  it('a small move stays inside the margin, a long one does not', () => {
    const v = wantedView(at(oneToOne), NATURAL, 1536)!;
    expect(coversView(v, at(oneToOne, 300, 200))).toBe(true);
    expect(coversView(v, at(oneToOne, 500, 0))).toBe(false);
  });
});

describe('the pixels of the photo on the pixels drawn', () => {
  const view: PhotoView = { x: 100 / 2000, y: 50 / 1000, w: 0.5, h: 0.5, frameWidth: 2000, frameHeight: 1000, width: 1000, height: 500 };
  const phase = (v: PhotoView, point: (x: number, y: number) => readonly [number, number]): number[] => point(v.x, v.y).map((p) => Math.abs(p - Math.round(p)));

  it('moves the part by the fraction that is left over', () => {
    const point = (x: number, y: number): readonly [number, number] => [x * 2000 - 12.5, y * 1000 + 0.3];
    const v = alignToPhoto(view, point);
    phase(v, point).forEach((p) => expect(p).toBeLessThan(1e-6));
    expect(Math.abs(v.x - view.x) * 2000).toBeLessThanOrEqual(0.5 + 1e-9);
    expect(v.width).toBe(view.width);
  });

  it('also when the photo is turned', () => {
    const point = (x: number, y: number): readonly [number, number] => [y * 1000 + 0.25, 1999.4 - x * 2000];
    phase(alignToPhoto(view, point), point).forEach((p) => expect(p).toBeLessThan(1e-6));
  });

  it('leaves alone a photo that is reduced or straightened', () => {
    expect(alignToPhoto(view, (x, y) => [x * 4000 + 0.3, y * 2000 + 0.3])).toEqual(view);
    expect(alignToPhoto(view, (x, y) => [x * 1998 + y * 60 + 0.3, y * 999 - x * 120])).toEqual(view);
  });
});

describe('the tiles of a part', () => {
  it('the smallest level that has a pixel for each one drawn', () => {
    const region = { x: 0.4, y: 0.4, w: 0.1, h: 0.1 };
    expect(tilesFor(region, 1, info).level).toBe(0);
    expect(tilesFor(region, 1.9, info).level).toBe(0);
    expect(tilesFor(region, 2, info).level).toBe(1);
    expect(tilesFor(region, 4.5, info).level).toBe(2);
    expect(tilesFor(region, 40, info).level).toBe(2);
    // enlarged: there is nothing finer than the photo
    expect(tilesFor(region, 0.2, info).level).toBe(0);
  });

  it('covers the region and no more than a tile around it', () => {
    for (const region of [{ x: 0.4, y: 0.4, w: 0.1, h: 0.1 }, { x: 0, y: 0, w: 0.05, h: 0.2 }, { x: 0.93, y: 0.95, w: 0.07, h: 0.05 }]) {
      for (const density of [1, 2, 4]) {
        const block = tilesFor(region, density, info);
        const part = blockPart(block, info).region;
        expect(part.x).toBeLessThanOrEqual(region.x + 1e-9);
        expect(part.y).toBeLessThanOrEqual(region.y + 1e-9);
        expect(part.x + part.w).toBeGreaterThanOrEqual(region.x + region.w - 1e-9);
        expect(part.y + part.h).toBeGreaterThanOrEqual(region.y + region.h - 1e-9);
        expect(part.w).toBeLessThanOrEqual(region.w + (2 * 512 * 2 ** block.level) / info.width + 1e-9);
      }
    }
  });

  it('a region too big goes to a smaller level instead of filling the graphics card', () => {
    const block = tilesFor({ x: 0, y: 0, w: 1, h: 0.2 }, 1, info);
    expect(block.level).toBe(1);
    expect((block.c1 - block.c0) * (block.r1 - block.r0)).toBeLessThanOrEqual(MAX_TILES);
  });

  it('the effects that need the whole photo get it at the size that fits', () => {
    expect(wholeShare(16320, 12240)).toBe(0.25);
    expect(wholeShare(4000, 3000)).toBe(1);
  });

  it('odd sizes: the last tile holds the pixel left over', () => {
    const odd: PhotoInfo = { width: 5001, height: 1203, tile: 512, levels: 2 };
    expect(levelSize(odd, 1)).toEqual({ w: 2501, h: 602 });
    const part = blockPart({ level: 1, c0: 4, r0: 1, c1: 5, r1: 2 }, odd);
    expect([part.width, part.height]).toEqual([2501 - 2048, 602 - 512]);
    expect(part.region.x + part.region.w).toBeCloseTo(5002 / 5001, 9);
  });

  it('asks only for what is new, from the middle outwards', () => {
    const block = { level: 0, c0: 0, r0: 0, c1: 5, r1: 3 };
    const all = missingTiles(block);
    expect(all).toHaveLength(15);
    expect(all[0]).toEqual([2, 1]);
    const fresh = missingTiles(block, { level: 0, c0: 0, r0: 0, c1: 4, r1: 3 });
    expect(fresh.every(([c]) => c === 4)).toBe(true);
    expect(fresh).toHaveLength(3);
    // another level has other pixels
    expect(missingTiles(block, { level: 1, c0: 0, r0: 0, c1: 9, r1: 9 })).toHaveLength(15);
  });
});

describe('a stroke on the photo while its full result is made', () => {
  const spot = (id: string, x: number): SpotOp => ({ id, kind: 'heal', points: [{ x, y: 0.5 }], radius: 0.01 }) as SpotOp;

  it('its box has room for the brush in both directions', () => {
    const box = spotBox(spot('a', 0.5), 4 / 3);
    expect(box.w).toBeCloseTo(0.032, 9);
    expect(box.h).toBeCloseTo(0.032 * (4 / 3), 9);
    expect(spotBox(spot('a', 0), 4 / 3).x).toBe(0);
  });

  it('the reduced result covers only the strokes that came or went', () => {
    const before = { patches: [{ path: 'full.png', region: { x: 0, y: 0, w: 0.1, h: 0.1 } }], spots: [spot('a', 0.2), spot('b', 0.4)] };
    const list = meanwhile(before, [spot('a', 0.2), spot('c', 0.8)], 'after.jpg', 1.5);
    expect(list.map((p) => p.path)).toEqual(['full.png', 'after.jpg', 'after.jpg']);
    expect(list[1]!.region.x).toBeCloseTo(0.784, 3);
    expect(list[2]!.region.x).toBeCloseTo(0.384, 3);
    expect(list[1]!.source).toEqual(list[1]!.region);
  });
});

describe('a scene of a film changed to another format', () => {
  it('asks for the pixels around its subject, at the moment shown', () => {
    const clip: PlanClip = { id: 'a', kind: 'photo', asset: '/a.jpg', assetWidth: 1280, assetHeight: 720, startFrame: 0, frames: 100, fit: 'cover', kenBurns: null, reframe: { keys: [[0, 0.8, 0.5], [4, 0.3, 0.5]] } };
    const plan = { width: 1080, height: 1920, fps: { num: 25, den: 1 }, look: null, clips: [clip] } as unknown as RenderPlan;
    const middle = (frame: number, of: PlanClip): number => photoPointAt(placementOf({ plan, frame, hold: false }, of, null, { width: 16000, height: 9000 }, plan), 0.5, 0.5)![0];
    expect(middle(0, clip)).toBeCloseTo(0.8, 6);
    expect(middle(50, clip)).toBeCloseTo(0.55, 6);
    expect(middle(50, { ...clip, reframe: null })).toBeCloseTo(0.5, 6);
  });
});

describe('where the processor draws, the sharp part is always of one kind of texture', () => {
  const power = (n: number): boolean => Number.isInteger(Math.log2(n));
  it('no side of it is a power of two, and it covers what was asked for', () => {
    for (const level of [0, 1, 2]) {
      const { w, h } = levelSize(info, level);
      const [cols, rows] = [Math.ceil(w / info.tile), Math.ceil(h / info.tile)];
      for (let c0 = 0; c0 < cols; c0++) {
        for (let c1 = c0 + 1; c1 <= Math.min(cols, c0 + 9); c1++) {
          const block = { level, c0, r0: c0 % rows, c1, r1: Math.min(rows, (c0 % rows) + c1 - c0) };
          const made = unevenBlock(block, info);
          const part = blockPart(made, info);
          expect(power(part.width) || power(part.height)).toBe(false);
          expect(joinBlocks(made, block)).toEqual(made);
          expect(made.c0 >= 0 && made.r0 >= 0 && made.c1 <= cols && made.r1 <= rows).toBe(true);
        }
      }
    }
  });
});
