// Background blur («Desenfoque de fondo»), the portrait-mode effect: what is behind the subject is blurred like a lens would, the subject stays sharp.
//
// The selection is the baked ISNet raster (`MaskRasterData`, see develop.ts) kept in the look. From it this file bakes two planes that the layer shader
// reads as one RG8 texture: R = how much of the pixel is subject (the raster with its edge softened), G = how far the pixel is from the subject, as a
// fraction of the picture's long side (scaled to 0..1 over MAX_DISTANCE). The shader then gathers a disc of taps whose radius grows with that distance
// (a shallow-depth-of-field falloff: sharp at the edge of the subject, soft far behind it), ignores the taps that fall on the subject (so no halo of the
// subject's colour leaks into the background and hair keeps its edge) and gives the bright taps more weight (bokeh highlights).

import { decodeMaskRaster, type MaskRasterData } from './develop.js';

/** Settings of the effect. */
export interface BackgroundBlur {
  enabled?: boolean | null;
  /** 0..1, how strong the blur gets far behind the subject (default 0.5). */
  amount?: number | null;
  /** 0..1, how soft the border between the subject and the blurred background is (default 0.4). */
  softness?: number | null;
  /** 0..1, how much the bright spots of the background bloom into discs (default 0). */
  bloom?: number | null;
  /** The baked subject selection (long side 768), the same one «Sujeto» uses. */
  raster?: MaskRasterData | null;
}

export interface ResolvedBackdrop {
  on: boolean;
  amount: number;
  softness: number;
  bloom: number;
  raster: MaskRasterData | null;
  /** Largest blur radius, as a fraction of the picture's height. */
  radius: number;
}

export const DEFAULT_AMOUNT = 0.5;
export const DEFAULT_SOFTNESS = 0.4;
/** Blur radius at amount 1 far behind the subject, as a fraction of the picture's height. */
export const MAX_RADIUS = 0.06;
/** Distance (fraction of the long side) at which the blur has reached its full radius. */
export const MAX_DISTANCE = 0.2;
/** Share of the radius a pixel right at the subject's edge gets. */
export const EDGE_SHARE = 0.3;

const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));
const num = (v: number | null | undefined, fallback: number): number => (typeof v === 'number' && Number.isFinite(v) ? v : fallback);

export const NO_BACKDROP: ResolvedBackdrop = { on: false, amount: 0, softness: 0, bloom: 0, raster: null, radius: 0 };

export function hasRaster(r: MaskRasterData | null | undefined): r is MaskRasterData {
  return !!r && r.width > 0 && r.height > 0 && r.data.length > 0;
}

export function resolveBackdrop(b: BackgroundBlur | null | undefined): ResolvedBackdrop {
  if (!b || b.enabled !== true || !hasRaster(b.raster)) {
    return NO_BACKDROP;
  }
  const amount = clamp(num(b.amount, DEFAULT_AMOUNT), 0, 1);
  if (amount <= 0) {
    return NO_BACKDROP;
  }
  return { on: true, amount, softness: clamp(num(b.softness, DEFAULT_SOFTNESS), 0, 1), bloom: clamp(num(b.bloom, 0), 0, 1), raster: b.raster, radius: amount * MAX_RADIUS };
}

/** Separable Gaussian blur of a plane (edges repeat). */
function gaussian(plane: Float32Array, w: number, h: number, sigma: number): Float32Array {
  if (sigma < 0.3) {
    return plane;
  }
  const radius = Math.max(1, Math.ceil(sigma * 2.5));
  const kernel = new Float32Array(radius * 2 + 1);
  let sum = 0;
  for (let i = -radius; i <= radius; i++) {
    const v = Math.exp(-(i * i) / (2 * sigma * sigma));
    kernel[i + radius] = v;
    sum += v;
  }
  for (let i = 0; i < kernel.length; i++) {
    kernel[i] = (kernel[i] as number) / sum;
  }
  const tmp = new Float32Array(plane.length);
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      let acc = 0;
      for (let k = -radius; k <= radius; k++) {
        acc += (plane[y * w + clamp(x + k, 0, w - 1)] as number) * (kernel[k + radius] as number);
      }
      tmp[y * w + x] = acc;
    }
  }
  const out = new Float32Array(plane.length);
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      let acc = 0;
      for (let k = -radius; k <= radius; k++) {
        acc += (tmp[clamp(y + k, 0, h - 1) * w + x] as number) * (kernel[k + radius] as number);
      }
      out[y * w + x] = acc;
    }
  }
  return out;
}

