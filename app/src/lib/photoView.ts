// What the big editors draw of a photo that is zoomed in: the part on screen with a margin, at the size of the screen, and the tiles of the photo that
// are needed for it. All of it is plain arithmetic, so it can be tested without a browser.
import type { PhotoView } from 'muninn-renderer';
import type { Size, ZoomView } from './zoomPan';

/** What is drawn around the part on screen, as a share of it: moving the photo shows it at once while the next part is drawn. */
export const MARGIN = 0.25;
/** The most pixels drawn at once (a 4K screen with its margin is about this). */
export const MAX_VIEW_PIXELS = 14_000_000;
/** The most tiles of a sharp part (each one takes 1.4 MB on the graphics card). */
export const MAX_TILES = 70;

export interface Box {
  x: number;
  y: number;
  w: number;
  h: number;
}

export interface Zoomed {
  view: ZoomView;
  viewport: Size;
  fitted: Size;
  dpr: number;
}

/** The part of the picture on screen, 0..1 of it from the top-left corner; null when nothing is measured yet. */
export function visiblePart({ view, viewport, fitted }: Zoomed): Box | null {
  const w = fitted.w * view.scale;
  const h = fitted.h * view.scale;
  if (!(w > 0) || !(h > 0) || !(viewport.w > 0) || !(viewport.h > 0)) {
    return null;
  }
  const clamp = (v: number): number => Math.min(1, Math.max(0, v));
  const x0 = clamp((w / 2 - view.x - viewport.w / 2) / w);
  const y0 = clamp((h / 2 - view.y - viewport.h / 2) / h);
  const x1 = clamp((w / 2 - view.x + viewport.w / 2) / w);
  const y1 = clamp((h / 2 - view.y + viewport.h / 2) / h);
  return x1 > x0 && y1 > y0 ? { x: x0, y: y0, w: x1 - x0, h: y1 - y0 } : null;
}

/**
 * The part to draw for what is on screen, or null when the picture of the whole frame (`whole` pixels wide) is enough. `natural` is the width of the
 * frame at which the photo shows one pixel per pixel: past it nothing more is drawn, the picture is enlarged.
 */
export function wantedView(z: Zoomed, natural: number, whole: number, maxSide = 8192): PhotoView | null {
  const part = visiblePart(z);
  const frameWidth = Math.min(z.fitted.w * z.view.scale * z.dpr, natural > 0 ? natural : Infinity);
  if (!part || frameWidth <= whole * 1.01) {
    return null;
  }
  const frameHeight = (frameWidth * z.fitted.h) / z.fitted.w;
  const w = part.w * frameWidth;
  const h = part.h * frameHeight;
  let margin = MARGIN;
  while (margin > 0.02 && w * (1 + 2 * margin) * h * (1 + 2 * margin) > MAX_VIEW_PIXELS) {
    margin -= 0.02;
  }
  const along = (from: number, size: number, frame: number): [number, number] => {
    const a = Math.max(0, Math.floor((from - size * margin) * frame));
    const b = Math.min(Math.ceil(frame), Math.ceil((from + size * (1 + margin)) * frame), a + maxSide);
    return [a, Math.max(1, b - a)];
  };
  const [x, width] = along(part.x, part.w, frameWidth);
  const [y, height] = along(part.y, part.h, frameHeight);
  return { x: x / frameWidth, y: y / frameHeight, w: width / frameWidth, h: height / frameHeight, frameWidth, frameHeight, width, height };
}

/**
 * The same part moved by less than a pixel so that the pixels of the photo fall on its own (at 100 % a photo drawn half a pixel off is blurred).
 * `pointAt` gives the pixel of the photo under a point of the frame (0..1).
 */
export function alignToPhoto(view: PhotoView, pointAt: (x: number, y: number) => readonly [number, number] | null): PhotoView {
  const sx = 1 / view.frameWidth;
  const sy = 1 / view.frameHeight;
  // in the middle, where there is photo for sure; a whole number of pixels away from the corner
  const mx = view.x + Math.round(view.width / 2) * sx;
  const my = view.y + Math.round(view.height / 2) * sy;
  const p = pointAt(mx, my);
  const px = pointAt(mx + sx, my);
  const py = pointAt(mx, my + sy);
  if (!p || !px || !py) {
    return view;
  }
  const off = (q: readonly [number, number]): number => {
    const turned = Math.abs(q[0] - p[0]) <= 0.5;
    const step = turned ? q[1] - p[1] : q[0] - p[0];
    const across = turned ? q[0] - p[0] : q[1] - p[1];
    const from = turned ? p[1] : p[0];
    // only when a step of the frame is a step of the photo (not while it is reduced, straightened or corrected)
    return Math.abs(Math.abs(step) - 1) < 1e-3 && Math.abs(across) < 1e-3 ? (Math.round(from) - from) * Math.sign(step) : 0;
  };
  return { ...view, x: view.x + off(px) * sx, y: view.y + off(py) * sy };
}

/** Whether what is on screen is inside the part drawn. */
export function coversView(drawn: Box, z: Zoomed): boolean {
  const part = visiblePart(z);
  const e = 1e-6;
  return !part || (part.x >= drawn.x - e && part.y >= drawn.y - e && part.x + part.w <= drawn.x + drawn.w + e && part.y + part.h <= drawn.y + drawn.h + e);
}

