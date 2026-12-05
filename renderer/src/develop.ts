// Manual photo editing ("Revelado"): tone curve, HSL colour mixer, colour grading, clarity / texture and local adjustments (masks).
// Plain data + pure helpers (this file) and one GLSL block (DEVELOP_GLSL) that LOOK_GLSL includes, so preview, thumbnails and export draw the
// same pixels. The CPU twins here (`curveTable`, `hslMix`, `gradeWheels`) are what the unit and pixel tests compare the GL output with.

export interface CurvePoint {
  x: number;
  y: number;
}

/** Tone curves: a master curve plus one per channel. Absent or identity channels do nothing. Points are sorted by x, 0..1. */
export interface ToneCurve {
  master?: CurvePoint[] | null;
  red?: CurvePoint[] | null;
  green?: CurvePoint[] | null;
  blue?: CurvePoint[] | null;
}

export type HslBandId = 'red' | 'orange' | 'yellow' | 'green' | 'aqua' | 'blue' | 'purple' | 'magenta';

/** One colour band of the mixer: hue, saturation and luminance shifts, each -1..1. */
export interface HslBand {
  h?: number | null;
  s?: number | null;
  l?: number | null;
}

export type HslMix = Partial<Record<HslBandId, HslBand | null>>;

/** One colour wheel: hue 0..360 degrees, saturation 0..1, luminance -1..1. */
export interface GradeWheel {
  hue?: number | null;
  sat?: number | null;
  lum?: number | null;
}

export interface ColorGrading {
  shadows?: GradeWheel | null;
  midtones?: GradeWheel | null;
  highlights?: GradeWheel | null;
  global?: GradeWheel | null;
  /** 0..1, how far the three zones overlap (default 0.5). */
  blending?: number | null;
  /** -1..1, moves the boundary between shadows and highlights (default 0). */
  balance?: number | null;
}

export type MaskKind = 'linear' | 'radial' | 'brush' | 'subject' | 'sky' | 'background';

/** The kinds that carry a baked selection (`raster`) instead of a shape: the AI selections. */
export const RASTER_KINDS: MaskKind[] = ['subject', 'sky', 'background'];

/**
 * The baked selection of an AI mask: a coverage map of the upright picture, `width` x `height`. `data` is base64 of run-length pairs `(level, count)`:
 * `level` 0..31 is the coverage in 5 bits (value = round(level * 255 / 31)), `count` 1..255 the length of the run, in row order. The same format
 * as `Muninn.Core.Model.MaskRaster`.
 */
export interface MaskRasterData {
  width: number;
  height: number;
  data: string;
}

/** What a local mask changes. Same meaning and scale as the global sliders of the same name. */
export interface LocalAdjust {
  exposure?: number | null;
  contrast?: number | null;
  highlights?: number | null;
  shadows?: number | null;
  warmth?: number | null;
  tint?: number | null;
  saturation?: number | null;
  /** Local contrast, -1..1. */
  clarity?: number | null;
  sharpen?: number | null;
  dehaze?: number | null;
}

export interface BrushStroke {
  /** True when the stroke rubs the mask out instead of painting it. */
  erase?: boolean | null;
  /** Brush diameter as a fraction of the picture height. */
  size: number;
  /** 0..1, how soft the edge is. */
  feather?: number | null;
  /** 0..1, how much each dab adds. */
  flow?: number | null;
  /** Centre points in the upright picture, 0..1, origin top-left. */
  points: CurvePoint[];
}

/**
 * A local adjustment. Coordinates are fractions of the upright picture (the same space as the red-eye spots), so a mask follows the picture
 * through crops, turns and camera moves and does not depend on the output size.
 */
export interface LocalMask {
  id: string;
  kind: MaskKind;
  /** False switches the mask off without deleting it. */
  enabled?: boolean | null;
  /** Applies outside the shape instead of inside. */
  invert?: boolean | null;
  /** Linear: the effect is full at (x0, y0) and gone at (x1, y1). */
  x0?: number | null;
  y0?: number | null;
  x1?: number | null;
  y1?: number | null;
  /** Radial: centre, half sizes as fractions of the picture width / height, turn in degrees. */
  cx?: number | null;
  cy?: number | null;
  rx?: number | null;
  ry?: number | null;
  angle?: number | null;
  /** Radial: 0..1, how soft the edge is. */
  feather?: number | null;
  strokes?: BrushStroke[] | null;
  /** AI selections (`subject`, `sky`, `background`): the baked coverage map. */
  raster?: MaskRasterData | null;
  adjust?: LocalAdjust | null;
}

export const MAX_MASKS = 8;
export const BAND_IDS: HslBandId[] = ['red', 'orange', 'yellow', 'green', 'aqua', 'blue', 'purple', 'magenta'];
export const BAND_LABELS: Record<HslBandId, string> = { red: 'Rojo', orange: 'Naranja', yellow: 'Amarillo', green: 'Verde', aqua: 'Aguamarina', blue: 'Azul', purple: 'Morado', magenta: 'Magenta' };
/** Hue (degrees) at the centre of each band. */
export const BAND_CENTERS = [0, 30, 60, 120, 180, 240, 275, 320];
/** Largest hue shift of a band at ±1, in degrees. */
export const HUE_SHIFT_DEG = 30;

