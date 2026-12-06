// Perspective correction and lens distortion («Perspectiva»): the geometry that sits in front of the straighten angle and the crop.
// Same maths as src/Muninn.Core/Looks/PerspectiveMath.cs: keep them identical (the parity test feeds both the same cases).
//
// Coordinates: the picture after the quarter turns, centred and normalised, x and y in -0.5..0.5 (y down), `aspect` = width / height.
//
//   output -> source:   D = 1 + kv * y + kh * x            (a homography: straight lines stay straight)
//                       (sx, sy) = (x, y) / D
//                       rho2 = ((sx * aspect)^2 + sy^2) / ((aspect^2 + 1) / 4)     (0 in the middle, 1 in the corners)
//                       (sx, sy) *= 1 + kd * rho2          (radial lens distortion)
//
// The slider `vertical` (-1..1) is -kv / KV_SCALE, `horizontal` is -kh / KH_SCALE and `distortion` is kd / KD_SCALE. Positive `vertical`
// widens the top of the picture (the usual fix for a building shot from below), positive `horizontal` widens the left side, positive
// `distortion` pushes the corners in (barrel look), negative pulls them out (pincushion look).

import type { PerspectiveFix } from './look.js';

export const KV_SCALE = 0.7;
export const KH_SCALE = 0.7;
export const KD_SCALE = 0.3;

/** The three coefficients the shader and the maths use. All zero = no correction (the old pixels, exactly). */
export interface Geometry {
  kv: number;
  kh: number;
  kd: number;
}

export const NO_GEOMETRY: Geometry = { kv: 0, kh: 0, kd: 0 };

const num = (v: number | null | undefined): number => (typeof v === 'number' && Number.isFinite(v) ? v : 0);
const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

export function resolveGeometry(p: PerspectiveFix | null | undefined): Geometry {
  if (!p) {
    return NO_GEOMETRY;
  }
  // Stretching the top (vertical > 0) means reading a narrower strip of the source there: a denominator above 1, so kv is negative.
  return { kv: -clamp(num(p.vertical), -1, 1) * KV_SCALE, kh: -clamp(num(p.horizontal), -1, 1) * KH_SCALE, kd: clamp(num(p.distortion), -1, 1) * KD_SCALE };
}

export function geometryIsNeutral(g: Geometry): boolean {
  return g.kv === 0 && g.kh === 0 && g.kd === 0;
}

/** Smallest denominator the homography keeps: below it the point is treated as outside the picture. */
export const MIN_DENOMINATOR = 0.05;

/** Where an output point `(x, y)` (normalised, centred) is read from in the source picture; null when it falls on the far side of the vanishing line. */
export function warpToSource(x: number, y: number, g: Geometry, aspect: number): [number, number] | null {
  const d = 1 + g.kv * y + g.kh * x;
  if (d < MIN_DENOMINATOR) {
    return null;
  }
  let sx = x / d;
  let sy = y / d;
  if (g.kd !== 0) {
    const rho2 = ((sx * aspect) ** 2 + sy * sy) / ((aspect * aspect + 1) / 4);
    const f = 1 + g.kd * rho2;
    sx *= f;
    sy *= f;
  }
  return [sx, sy];
}

/** The homography's inverse (without the lens term): where a source point ends up in the corrected picture. */
export function warpToOutput(sx: number, sy: number, g: Geometry): [number, number] | null {
  const d = 1 - g.kv * sy - g.kh * sx;
  if (d < MIN_DENOMINATOR) {
    return null;
  }
  return [sx / d, sy / d];
}

/** Zoom for the plain straighten angle (the closed form the renderer always used). */
export function straightenZoomOnly(angleDeg: number, w: number, h: number): number {
  const a = Math.abs((angleDeg * Math.PI) / 180);
  const long = Math.max(w / h, h / w);
  return Math.cos(a) + Math.sin(a) * long;
}

const EDGE_SAMPLES = 48;
const MAX_ZOOM = 4;
const BISECTION_STEPS = 22;

/** How the corrected picture sits in the frame: the zoom and the shift of the window (fractions of the picture, along the rotated axes). */
export interface GeometryFit {
  zoom: number;
  tx: number;
  ty: number;
}