/** How a photo is cut on the server (see `PhotoPyramid`). */
export interface PhotoInfo {
  width: number;
  height: number;
  tile: number;
  levels: number;
}

/** A block of tiles of a level: columns `c0` to `c1` and rows `r0` to `r1`, the last ones not included. */
export interface TileBlock {
  level: number;
  c0: number;
  r0: number;
  c1: number;
  r1: number;
}

export function levelSize(info: PhotoInfo, level: number): Size {
  let { width: w, height: h } = info;
  for (let i = 0; i < level; i++) {
    w = Math.ceil(w / 2);
    h = Math.ceil(h / 2);
  }
  return { w, h };
}

/**
 * The tiles of a region of the photo (0..1) where `density` pixels of the photo fall on each pixel drawn: the smallest level that still has a pixel for
 * every pixel, or the next one when that is more than `maxTiles`.
 */
export function tilesFor(region: Box, density: number, info: PhotoInfo, maxTiles = MAX_TILES): TileBlock {
  let level = Math.min(info.levels - 1, Math.max(0, Math.floor(Math.log2(Math.max(1, density)) + 1e-3)));
  for (;;) {
    const { w, h } = levelSize(info, level);
    const size = info.tile * 2 ** level;
    const cols = Math.ceil(w / info.tile);
    const rows = Math.ceil(h / info.tile);
    const c0 = Math.min(cols - 1, Math.max(0, Math.floor((region.x * info.width) / size)));
    const r0 = Math.min(rows - 1, Math.max(0, Math.floor((region.y * info.height) / size)));
    const c1 = Math.min(cols, Math.max(c0 + 1, Math.ceil(((region.x + region.w) * info.width) / size)));
    const r1 = Math.min(rows, Math.max(r0 + 1, Math.ceil(((region.y + region.h) * info.height) / size)));
    if ((c1 - c0) * (r1 - r0) <= maxTiles || level >= info.levels - 1) {
      return { level, c0, r0, c1, r1 };
    }
    level++;
  }
}

/**
 * The same tiles, and one or two more across or down where a side of them is a power of two. A driver that draws with the processor compiles the shader again for a
 * texture with such a side, which stops the window for seconds in the middle of a drag: the sharp part is always of the kind it was made ready for.
 */
export function unevenBlock(block: TileBlock, info: PhotoInfo): TileBlock {
  const { w, h } = levelSize(info, block.level);
  const grow = (from: number, to: number, size: number): [number, number] => {
    while (Number.isInteger(Math.log2(Math.min(size, to * info.tile) - from * info.tile)) && (from > 0 || to * info.tile < size)) {
      [from, to] = to * info.tile < size ? [from, to + 1] : [from - 1, to];
    }
    return [from, to];
  };
  const [c0, c1] = grow(block.c0, block.c1, w);
  const [r0, r1] = grow(block.r0, block.r1, h);
  return { level: block.level, c0, r0, c1, r1 };
}

/** The tiles of two blocks of a level and what is between them. */
export function joinBlocks(a: TileBlock, b: TileBlock): TileBlock {
  return { level: a.level, c0: Math.min(a.c0, b.c0), r0: Math.min(a.r0, b.r0), c1: Math.max(a.c1, b.c1), r1: Math.max(a.r1, b.r1) };
}

/** How much of its real size (1 = all of it) a photo is brought at when an effect needs the whole of it at once (mirrors, kaleidoscopes). */
export function wholeShare(width: number, height: number, maxTiles = MAX_TILES): number {
  const tile = 512;
  return 1 / 2 ** tilesFor({ x: 0, y: 0, w: 1, h: 1 }, 1, { width, height, tile, levels: 8 }, maxTiles).level;
}

/** A block in pixels of its level, and where it sits in the photo (0..1; the last pixel of a halved odd side may reach a little past 1). */
export function blockPart(block: TileBlock, info: PhotoInfo): { x: number; y: number; width: number; height: number; region: Box } {
  const { w, h } = levelSize(info, block.level);
  const x = block.c0 * info.tile;
  const y = block.r0 * info.tile;
  const width = Math.min(w, block.c1 * info.tile) - x;
  const height = Math.min(h, block.r1 * info.tile) - y;
  const k = 2 ** block.level;
  return { x, y, width, height, region: { x: (x * k) / info.width, y: (y * k) / info.height, w: (width * k) / info.width, h: (height * k) / info.height } };
}

export function containsBlock(outer: TileBlock, inner: TileBlock): boolean {
  return outer.level === inner.level && outer.c0 <= inner.c0 && outer.r0 <= inner.r0 && outer.c1 >= inner.c1 && outer.r1 >= inner.r1;
}

/** The tiles of a block that are not in `had`, from the middle outwards. */
export function missingTiles(block: TileBlock, had: TileBlock | null = null): [number, number][] {
  const list: [number, number][] = [];
  for (let r = block.r0; r < block.r1; r++) {
    for (let c = block.c0; c < block.c1; c++) {
      if (!had || !containsBlock(had, { level: block.level, c0: c, r0: r, c1: c + 1, r1: r + 1 })) {
        list.push([c, r]);
      }
    }
  }
  const mc = (block.c0 + block.c1 - 1) / 2;
  const mr = (block.r0 + block.r1 - 1) / 2;
  const far = ([c, r]: [number, number]): number => (c - mc) ** 2 + (r - mr) ** 2;
  return list.sort((a, b) => far(a) - far(b));
}