const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));
const num = (v: number | null | undefined, fallback = 0): number => (typeof v === 'number' && Number.isFinite(v) ? v : fallback);
const smooth = (a: number, b: number, x: number): number => {
  const t = clamp((x - a) / (b - a), 0, 1);
  return t * t * (3 - 2 * t);
};

// ---- tone curve ----

export const IDENTITY_CURVE: CurvePoint[] = [
  { x: 0, y: 0 },
  { x: 1, y: 1 },
];

export const CURVE_PRESETS: { id: string; label: string; master: CurvePoint[] }[] = [
  { id: 'linear', label: 'Lineal', master: IDENTITY_CURVE },
  {
    id: 'soft',
    label: 'Contraste suave',
    master: [
      { x: 0, y: 0 },
      { x: 0.25, y: 0.21 },
      { x: 0.75, y: 0.79 },
      { x: 1, y: 1 },
    ],
  },
  {
    id: 'strong',
    label: 'Contraste fuerte',
    master: [
      { x: 0, y: 0 },
      { x: 0.25, y: 0.15 },
      { x: 0.5, y: 0.5 },
      { x: 0.75, y: 0.87 },
      { x: 1, y: 1 },
    ],
  },
  {
    id: 'matte',
    label: 'Película mate',
    master: [
      { x: 0, y: 0.07 },
      { x: 0.25, y: 0.27 },
      { x: 0.75, y: 0.77 },
      { x: 1, y: 0.94 },
    ],
  },
];

/** Cleans a list of points: finite, inside 0..1, sorted, one per x. Fewer than two points means "no curve". */
export function normalizePoints(points: CurvePoint[] | null | undefined): CurvePoint[] {
  const pts = (points ?? [])
    .filter((p) => Number.isFinite(p.x) && Number.isFinite(p.y))
    .map((p) => ({ x: clamp(p.x, 0, 1), y: clamp(p.y, 0, 1) }))
    .sort((a, b) => a.x - b.x);
  const out: CurvePoint[] = [];
  for (const p of pts) {
    const last = out[out.length - 1];
    if (last && p.x - last.x < 1e-4) {
      out[out.length - 1] = p;
    } else {
      out.push(p);
    }
  }
  return out.length >= 2 ? out : [];
}

export function isIdentityPoints(points: CurvePoint[] | null | undefined): boolean {
  const pts = normalizePoints(points);
  return pts.length === 0 || pts.every((p) => Math.abs(p.x - p.y) < 1e-4);
}

/**
 * Monotone cubic spline through the points (Fritsch-Carlson): it never overshoots, so a curve never makes a tone go backwards. Flat before
 * the first point and after the last one.
 */
export function curveEvaluator(points: CurvePoint[] | null | undefined): (x: number) => number {
  const p = normalizePoints(points);
  if (p.length === 0) {
    return (x) => clamp(x, 0, 1);
  }
  const n = p.length;
  const h: number[] = [];
  const d: number[] = [];
  for (let i = 0; i < n - 1; i++) {
    h.push((p[i + 1] as CurvePoint).x - (p[i] as CurvePoint).x);
    d.push(((p[i + 1] as CurvePoint).y - (p[i] as CurvePoint).y) / (h[i] as number));
  }
  const m: number[] = new Array<number>(n).fill(0);
  m[0] = d[0] as number;
  m[n - 1] = d[n - 2] as number;
  for (let i = 1; i < n - 1; i++) {
    const a = d[i - 1] as number;
    const b = d[i] as number;
    m[i] = a * b <= 0 ? 0 : (2 * a * b) / (a + b);
  }
  // Fritsch-Carlson limiter: slopes never exceed three times the secant.
  for (let i = 0; i < n - 1; i++) {
    const di = d[i] as number;
    if (di === 0) {
      m[i] = 0;
      m[i + 1] = 0;
      continue;
    }
    const a = (m[i] as number) / di;
    const b = (m[i + 1] as number) / di;
    const s = a * a + b * b;
    if (s > 9) {
      const t = 3 / Math.sqrt(s);
      m[i] = t * a * di;
      m[i + 1] = t * b * di;
    }
  }
  return (x: number): number => {
    const first = p[0] as CurvePoint;
    const last = p[n - 1] as CurvePoint;
    if (x <= first.x) {
      return first.y;
    }
    if (x >= last.x) {
      return last.y;
    }
    let i = 0;
    while (i < n - 2 && x > (p[i + 1] as CurvePoint).x) {
      i++;
    }
    const hi = h[i] as number;
    const t = (x - (p[i] as CurvePoint).x) / hi;
    const t2 = t * t;
    const t3 = t2 * t;
    const y = (2 * t3 - 3 * t2 + 1) * (p[i] as CurvePoint).y + (t3 - 2 * t2 + t) * hi * (m[i] as number) + (-2 * t3 + 3 * t2) * (p[i + 1] as CurvePoint).y + (t3 - t2) * hi * (m[i + 1] as number);
    return clamp(y, 0, 1);
  };
}

