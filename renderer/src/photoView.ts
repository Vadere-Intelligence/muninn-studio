// Drawing only a part of the frame of one photo, for the big editor zoomed in: the frame is imagined as big as the photo needs (a 200-megapixel photo
// at 100 % would be a frame of 16320 pixels or more) and only the part on screen is drawn. Everything placed on the frame (vignette, frames, light
// leaks, the divider, grain) is computed for the whole of it, so a part is cut out of the same picture.
//
// `seenPhoto` is the other half: which part of the photo that piece of the frame shows, to ask for its pixels. It follows the coordinates of the layer
// shader (frame, camera, cover or contain, crop, straighten, perspective, quarter turns) step by step.

import { FX_LIST } from './effects.js';
import { reframeCenterAt, type PlanReframe } from './faceBlur.js';
import { geometryFit, geometryIsNeutral, warpToSource, MIN_DENOMINATOR } from './geometry.js';
import { effectiveAspect, isNeutral, type ResolvedLook } from './look.js';
import type { Rect } from './plan.js';

/** The part of the frame to draw (0..1 of it, from the top-left corner), the size the whole frame is imagined at and the size of the picture to make. */
export interface PhotoView extends Rect {
  frameWidth: number;
  frameHeight: number;
  width: number;
  height: number;
}

/** The sharp part of a photo made by the live preview: the size of the whole photo and, once it has come, the texture of the part. */
export interface LiveDetail {
  photoWidth: number;
  photoHeight: number;
  part?: { tex: WebGLTexture; width: number; height: number; region: Rect } | null;
}

/** Same as VERTEX_SHADER, but the screen shows only `uView` (x, y, w, h from the bottom-left corner) of what is being painted. */
export const VIEW_VERTEX_SHADER = `#version 300 es
uniform vec4 uView;
out vec2 _uv;
void main() {
  vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
  _uv = uView.xy + p * uView.zw;
  gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
}
`;

export interface PhotoPlacement {
  look: ResolvedLook;
  /** Size of the whole upright photo, in pixels. */
  photoWidth: number;
  photoHeight: number;
  /** Size of the frame (or of the half of a diptych) it is drawn in, in pixels. */
  frameWidth: number;
  frameHeight: number;
  fit: string;
  /** The camera at this moment (0..1 of the layout). */
  window: Rect;
  /** The subject a reframed scene follows, and the second of the scene it is looked at: the photo that covers the frame is cut around it, not in the middle. */
  reframe?: PlanReframe | null;
  seconds?: number;
}

/** Where a point of the frame (0..1, from the top-left corner) is read in the upright photo (0..1, top-left); null where the frame shows no photo. */
export function photoPointAt(at: PhotoPlacement, x: number, y: number): [number, number] | null {
  const { look, photoWidth: pw, photoHeight: ph } = at;
  let px = x;
  let py = y;
  let outAspect = at.frameWidth / at.frameHeight;
  if (look.frame.index >= 2) {
    const [x0, y0, x1, y1] = look.frame.rect;
    px = (x - x0) / (x1 - x0);
    py = (y - y0) / (y1 - y0);
    outAspect *= (x1 - x0) / (y1 - y0);
  }
  const srcAspect = isNeutral(look) ? pw / ph : effectiveAspect(pw, ph, look);
  const qx = at.window.x + px * at.window.w;
  const qy = at.window.y + py * at.window.h;
  let ex: number;
  let ey: number;
  if (at.fit === 'contain-blur') {
    const fx = srcAspect > outAspect ? 1 : srcAspect / outAspect;
    const fy = srcAspect > outAspect ? outAspect / srcAspect : 1;
    ex = (qx - (1 - fx) / 2) / fx;
    ey = (qy - (1 - fy) / 2) / fy;
  } else {
    const [cx, cy] = reframeCenterAt(at.reframe, at.seconds ?? 0, srcAspect, outAspect);
    ex = srcAspect > outAspect ? cx + ((qx - 0.5) * outAspect) / srcAspect : qx;
    ey = srcAspect > outAspect ? qy : cy + ((qy - 0.5) * srcAspect) / outAspect;
  }
  if (ex < -1e-6 || ey < -1e-6 || ex > 1 + 1e-6 || ey > 1 + 1e-6) {
    return null;
  }
  const odd = look.rotateSteps % 2 === 1;
  const rw = odd ? ph : pw;
  const rh = odd ? pw : ph;
  const a = (look.straighten * Math.PI) / 180;
  const fit = geometryFit(look.straighten, look.geometry, rw, rh);
  const Px = (look.crop.x + ex * look.crop.w - 0.5) * rw;
  const Py = (look.crop.y + ey * look.crop.h - 0.5) * rh;
  let nx = (Math.cos(a) * Px + Math.sin(a) * Py) / fit.zoom / rw;
  let ny = (-Math.sin(a) * Px + Math.cos(a) * Py) / fit.zoom / rh;
  if (!geometryIsNeutral(look.geometry)) {
    const g = look.geometry;
    nx += fit.tx;
    ny += fit.ty;
    if (1 + g.kv * ny + g.kh * nx < MIN_DENOMINATOR) {
      return null;
    }
    [nx, ny] = warpToSource(nx, ny, g, rw / rh) ?? [nx, ny];
  }
  const r: [number, number] = [nx + 0.5, ny + 0.5];
  switch (look.rotateSteps) {
    case 1:
      return [r[1], 1 - r[0]];
    case 2:
      return [1 - r[0], 1 - r[1]];
    case 3:
      return [1 - r[1], r[0]];
    default:
      return r;
  }
}