/** Smallest zoom that fills the frame for a window shifted by `(tx, ty)`, or MAX_ZOOM when none does. */
function zoomForShift(angleDeg: number, g: Geometry, w: number, h: number, tx: number, ty: number, border: [number, number][]): number {
  const aspect = w / h;
  const a = (angleDeg * Math.PI) / 180;
  const c = Math.cos(a);
  const s = Math.sin(a);
  const fits = (z: number): boolean => {
    for (const [ox, oy] of border) {
      // Same order as the shader: undo the straighten (in pixel units), shrink by the zoom, shift, then the homography and the lens.
      const px = (ox * w) / z;
      const py = (oy * h) / z;
      const rx = (c * px + s * py) / w + tx;
      const ry = (-s * px + c * py) / h + ty;
      const src = warpToSource(rx, ry, g, aspect);
      if (!src || Math.abs(src[0]) > 0.5 + 1e-6 || Math.abs(src[1]) > 0.5 + 1e-6) {
        return false;
      }
    }
    return true;
  };
  if (fits(1)) {
    return 1;
  }
  if (!fits(MAX_ZOOM)) {
    return MAX_ZOOM;
  }
  let lo = 1;
  let hi = MAX_ZOOM;
  for (let i = 0; i < BISECTION_STEPS; i++) {
    const mid = (lo + hi) / 2;
    if (fits(mid)) {
      hi = mid;
    } else {
      lo = mid;
    }
  }
  return hi;
}

const fitCache = new Map<string, GeometryFit>();

/**
 * How to place the corrected picture so that every pixel of the output frame lies inside the source once the straighten angle, the perspective and the lens
 * correction are applied (w, h = size of the picture after the quarter turns): the smallest zoom, and the shift of the window that lets it be smallest (a
 * keystone leaves a trapezoid of valid picture, and a frame that sits where it is widest needs less zoom). With no perspective and no distortion it is exactly the
 * old straighten zoom and no shift. The search is deterministic and mirrored in `PerspectiveMath.Fit`.
 */
export function geometryFit(angleDeg: number, g: Geometry, w: number, h: number): GeometryFit {
  if (geometryIsNeutral(g)) {
    return { zoom: straightenZoomOnly(angleDeg, w, h), tx: 0, ty: 0 };
  }
  const key = `${angleDeg}|${g.kv}|${g.kh}|${g.kd}|${w}|${h}`;
  const cached = fitCache.get(key);
  if (cached) {
    return cached;
  }
  const border: [number, number][] = [];
  for (let i = 0; i <= EDGE_SAMPLES; i++) {
    const t = i / EDGE_SAMPLES - 0.5;
    border.push([t, -0.5], [t, 0.5], [-0.5, t], [0.5, t]);
  }
  let best: GeometryFit = { zoom: zoomForShift(angleDeg, g, w, h, 0, 0, border), tx: 0, ty: 0 };
  // Three rounds of a small grid around the best window so far, each finer than the last.
  for (const [step, half] of [[0.1, 3], [0.025, 2], [0.006, 2]] as const) {
    const cx = best.tx;
    const cy = best.ty;
    for (let iy = -half; iy <= half; iy++) {
      for (let ix = -half; ix <= half; ix++) {
        const tx = cx + ix * step;
        const ty = cy + iy * step;
        if (Math.abs(tx) > 0.35 || Math.abs(ty) > 0.35 || (ix === 0 && iy === 0)) {
          continue;
        }
        const z = zoomForShift(angleDeg, g, w, h, tx, ty, border);
        if (z < best.zoom - 1e-6) {
          best = { zoom: z, tx, ty };
        }
      }
    }
  }
  if (fitCache.size > 64) {
    fitCache.clear();
  }
  fitCache.set(key, best);
  return best;
}

/** The zoom of `geometryFit`. */
export function geometryZoom(angleDeg: number, g: Geometry, w: number, h: number): number {
  return geometryFit(angleDeg, g, w, h).zoom;
}

/** GLSL of the warp, included by LOOK_GLSL. `r` is the 0..1 coordinate in the picture after the quarter turns (top-left origin). */
export const GEOMETRY_GLSL = `
uniform vec3 uPersp;
uniform vec2 uPShift;
vec2 lookWarp(vec2 r) {
  vec2 n = r - 0.5 + uPShift;
  float d = max(1.0 + uPersp.x * n.y + uPersp.y * n.x, ${MIN_DENOMINATOR.toFixed(2)});
  n /= d;
  if (uPersp.z != 0.0) {
    vec2 q = n * vec2(uRotDims.x / uRotDims.y, 1.0);
    float rho2 = dot(q, q) / ((uRotDims.x * uRotDims.x / (uRotDims.y * uRotDims.y) + 1.0) * 0.25);
    n *= 1.0 + uPersp.z * rho2;
  }
  return n + 0.5;
}
`;