/** The curve as 256 samples. */
export function curveTable(points: CurvePoint[] | null | undefined): Float32Array {
  const f = curveEvaluator(points);
  const out = new Float32Array(256);
  for (let i = 0; i < 256; i++) {
    out[i] = f(i / 255);
  }
  return out;
}

export function isIdentityCurve(curve: ToneCurve | null | undefined): boolean {
  return !curve || (isIdentityPoints(curve.master) && isIdentityPoints(curve.red) && isIdentityPoints(curve.green) && isIdentityPoints(curve.blue));
}

/** 256x1 RGBA float texture data: red, green, blue each go through their own curve after the master (RGB master, then per channel). */
export function curveTexture(curve: ToneCurve | null | undefined): Float32Array {
  const master = curveEvaluator(curve?.master);
  const ch = [curveEvaluator(curve?.red), curveEvaluator(curve?.green), curveEvaluator(curve?.blue)];
  const out = new Float32Array(256 * 4);
  for (let i = 0; i < 256; i++) {
    const m = master(i / 255);
    for (let c = 0; c < 3; c++) {
      out[i * 4 + c] = (ch[c] as (x: number) => number)(m);
    }
    out[i * 4 + 3] = 1;
  }
  return out;
}

/** CPU twin of the shader's curve lookup (linear interpolation between the 256 texels). */
export function applyCurveTexture(tex: Float32Array, c: [number, number, number]): [number, number, number] {
  const at = (v: number, ch: number): number => {
    const x = clamp(v, 0, 1) * 255;
    const i = Math.min(254, Math.floor(x));
    const f = x - i;
    return (tex[i * 4 + ch] as number) * (1 - f) + (tex[(i + 1) * 4 + ch] as number) * f;
  };
  return [at(c[0], 0), at(c[1], 1), at(c[2], 2)];
}

// ---- HSL ----

/** The two bands a hue (degrees) falls between and how far it is from the first to the second (0..1, smoothed). The weights sum to 1 and are continuous. */
export function bandBlend(hueDeg: number): { a: number; b: number; t: number } {
  const hd = ((hueDeg % 360) + 360) % 360;
  let i = 7;
  for (let k = 0; k < 8; k++) {
    if (hd >= (BAND_CENTERS[k] as number)) {
      i = k;
    }
  }
  const j = (i + 1) % 8;
  const c0 = BAND_CENTERS[i] as number;
  const c1 = j === 0 ? 360 : (BAND_CENTERS[j] as number);
  const t = clamp((hd - c0) / (c1 - c0), 0, 1);
  return { a: i, b: j, t: t * t * (3 - 2 * t) };
}

/** Weight of each of the 8 bands at a hue. */
export function bandWeights(hueDeg: number): number[] {
  const { a, b, t } = bandBlend(hueDeg);
  const w = new Array<number>(8).fill(0);
  w[a] = 1 - t;
  w[b] = (w[b] as number) + t;
  return w;
}

type RGB = [number, number, number];

export function rgbToHsl(c: RGB): RGB {
  const mx = Math.max(c[0], c[1], c[2]);
  const mn = Math.min(c[0], c[1], c[2]);
  const l = (mx + mn) / 2;
  const d = mx - mn;
  if (d < 1e-6) {
    return [0, 0, l];
  }
  const s = d / (1 - Math.abs(2 * l - 1) + 1e-9);
  let h: number;
  if (mx === c[0]) {
    h = (c[1] - c[2]) / d + (c[1] < c[2] ? 6 : 0);
  } else if (mx === c[1]) {
    h = (c[2] - c[0]) / d + 2;
  } else {
    h = (c[0] - c[1]) / d + 4;
  }
  return [h / 6, clamp(s, 0, 1), l];
}

export function hslToRgb(h: number, s: number, l: number): RGB {
  const k = (n: number): number => (n + h * 12) % 12;
  const a = s * Math.min(l, 1 - l);
  const f = (n: number): number => l - a * Math.max(-1, Math.min(k(n) - 3, Math.min(9 - k(n), 1)));
  return [f(0), f(8), f(4)];
}

export interface ResolvedHsl {
  /** 8 bands x (h, s, l). */
  bands: Float32Array;
  on: boolean;
}

export function resolveHslValues(clip: HslMix | null | undefined, film: HslMix | null | undefined): ResolvedHsl {
  const bands = new Float32Array(24);
  let on = false;
  BAND_IDS.forEach((id, i) => {
    const a = clip?.[id];
    const b = film?.[id];
    (['h', 's', 'l'] as const).forEach((k, j) => {
      const v = clamp(num(a?.[k]) + num(b?.[k]), -1, 1);
      bands[i * 3 + j] = v;
      if (v !== 0) {
        on = true;
      }
    });
  });
  return { bands, on };
}