/** Effects that read the photo far from where they paint (mirrors, kaleidoscopes, swirls): no part of the photo is enough for them. */
export function readsEverywhere(look: ResolvedLook): boolean {
  return look.fxAmount > 0 && (look.fxCustom !== null || FX_LIST.some((f) => f.index === look.fx && f.warp === true));
}

const GRID = 16;

/**
 * The part of the photo that a part of the frame shows (0..1 of the upright photo; null when it shows none) and how many pixels of the photo fall on
 * each pixel of the frame where it is most enlarged.
 */
export function seenPhoto(at: PhotoPlacement, part: Rect): { region: Rect; density: number } | null {
  let x0 = 1;
  let y0 = 1;
  let x1 = 0;
  let y1 = 0;
  let density = Infinity;
  // the edge of a contained photo falls between two points of the grid: one cell more on every side covers it
  let mx = 1e-4;
  let my = 1e-4;
  const step = 1e-3;
  for (let j = 0; j <= GRID; j++) {
    for (let i = 0; i <= GRID; i++) {
      const x = part.x + (part.w * i) / GRID;
      const y = part.y + (part.h * j) / GRID;
      const p = photoPointAt(at, x, y);
      if (!p) {
        continue;
      }
      x0 = Math.min(x0, p[0]);
      y0 = Math.min(y0, p[1]);
      x1 = Math.max(x1, p[0]);
      y1 = Math.max(y1, p[1]);
      let cellX = 0;
      let cellY = 0;
      for (const [dx, dy, size, cells] of [
        [x > 0.5 ? -step : step, 0, at.frameWidth, part.w / GRID / step],
        [0, y > 0.5 ? -step : step, at.frameHeight, part.h / GRID / step],
      ] as const) {
        const q = photoPointAt(at, x + dx, y + dy);
        if (q) {
          density = Math.min(density, Math.hypot((q[0] - p[0]) * at.photoWidth, (q[1] - p[1]) * at.photoHeight) / (step * size));
          cellX += Math.abs(q[0] - p[0]) * cells;
          cellY += Math.abs(q[1] - p[1]) * cells;
        }
      }
      mx = Math.max(mx, cellX);
      my = Math.max(my, cellY);
    }
  }
  if (x1 < x0 || !Number.isFinite(density)) {
    return null;
  }
  const clamp = (v: number): number => Math.min(1, Math.max(0, v));
  const region = { x: clamp(x0 - mx), y: clamp(y0 - my), w: 0, h: 0 };
  region.w = clamp(x1 + mx) - region.x;
  region.h = clamp(y1 + my) - region.y;
  return { region: region.w > 0 && region.h > 0 ? region : { x: 0, y: 0, w: 1, h: 1 }, density };
}

/** The width the frame must have so that the middle of the photo shows one pixel of the photo per pixel: the real «100 %». */
export function naturalFrameWidth(at: PhotoPlacement): number {
  const step = 1e-3;
  const a = photoPointAt(at, 0.5 - step, 0.5);
  const b = photoPointAt(at, 0.5 + step, 0.5);
  if (!a || !b) {
    return at.frameWidth;
  }
  return Math.hypot((b[0] - a[0]) * at.photoWidth, (b[1] - a[1]) * at.photoHeight) / (2 * step);
}