/** Distance in pixels from every pixel to the nearest pixel of the subject (coverage >= 0.5), two-pass chamfer (3-4 weights). */
export function distanceToSubject(plane: Float32Array, w: number, h: number): Float32Array {
  const INF = 1e9;
  const d = new Float32Array(w * h);
  for (let i = 0; i < d.length; i++) {
    d[i] = (plane[i] as number) >= 0.5 ? 0 : INF;
  }
  const A = 1;
  const B = Math.SQRT2;
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      const i = y * w + x;
      let v = d[i] as number;
      if (x > 0) {
        v = Math.min(v, (d[i - 1] as number) + A);
      }
      if (y > 0) {
        v = Math.min(v, (d[i - w] as number) + A);
        if (x > 0) {
          v = Math.min(v, (d[i - w - 1] as number) + B);
        }
        if (x < w - 1) {
          v = Math.min(v, (d[i - w + 1] as number) + B);
        }
      }
      d[i] = v;
    }
  }
  for (let y = h - 1; y >= 0; y--) {
    for (let x = w - 1; x >= 0; x--) {
      const i = y * w + x;
      let v = d[i] as number;
      if (x < w - 1) {
        v = Math.min(v, (d[i + 1] as number) + A);
      }
      if (y < h - 1) {
        v = Math.min(v, (d[i + w] as number) + A);
        if (x < w - 1) {
          v = Math.min(v, (d[i + w + 1] as number) + B);
        }
        if (x > 0) {
          v = Math.min(v, (d[i + w - 1] as number) + B);
        }
      }
      d[i] = v;
    }
  }
  return d;
}

/** Sigma, in pixels of a plane whose long side is `long`, of the softening of the subject's edge. */
export function edgeSigma(softness: number, long: number): number {
  return (0.3 + softness * 3.2) * (long / 768);
}

/** Radius, in pixels of a plane whose long side is `long`, that the subject is grown by for the taps: the fringe of hair or fur the selection missed must not bleed into the blur. */
export function growRadius(softness: number, long: number): number {
  return (2.5 + softness * 3) * (long / 768);
}

/** Maximum filter over a disc of `radius` pixels (separable square, then a soft edge from the Gaussian that follows). */
export function dilate(plane: Float32Array, w: number, h: number, radius: number): Float32Array {
  if (radius < 1) {
    return plane;
  }
  const tmp = new Float32Array(plane.length);
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      let m = 0;
      for (let k = -radius; k <= radius; k++) {
        m = Math.max(m, plane[y * w + clamp(x + k, 0, w - 1)] as number);
      }
      tmp[y * w + x] = m;
    }
  }
  const out = new Float32Array(plane.length);
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      let m = 0;
      for (let k = -radius; k <= radius; k++) {
        m = Math.max(m, tmp[clamp(y + k, 0, h - 1) * w + x] as number);
      }
      out[y * w + x] = m;
    }
  }
  return gaussian(out, w, h, radius * 0.4);
}

export interface BackdropMap {
  width: number;
  height: number;
  /** Interleaved RGB, 3 bytes per pixel: coverage (0 = background, 255 = subject), distance (0..255 over MAX_DISTANCE of the long side), coverage grown by a few pixels (what no tap may read). */
  data: Uint8Array;
}