/** CPU twin of `devHsl` in the shader. */
export function hslMix(c: RGB, bands: Float32Array): RGB {
  const [h, s, l] = rgbToHsl(c);
  const { a, b, t } = bandBlend(h * 360);
  const mixv = (k: number): number => (bands[a * 3 + k] as number) * (1 - t) + (bands[b * 3 + k] as number) * t;
  const chroma = s * (1 - Math.abs(2 * l - 1));
  const cw = smooth(0.02, 0.15, chroma);
  const nh = (((h + ((mixv(0) * HUE_SHIFT_DEG) / 360) * cw) % 1) + 1) % 1;
  const ns = clamp(s * (1 + mixv(1) * cw), 0, 1);
  const dl = mixv(2) * cw;
  const nl = dl > 0 ? l + (1 - l) * dl * 0.5 : l * (1 + dl * 0.5);
  return hslToRgb(nh, ns, clamp(nl, 0, 1));
}

// ---- colour grading ----

export interface ResolvedGrading {
  on: boolean;
  /** shadows, midtones, highlights, global: tint colour (chroma only, already scaled by the saturation) and the luminance push. */
  tint: Float32Array;
  lum: Float32Array;
  /** Half width of the cross-over and the pivot between shadows and highlights. */
  blend: number;
  pivot: number;
}

const WHEELS = ['shadows', 'midtones', 'highlights', 'global'] as const;

function wheelTint(w: GradeWheel | null | undefined): RGB {
  const s = clamp(num(w?.sat), 0, 1);
  if (s === 0) {
    return [0, 0, 0];
  }
  const c = hslToRgb((((num(w?.hue) % 360) + 360) % 360) / 360, 1, 0.5);
  const l = 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
  return [(c[0] - l) * s * 0.5, (c[1] - l) * s * 0.5, (c[2] - l) * s * 0.5];
}

export function resolveGradingValues(g: ColorGrading | null | undefined): ResolvedGrading {
  const tint = new Float32Array(12);
  const lum = new Float32Array(4);
  let on = false;
  WHEELS.forEach((k, i) => {
    const w = g?.[k];
    const t = wheelTint(w);
    tint.set(t, i * 3);
    lum[i] = clamp(num(w?.lum), -1, 1);
    if (t[0] !== 0 || t[1] !== 0 || t[2] !== 0 || lum[i] !== 0) {
      on = true;
    }
  });
  return { on, tint, lum, blend: 0.1 + 0.4 * clamp(num(g?.blending, 0.5), 0, 1), pivot: 0.5 + 0.2 * clamp(num(g?.balance), -1, 1) };
}

/** Weights of shadows, midtones and highlights for a luminance. They sum to 1. */
export function zoneWeights(l: number, blend: number, pivot: number): [number, number, number] {
  const lo = smooth(pivot - blend, pivot, l);
  const hi = smooth(pivot, pivot + blend, l);
  return [1 - lo, lo - hi, hi];
}

/** CPU twin of `devGrade` in the shader. */
export function gradeWheels(c: RGB, g: ResolvedGrading): RGB {
  const l = clamp(0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2], 0, 1);
  const w = zoneWeights(l, g.blend, g.pivot);
  w.push(1);
  const out: RGB = [c[0], c[1], c[2]];
  for (let z = 0; z < 4; z++) {
    for (let k = 0; k < 3; k++) {
      out[k] = (out[k] as number) + ((g.tint[z * 3 + k] as number) + (g.lum[z] as number) * 0.25) * (w[z] as number);
    }
  }
  return [clamp(out[0], 0, 1), clamp(out[1], 0, 1), clamp(out[2], 0, 1)];
}

// ---- masks ----

export interface ResolvedMask {
  id: string;
  kind: 0 | 1 | 2;
  invert: boolean;
  /** exposure, contrast, highlights, shadows */
  a: [number, number, number, number];
  /** warmth, tint, saturation, dehaze */
  b: [number, number, number, number];
  /** clarity, sharpen */
  c: [number, number];
  /** linear: x0 y0 x1 y1 / radial: cx cy rx ry / brush: layer */
  g: [number, number, number, number];
  /** radial: angle (radians), feather */
  h: [number, number];
  strokes: BrushStroke[];
  /** AI selections: the baked coverage map (drawn like a brush layer). */
  raster: MaskRasterData | null;
}

/** Brush mask side in texels (long side). The mask is sampled bilinearly, so it stays smooth at any output size. */
export const BRUSH_MASK_SIZE = 1024;

/** A mask the shader keeps: switched on and, for a brush, with something painted. */
export function maskIsActive(m: LocalMask): boolean {
  if (m.enabled === false) {
    return false;
  }
  if (RASTER_KINDS.includes(m.kind)) {
    return !!m.raster && m.raster.width > 0 && m.raster.height > 0 && m.raster.data.length > 0;
  }
  return m.kind !== 'brush' || (m.strokes?.some((s) => s.points.length > 0) ?? false);
}

/** The coverage map of a baked selection (0..255, row order), or null when its data does not describe exactly `width` x `height` pixels. */
export function decodeMaskRaster(r: MaskRasterData): Uint8Array | null {
  if (!(r.width > 0 && r.height > 0) || r.width * r.height > 4_000_000) {
    return null;
  }
  let raw: string;
  try {
    raw = atob(r.data);
  } catch {
    return null;
  }
  const plane = new Uint8Array(r.width * r.height);
  let at = 0;
  for (let i = 0; i + 1 < raw.length; i += 2) {
    const value = Math.round((Math.min(31, raw.charCodeAt(i)) * 255) / 31);
    const count = raw.charCodeAt(i + 1);
    if (count === 0 || at + count > plane.length) {
      return null;
    }
    plane.fill(value, at, at + count);
    at += count;
  }
  return at === plane.length ? plane : null;
}

/** Packs a coverage map the way `MaskRaster.Encode` does (used by tests; the server bakes the real ones). */
export function encodeMaskRaster(plane: Uint8Array, width: number, height: number): MaskRasterData {
  let bytes = '';
  let i = 0;
  const level = (v: number): number => Math.round((v * 31) / 255);
  while (i < plane.length) {
    const l = level(plane[i] as number);
    let run = 1;
    while (i + run < plane.length && run < 255 && level(plane[i + run] as number) === l) {
      run++;
    }
    bytes += String.fromCharCode(l, run);
    i += run;
  }
  return { width, height, data: btoa(bytes) };
}

/** Bilinear resize of a coverage map. */
export function resizePlane(src: Uint8Array, w: number, h: number, nw: number, nh: number): Uint8Array {
  if (w === nw && h === nh) {
    return src;
  }
  const out = new Uint8Array(nw * nh);
  const sx = w / nw;
  const sy = h / nh;
  for (let y = 0; y < nh; y++) {
    const fy = clamp((y + 0.5) * sy - 0.5, 0, h - 1);
    const y0 = Math.floor(fy);
    const y1 = Math.min(h - 1, y0 + 1);
    const ty = fy - y0;
    for (let x = 0; x < nw; x++) {
      const fx = clamp((x + 0.5) * sx - 0.5, 0, w - 1);
      const x0 = Math.floor(fx);
      const x1 = Math.min(w - 1, x0 + 1);
      const tx = fx - x0;
      const top = (src[y0 * w + x0] as number) * (1 - tx) + (src[y0 * w + x1] as number) * tx;
      const bottom = (src[y1 * w + x0] as number) * (1 - tx) + (src[y1 * w + x1] as number) * tx;
      out[y * nw + x] = Math.round(top * (1 - ty) + bottom * ty);
    }
  }
  return out;
}

/** The layer a brush-like mask uploads: its strokes painted, or its baked selection scaled to the layer size. */
export function maskLayer(m: ResolvedMask, width: number, height: number): Uint8Array {
  if (m.raster) {
    const plane = decodeMaskRaster(m.raster);
    return plane ? resizePlane(plane, m.raster.width, m.raster.height, width, height) : new Uint8Array(width * height);
  }
  return rasterizeBrush(m.strokes, width, height);
}

/** True when the mask changes nothing (all its sliders at 0). */
export function maskIsNoop(m: ResolvedMask): boolean {
  return m.a.every((v) => v === 0) && m.b.every((v) => v === 0) && m.c.every((v) => v === 0);
}

export function resolveMasks(masks: LocalMask[] | null | undefined): ResolvedMask[] {
  const out: ResolvedMask[] = [];
  let brush = 0;
  for (const m of (masks ?? []).slice(0, MAX_MASKS)) {
    if (!maskIsActive(m)) {
      continue;
    }
    const a = m.adjust ?? {};
    const kind = m.kind === 'linear' ? 0 : m.kind === 'radial' ? 1 : 2;
    const raster = RASTER_KINDS.includes(m.kind) ? m.raster ?? null : null;
    const g: [number, number, number, number] = kind === 0 ? [num(m.x0, 0.5), num(m.y0, 0.3), num(m.x1, 0.5), num(m.y1, 0.7)] : kind === 1 ? [num(m.cx, 0.5), num(m.cy, 0.5), Math.max(0.01, num(m.rx, 0.3)), Math.max(0.01, num(m.ry, 0.3))] : [brush++, 0, 0, 0];
    out.push({
      id: m.id,
      kind,
      invert: (m.invert === true) !== (m.kind === 'background'),
      a: [clamp(num(a.exposure), -3, 3), clamp(num(a.contrast), -1, 1), clamp(num(a.highlights), -1, 1), clamp(num(a.shadows), -1, 1)],
      b: [clamp(num(a.warmth), -1, 1), clamp(num(a.tint), -1, 1), clamp(num(a.saturation), -1, 1), clamp(num(a.dehaze), -1, 1)],
      c: [clamp(num(a.clarity), -1, 1), clamp(num(a.sharpen), 0, 1)],
      g,
      h: [(num(m.angle) * Math.PI) / 180, clamp(num(m.feather, 0.5), 0, 1)],
      strokes: kind === 2 && !raster ? (m.strokes ?? []) : [],
      raster,
    });
  }
  return out;
}

/** Mask size for a picture of `aspect` (width / height): the long side is BRUSH_MASK_SIZE. */
export function brushMaskSize(aspect: number): { width: number; height: number } {
  const a = Number.isFinite(aspect) && aspect > 0 ? aspect : 1;
  return a >= 1 ? { width: BRUSH_MASK_SIZE, height: Math.max(1, Math.round(BRUSH_MASK_SIZE / a)) } : { width: Math.max(1, Math.round(BRUSH_MASK_SIZE * a)), height: BRUSH_MASK_SIZE };
}