/** Bakes the texture the shader reads. Null when the raster is not valid. */
export function backdropMap(raster: MaskRasterData, softness: number): BackdropMap | null {
  const plane = decodeMaskRaster(raster);
  if (!plane) {
    return null;
  }
  const { width: w, height: h } = raster;
  const long = Math.max(w, h);
  const cover = new Float32Array(plane.length);
  for (let i = 0; i < plane.length; i++) {
    cover[i] = (plane[i] as number) / 255;
  }
  const soft = gaussian(cover, w, h, edgeSigma(softness, long));
  const dist = distanceToSubject(cover, w, h);
  const grown = dilate(soft, w, h, Math.round(growRadius(softness, long)));
  const data = new Uint8Array(w * h * 3);
  for (let i = 0; i < plane.length; i++) {
    data[i * 3] = Math.round(clamp(soft[i] as number, 0, 1) * 255);
    data[i * 3 + 1] = Math.round(clamp((dist[i] as number) / long / MAX_DISTANCE, 0, 1) * 255);
    data[i * 3 + 2] = Math.round(clamp(grown[i] as number, 0, 1) * 255);
  }
  return { width: w, height: h, data };
}

/** Number of taps of the disc. */
export const TAPS = 40;

/** Share of the full radius a pixel at `distance` (0..1 of MAX_DISTANCE) gets: the falloff of the blur away from the subject. CPU twin of the shader's. */
export function radiusShare(distance: number): number {
  const t = clamp(distance / 0.35, 0, 1);
  return EDGE_SHARE + (1 - EDGE_SHARE) * t * t * (3 - 2 * t);
}

/** GLSL of the effect, spliced into the layer shader after `uSrc`, `uTexSize` and `gLod` exist. `backdropBlur(colour, suv, tc)` returns the colour with the background blurred. */
export const BACKDROP_GLSL = `
uniform sampler2D uBgTex;
uniform int uBgOn;
uniform vec3 uBg;
float bgShare(float dn) {
  float t = clamp(dn / 0.35, 0.0, 1.0);
  return ${EDGE_SHARE.toFixed(2)} + ${(1 - EDGE_SHARE).toFixed(2)} * t * t * (3.0 - 2.0 * t);
}
// How much of the pixel is blurred background (0 on the subject, 1 well behind it). Sharpen and denoise are held back by it, as they are inside hidden faces, so they do not bring the sharp background back.
float backdropAmount(vec2 suv) {
  vec3 mk = texture(uBgTex, suv).rgb;
  if (mk.r >= 0.999) {
    return 0.0;
  }
  float rpx = uBg.x * bgShare(mk.g) * uTexSize.y;
  return (1.0 - mk.r) * smoothstep(0.35, 2.0, rpx);
}
vec3 backdropBlur(vec3 c0, vec2 suv, vec2 tc) {
  vec3 mk = texture(uBgTex, suv).rgb;
  if (mk.r >= 0.999) {
    return c0;
  }
  float radius = uBg.x * bgShare(mk.g);
  float texAspect = uTexSize.x / uTexSize.y;
  float rpx = radius * uTexSize.y;
  if (rpx < 0.35) {
    return c0;
  }
  float lod = max(gLod, log2(max(rpx * 1.77 / sqrt(${TAPS}.0), 1.0)) - 0.15);
  vec3 acc = vec3(0.0);
  float wsum = 0.0;
  // The spiral is turned by a different angle at every pixel (interleaved gradient noise): what is left of its structure is fine grain, not streaks.
  float turn = 6.2831853 * fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
  for (int i = 0; i < ${TAPS}; i++) {
    float fi = float(i) + 0.5;
    float rr = sqrt(fi / ${TAPS}.0);
    float a = fi * 2.399963 + turn;
    vec2 sp = suv + vec2(cos(a) / texAspect, sin(a)) * rr * radius;
    float behind = 1.0 - smoothstep(0.0, 0.3, textureLod(uBgTex, sp, 0.0).b);
    vec3 s = textureLod(uSrc, vec2(sp.x, 1.0 - sp.y), lod).rgb;
    float w = behind * (1.0 + uBg.y * 8.0 * smoothstep(0.78, 1.0, max(s.r, max(s.g, s.b))));
    acc += s * w;
    wsum += w;
  }
  vec3 bg = wsum > 0.0001 ? acc / wsum : c0;
  // Hardly any background around: keep the pixel itself.
  bg = mix(c0, bg, smoothstep(0.0, ${(TAPS * 0.12).toFixed(2)}, wsum));
  if (uBg.y > 0.0) {
    bg = mix(bg, 1.0 - (1.0 - bg) * (1.0 - bg * 0.35), uBg.y * 0.5);
  }
  return mix(bg, c0, mk.r);
}
`;