/**
 * Paints the vector strokes of a brush mask into a `width` x `height` coverage map (0..255). Dabs are placed every tenth of the brush along
 * the stroke; each adds `flow` times a soft falloff, an eraser takes it away. Pure maths, so the same strokes give the same mask everywhere.
 */
export function rasterizeBrush(strokes: BrushStroke[], width: number, height: number): Uint8Array {
  const buf = new Float32Array(width * height);
  for (const s of strokes) {
    const radius = (Math.max(0.002, s.size) * height) / 2;
    const feather = clamp(num(s.feather, 0.5), 0, 1);
    const flow = clamp(num(s.flow, 1), 0.02, 1);
    const inner = radius * (1 - feather);
    const step = Math.max(0.75, radius * 0.1);
    const dab = (cx: number, cy: number): void => {
      const x0 = Math.max(0, Math.floor(cx - radius));
      const x1 = Math.min(width - 1, Math.ceil(cx + radius));
      const y0 = Math.max(0, Math.floor(cy - radius));
      const y1 = Math.min(height - 1, Math.ceil(cy + radius));
      for (let y = y0; y <= y1; y++) {
        for (let x = x0; x <= x1; x++) {
          const d = Math.hypot(x + 0.5 - cx, y + 0.5 - cy);
          if (d >= radius) {
            continue;
          }
          const f = d <= inner ? 1 : 1 - smooth(inner, radius, d);
          const a = f * flow;
          const i = y * width + x;
          const cur = buf[i] as number;
          buf[i] = s.erase ? cur * (1 - a) : cur + (1 - cur) * a;
        }
      }
    };
    let prev: CurvePoint | null = null;
    for (const p of s.points) {
      const px = p.x * width;
      const py = p.y * height;
      if (prev) {
        const dx = px - prev.x * width;
        const dy = py - prev.y * height;
        const n = Math.floor(Math.hypot(dx, dy) / step);
        for (let k = 1; k <= n; k++) {
          dab(prev.x * width + (dx * k) / n, prev.y * height + (dy * k) / n);
        }
      }
      dab(px, py);
      prev = p;
    }
  }
  const out = new Uint8Array(width * height);
  for (let i = 0; i < out.length; i++) {
    out[i] = Math.round(clamp(buf[i] as number, 0, 1) * 255);
  }
  return out;
}

/** CPU twin of the gradient masks of the shader: weight of a mask at a point of the picture (width / height in pixels). Brush masks are looked up in a raster instead. */
export function maskWeight(m: ResolvedMask, x: number, y: number, width: number, height: number): number {
  let w: number;
  if (m.kind === 0) {
    const dx = (m.g[2] - m.g[0]) * width;
    const dy = (m.g[3] - m.g[1]) * height;
    const len2 = Math.max(dx * dx + dy * dy, 1e-6);
    const t = ((x - m.g[0]) * width * dx + (y - m.g[1]) * height * dy) / len2;
    w = 1 - smooth(0, 1, t);
  } else {
    const px = (x - m.g[0]) * width;
    const py = (y - m.g[1]) * height;
    const ca = Math.cos(m.h[0]);
    const sa = Math.sin(m.h[0]);
    const u = (ca * px + sa * py) / (m.g[2] * width);
    const v = (-sa * px + ca * py) / (m.g[3] * height);
    const r = Math.hypot(u, v);
    w = 1 - smooth(1 - m.h[1] * 0.999, 1, r);
  }
  return m.invert ? 1 - w : w;
}

// ---- resolving and neutrality ----

export interface ResolvedDevelop {
  /** 256x1 RGBA texture data, or null when no curve is set. */
  curve: Float32Array | null;
  hsl: ResolvedHsl;
  grading: ResolvedGrading;
  clarity: number;
  texture: number;
  masks: ResolvedMask[];
}

export interface DevelopSource {
  curve?: ToneCurve | null;
  hsl?: HslMix | null;
  grading?: ColorGrading | null;
  clarity?: number | null;
  texture?: number | null;
  masks?: LocalMask[] | null;
}

const curveCache = new WeakMap<object, Float32Array>();

/** `curveTexture`, remembered per curve object so a frame loop does not rebuild it (and the renderer can keep one GPU texture per array). */
function cachedCurveTexture(curve: ToneCurve): Float32Array {
  let t = curveCache.get(curve);
  if (!t) {
    t = curveTexture(curve);
    curveCache.set(curve, t);
  }
  return t;
}

export function resolveDevelop(c: DevelopSource, f: DevelopSource): ResolvedDevelop {
  const curve = !isIdentityCurve(c.curve) ? c.curve : !isIdentityCurve(f.curve) ? f.curve : null;
  return {
    curve: curve ? cachedCurveTexture(curve) : null,
    hsl: resolveHslValues(c.hsl, f.hsl),
    grading: resolveGradingValues(c.grading ?? f.grading),
    clarity: clamp(num(c.clarity) + num(f.clarity), -1, 1),
    texture: clamp(num(c.texture) + num(f.texture), -1, 1),
    masks: resolveMasks(c.masks),
  };
}

export function developIsNeutral(d: ResolvedDevelop): boolean {
  return d.curve === null && !d.hsl.on && !d.grading.on && d.clarity === 0 && d.texture === 0 && d.masks.every(maskIsNoop);
}

// ---- GLSL ----

/** Declarations and functions of the manual editing, included by LOOK_GLSL. Samplers: `uCurveTex` (unit 3), `uMaskTex` (unit 4). */
export const DEVELOP_GLSL = `
uniform highp sampler2D uCurveTex;
uniform highp sampler2DArray uMaskTex;
uniform int uCurveOn;
uniform int uHslOn;
uniform vec3 uHsl[8];
uniform int uGradeOn;
uniform vec3 uGradeTint[4];
uniform vec4 uGradeLum;
uniform vec2 uGradeZone;
uniform float uClarity;
uniform float uTexture;
uniform int uMaskCount;
uniform vec4 uMaskA[8];
uniform vec4 uMaskB[8];
uniform vec4 uMaskC[8];
uniform vec4 uMaskG[8];
uniform vec4 uMaskH[8];
uniform int uMaskOverlay;
uniform float uSplit;
uniform int uDither;

const float DEV_BAND_C[8] = float[8](0.0, 30.0, 60.0, 120.0, 180.0, 240.0, 275.0, 320.0);

vec3 devRgb2Hsl(vec3 c) {
  float mx = max(c.r, max(c.g, c.b));
  float mn = min(c.r, min(c.g, c.b));
  float l = (mx + mn) * 0.5;
  float d = mx - mn;
  if (d < 1e-6) {
    return vec3(0.0, 0.0, l);
  }
  float s = d / (1.0 - abs(2.0 * l - 1.0) + 1e-9);
  float h;
  if (mx == c.r) {
    h = (c.g - c.b) / d + (c.g < c.b ? 6.0 : 0.0);
  } else if (mx == c.g) {
    h = (c.b - c.r) / d + 2.0;
  } else {
    h = (c.r - c.g) / d + 4.0;
  }
  return vec3(h / 6.0, clamp(s, 0.0, 1.0), l);
}

vec3 devHsl2Rgb(vec3 hsl) {
  vec3 k = mod(vec3(0.0, 8.0, 4.0) + hsl.x * 12.0, 12.0);
  float a = hsl.y * min(hsl.z, 1.0 - hsl.z);
  return hsl.z - a * max(vec3(-1.0), min(min(k - 3.0, 9.0 - k), vec3(1.0)));
}

// HSL colour mixer: the pixel's hue sits between two bands; their shifts are blended with a smoothstep, so there are no seams. (CPU twin: hslMix.)
vec3 devHsl(vec3 c) {
  vec3 hsl = devRgb2Hsl(c);
  float hd = hsl.x * 360.0;
  int i = 7;
  for (int k = 0; k < 8; k++) {
    if (hd >= DEV_BAND_C[k]) {
      i = k;
    }
  }
  int j = (i + 1) % 8;
  float c0 = DEV_BAND_C[i];
  float c1 = j == 0 ? 360.0 : DEV_BAND_C[j];
  float t = clamp((hd - c0) / (c1 - c0), 0.0, 1.0);
  t = t * t * (3.0 - 2.0 * t);
  vec3 m = mix(uHsl[i], uHsl[j], t);
  float chroma = hsl.y * (1.0 - abs(2.0 * hsl.z - 1.0));
  float cw = smoothstep(0.02, 0.15, chroma);
  float nh = fract(hsl.x + m.x * ${(HUE_SHIFT_DEG / 360).toFixed(8)} * cw);
  float ns = clamp(hsl.y * (1.0 + m.y * cw), 0.0, 1.0);
  float dl = m.z * cw;
  float nl = dl > 0.0 ? hsl.z + (1.0 - hsl.z) * dl * 0.5 : hsl.z * (1.0 + dl * 0.5);
  return devHsl2Rgb(vec3(nh, ns, clamp(nl, 0.0, 1.0)));
}

// Colour grading wheels: shadows, midtones and highlights follow the luminance, the global wheel everything. (CPU twin: gradeWheels.)
vec3 devGrade(vec3 c) {
  float l = clamp(lkLuma(c), 0.0, 1.0);
  float lo = smoothstep(uGradeZone.y - uGradeZone.x, uGradeZone.y, l);
  float hi = smoothstep(uGradeZone.y, uGradeZone.y + uGradeZone.x, l);
  vec4 w = vec4(1.0 - lo, lo - hi, hi, 1.0);
  vec3 add = (uGradeTint[0] + uGradeLum.x * 0.25) * w.x + (uGradeTint[1] + uGradeLum.y * 0.25) * w.y + (uGradeTint[2] + uGradeLum.z * 0.25) * w.z + (uGradeTint[3] + uGradeLum.w * 0.25);
  return clamp(c + add, 0.0, 1.0);
}

vec3 devCurve(vec3 c) {
  vec3 x = clamp(c, 0.0, 1.0) * 255.0 + 0.5;
  return vec3(texture(uCurveTex, vec2(x.r / 256.0, 0.5)).r, texture(uCurveTex, vec2(x.g / 256.0, 0.5)).g, texture(uCurveTex, vec2(x.b / 256.0, 0.5)).b);
}

// Five taps of the mip chain around a point: a smooth blur whose radius is 2^lod texels.
vec3 devBlur(sampler2D src, vec2 tc, float lod) {
  vec2 px = exp2(lod) / uTexSize * 0.7;
  return 0.2 * (textureLod(src, tc, lod).rgb + textureLod(src, tc + vec2(px.x, px.y), lod).rgb + textureLod(src, tc + vec2(-px.x, px.y), lod).rgb + textureLod(src, tc + vec2(px.x, -px.y), lod).rgb + textureLod(src, tc + vec2(-px.x, -px.y), lod).rgb);
}

// Local contrast of the luminance against a blurred copy. The difference is squeezed (so a strong edge cannot overshoot) and weakened at big
// steps, which is what stops the halo; midtones get most of it.
float devLocalContrast(float l, float lb, float amount, float strength) {
  float d = l - lb;
  d *= 1.0 - 0.75 * smoothstep(0.16, 0.5, abs(d));
  d = d / (1.0 + 2.0 * abs(d));
  float mid = 1.0 - pow(abs(l * 2.0 - 1.0), 2.0);
  return amount * strength * d * (0.35 + 0.65 * mid);
}

float devMaskWeight(int i, vec2 suv) {
  vec4 g = uMaskG[i];
  int kind = int(uMaskC[i].z + 0.5);
  float w;
  if (kind == 0) {
    vec2 dv = (g.zw - g.xy) * uTexSize;
    float len2 = max(dot(dv, dv), 1e-6);
    float t = dot((suv - g.xy) * uTexSize, dv) / len2;
    w = 1.0 - smoothstep(0.0, 1.0, t);
  } else if (kind == 1) {
    vec2 p = (suv - g.xy) * uTexSize;
    float ca = cos(uMaskH[i].x);
    float sa = sin(uMaskH[i].x);
    vec2 u = vec2(ca * p.x + sa * p.y, -sa * p.x + ca * p.y) / (g.zw * uTexSize);
    float r = length(u);
    w = 1.0 - smoothstep(1.0 - uMaskH[i].y * 0.999, 1.0, r);
  } else {
    w = texture(uMaskTex, vec3(suv, g.x)).r;
  }
  return uMaskC[i].w > 0.5 ? 1.0 - w : w;
}

// Local adjustments, applied after the global grade on the already graded colour. (Same maths as the global sliders, lighter.)
vec3 devLocal(vec3 c, vec2 suv, vec2 tc, float scale, float lod) {
  vec3 blurWide = vec3(0.0);
  bool haveBlur = false;
  for (int i = 0; i < 8; i++) {
    if (i >= uMaskCount) {
      break;
    }
    float w = devMaskWeight(i, suv);
    if (w <= 0.0) {
      continue;
    }
    vec4 a = uMaskA[i];
    vec4 b = uMaskB[i];
    vec4 k = uMaskC[i];
    vec3 q = c;
    q = pow(max(pow(q, vec3(2.2)) * exp2(a.x) * vec3(1.0 + 0.22 * b.x - 0.05 * b.y, 1.0 - 0.18 * b.y, 1.0 - 0.22 * b.x - 0.05 * b.y), vec3(0.0)), vec3(1.0 / 2.2));
    float l = clamp(lkLuma(q), 0.0, 1.0);
    q *= 1.0 + a.w * 0.6 * (1.0 - l) * (1.0 - l) + a.z * 0.45 * l * l;
    q = (q - 0.5) * (1.0 + a.y * 0.8) + 0.5;
    float ls = lkLuma(q);
    q = ls + (q - ls) * (1.0 + b.z);
    if (b.w > 0.0) {
      float dark = min(q.r, min(q.g, q.b));
      float t = clamp(1.0 - b.w * 0.6 * dark / 0.95, 0.4, 1.0);
      q = (q - 0.95) / t + 0.95;
    } else if (b.w < 0.0) {
      q = mix(q, vec3(lkLuma(q)) * 0.9 + 0.1, -b.w * 0.35);
    }
    if (k.x != 0.0 || k.y > 0.0) {
      if (!haveBlur) {
        blurWide = devBlur(uSrc, tc, lod + 4.2 + scale);
        haveBlur = true;
      }
      float lq = lkLuma(q);
      if (k.x != 0.0) {
        q += devLocalContrast(lq, lkLuma(blurWide), k.x * 1.5, 1.0);
      }
      if (k.y > 0.0) {
        q += (q - devBlur(uSrc, tc, lod + 1.0 + scale)) * k.y * 1.2;
      }
    }
    c = mix(c, clamp(q, 0.0, 1.0), w);
  }
  return c;
}

// Red tint over the area one mask covers (the editor's "show mask").
float devOverlayWeight(vec2 suv) {
  int i = uMaskOverlay - 1;
  if (i < 0 || i >= uMaskCount) {
    return 0.0;
  }
  return devMaskWeight(i, suv);
}
`;
