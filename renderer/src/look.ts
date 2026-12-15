// Image look ("Aspecto"): colour correction, filters, 3D LUTs, vignette, grain, glow, light leaks, frames, crop / rotate / straighten and
// red-eye. Everything is plain data (this file) plus one GLSL block (LOOK_GLSL) that the layer shader of renderer.ts includes, so the
// live preview and the export draw exactly the same pixels. `gradeColor` is the CPU twin of the point-wise part of the shader and is
// what the tests check; the GL output is compared against it in the pixel test (look.pixels.test.ts).

import { FX_BY_ID, FX_CUSTOM_INDEX, USER_FX_PREFIX } from './effects.js';
import { DEVELOP_GLSL, applyCurveTexture, developIsNeutral, gradeWheels, hslMix, resolveDevelop, type ColorGrading, type HslMix, type LocalMask, type ResolvedDevelop, type ToneCurve } from './develop.js';
import { resolveBackdrop, type BackgroundBlur, type ResolvedBackdrop } from './backdrop.js';
import { GEOMETRY_GLSL, geometryIsNeutral, resolveGeometry, type Geometry } from './geometry.js';
import type { Rect } from './plan.js';

export type { BackgroundBlur, ResolvedBackdrop } from './backdrop.js';
export type { Geometry } from './geometry.js';

/** Perspective correction and lens distortion, each -1..1 (0 = off). Applied before the straighten angle and the crop; see geometry.ts. */
export interface PerspectiveFix {
  /** Vertical keystone: positive widens the top (a building shot from below), negative the bottom. */
  vertical?: number | null;
  /** Horizontal keystone: positive widens the left side, negative the right. */
  horizontal?: number | null;
  /** Lens distortion: positive pushes the corners in (barrel look), negative pulls them out (pincushion look). */
  distortion?: number | null;
}

export type LookFrameStyle = 'none' | 'thin' | 'white' | 'polaroid' | 'rounded' | 'shadow';
export type LeakStyle = 'none' | 'warm' | 'sunset' | 'cool' | 'golden' | 'bokeh' | 'bokeh-gold';
export type UpscaleMode = 'auto' | 'off' | 'on';
export type RestoreMode = 'off' | 'faces' | 'old';

export interface LookFrame {
  style: LookFrameStyle;
  /** Matte colour `#rrggbb` (white styles default to white, thin to white). */
  color?: string | null;
  /** 0..1, how wide the border is (default per style). */
  size?: number | null;
}

export interface RedEyeSpot {
  /** Centre in the upright source image, 0..1, origin top-left. */
  x: number;
  y: number;
  /** Radius as a fraction of the image height. */
  r: number;
}

/** A click on (or off) the object to remove, in the upright source picture (0..1). */
export interface ErasePoint {
  x: number;
  y: number;
  add?: boolean;
}

/** A brush stroke of the mask: polyline (0..1), radius as a fraction of the long side, adds to or erases from the mask. */
export interface EraseStroke {
  points: number[][];
  radius: number;
  add?: boolean;
}

/** One brushed stroke of the healing / clone brush («Retoque»). Positions are fractions of the upright source picture. */
export interface SpotOp {
  id: string;
  enabled?: boolean | null;
  /** `heal` fills from the surroundings keeping the texture; `clone` copies from `source`. */
  kind: 'heal' | 'clone';
  points: { x: number; y: number }[];
  /** Brush radius as a fraction of the picture's long side. */
  radius: number;
  /** Where the first point is copied from (needed by clone; for heal, null finds the best match around). */
  source?: { x: number; y: number } | null;
  /** 0..1, softness of the brush edge (default 0.5). */
  feather?: number | null;
  /** 0..1, strength (default 1). */
  opacity?: number | null;
}

/** Portrait retouching on the faces of the photo: skin smoothing that keeps the pores, eyes and teeth. Server side; the renderer ignores it. */
export interface PortraitRetouch {
  enabled?: boolean | null;
  /** 0..1, master strength (default 0.6). */
  amount?: number | null;
  /** 0..1, share of the master strength for each tool (default 1). */
  skin?: number | null;
  eyes?: number | null;
  teeth?: number | null;
  /** Faces to retouch, counted from the left of the photo (0 is the leftmost); null = all. Older projects: the editor now writes `centers`. */
  faces?: number[] | null;
  /** Faces to retouch, by the centre of their box (0..1 of the upright source picture); each picks the nearest detected face at render time. Wins over `faces`. */
  centers?: { x: number; y: number }[] | null;
}

/** One "Borrar objetos" removal. The run-length mask is what the export fills; the rest only reopens the selection. */
export interface EraseOp {
  id: string;
  enabled?: boolean | null;
  maskWidth: number;
  maskHeight: number;
  mask: string;
  /** Growth of the mask in pixels of a 1024 px long side (default 6). */
  grow?: number | null;
  points?: ErasePoint[] | null;
  box?: { x: number; y: number; w: number; h: number } | null;
  strokes?: EraseStroke[] | null;
  /** "high" fills with the diffusion engine ("Calidad alta"); absent = standard. */
  quality?: 'high' | null;
  /** Which variant of the high quality fill was picked (default 0). */
  seed?: number | null;
}

/** What the user chose for a clip (or for the whole film). Absent fields mean "nothing" (0 / inherit). */
export interface Look {
  /** Preset id (see PRESETS). Null/absent inherits from the film; `none` means "no filter" even when the film has one. */
  preset?: string | null;
  /** 0..1, strength of the preset (default 1). */
  intensity?: number | null;
  /** Key into `plan.luts` (the project stores the .cube path). Empty string means "no LUT" even when the film has one. */
  lut?: string | null;
  lutIntensity?: number | null;

  /** Stops, -2..2. */
  exposure?: number | null;
  /** -1..1 each */
  brightness?: number | null;
  contrast?: number | null;
  saturation?: number | null;
  vibrance?: number | null;
  warmth?: number | null;
  tint?: number | null;
  highlights?: number | null;
  shadows?: number | null;
  /** 0..1 each */
  sharpen?: number | null;
  dehaze?: number | null;
  denoise?: number | null;

  /** Tone curve (master + red, green, blue). Clip's own wins over the film's. */
  curve?: ToneCurve | null;
  /** Colour mixer: hue / saturation / luminance of 8 colour bands, each -1..1 (adds up with the film's). */
  hsl?: HslMix | null;
  /** Colour grading wheels for shadows, midtones, highlights and global. */
  grading?: ColorGrading | null;
  /** -1..1, local contrast over a wide radius. */
  clarity?: number | null;
  /** -1..1, local contrast over fine detail. */
  texture?: number | null;
  /** Clip only: up to 8 local adjustments (linear gradient, radial gradient, brush). */
  masks?: LocalMask[] | null;

  vignette?: number | null;
  grain?: number | null;
  glow?: number | null;
  blur?: number | null;
  leak?: LeakStyle | null;
  leakAmount?: number | null;
  /** Image effect id (see FX_LIST, or `user:<name>` for an imported one). Null inherits from the film; `none` means "no effect" even when the film has one. */
  fx?: string | null;
  /** 0..1, how strong the effect is (default per effect). */
  fxAmount?: number | null;
  frame?: LookFrame | null;

  /** Clip only: crop rectangle in the straightened picture (0..1, top-left origin). */
  crop?: Rect | null;
  /** Clip only: quarter turns clockwise, as degrees (0, 90, 180, 270). */
  rotate?: number | null;
  /** Clip only: degrees clockwise, -30..30. */
  straighten?: number | null;
  /** Clip only: keystone and lens distortion, applied before the straighten angle and the crop (see geometry.ts). */
  perspective?: PerspectiveFix | null;
  /** Clip only: portrait-mode blur of what is behind the subject (needs the baked subject `raster`; see backdrop.ts). */
  backgroundBlur?: BackgroundBlur | null;
  redEye?: RedEyeSpot[] | null;
  /** Clip only: objects taken out of the photo (server side, before every other step; the renderer ignores it). */
  erase?: EraseOp[] | null;
  /** Clip only: healing and clone strokes («Retoque»), applied after the removals (server side; the renderer ignores it). */
  spots?: SpotOp[] | null;
  /** Clip only: portrait retouching (server side; the renderer ignores it). */
  portrait?: PortraitRetouch | null;
  /** Clip only: AI upscaling of the photo for the export (server side; the renderer ignores it). */
  upscale?: UpscaleMode | null;
  /** Clip only: restoration at export ("faces": AI face restoration, "old": dust and scratches, enlargement and faces). Server side; the renderer ignores it. */
  restore?: RestoreMode | null;
  /** 0..1, how much of the restored faces is blended in. */
  restoreAmount?: number | null;
  /** Clip only: colourise a black and white or sepia photo with AI (server side; the renderer ignores it). */
  colorize?: boolean | null;
  /** 0..1, strength of the added colour (default 0.8). */
  colorizeAmount?: number | null;
  /** Clip only: artistic style painted over a photo ("mosaic", "candy", "udnie", "rain-princess", "pointilism"; server side, the renderer ignores it). */
  artStyle?: string | null;
  /** 0..1, how much of the painting is mixed with the photo (default 0.85). */
  artStyleAmount?: number | null;
}

export interface PlanLut {
  /** Edge of the cube (e.g. 33). */
  size: number;
  /** base64 of size^3 RGB triplets, uint16 little endian, red fastest. */
  data: string;
}

// ---- presets ----

export interface PresetDef {
  id: string;
  /** Spanish name shown in the app. */
  label: string;
  /** Contrast, saturation (-1..1 deltas), fade (lifted blacks, 0..0.3) and mono (0..1). */
  contrast: number;
  saturation: number;
  fade: number;
  mono: number;
  /** Per channel gain. */
  gain: [number, number, number];
  /** Colour pushed into the shadows and the highlights (small additive values). */
  shadowTint: [number, number, number];
  highlightTint: [number, number, number];
  /** Effects the preset brings along, scaled by the preset strength. */
  vignette?: number;
  grain?: number;
  glow?: number;
}

const P = (def: Partial<PresetDef> & { id: string; label: string }): PresetDef => ({
  contrast: 0,
  saturation: 0,
  fade: 0,
  mono: 0,
  gain: [1, 1, 1],
  shadowTint: [0, 0, 0],
  highlightTint: [0, 0, 0],
  ...def,
});

/** 15 tasteful looks. Order is the order of the picker. */
export const PRESETS: PresetDef[] = [
  P({ id: 'calido', label: 'Cálido', saturation: 0.08, gain: [1.07, 1.01, 0.9], shadowTint: [0.02, 0.005, -0.01] }),
  P({ id: 'frio', label: 'Frío', saturation: -0.04, contrast: 0.04, gain: [0.92, 0.99, 1.08], shadowTint: [-0.01, 0.0, 0.025] }),
  P({ id: 'verano', label: 'Verano', saturation: 0.24, contrast: 0.08, gain: [1.05, 1.02, 0.93], highlightTint: [0.025, 0.012, -0.015], glow: 0.18 }),
  P({ id: 'invierno', label: 'Invierno', saturation: -0.14, contrast: 0.06, gain: [0.94, 0.99, 1.07], shadowTint: [-0.01, 0.005, 0.03], highlightTint: [0.0, 0.01, 0.02] }),
  P({ id: 'pelicula-antigua', label: 'Película antigua', saturation: -0.28, contrast: -0.06, fade: 0.09, gain: [1.04, 1.0, 0.92], shadowTint: [0.0, 0.015, 0.02], highlightTint: [0.03, 0.015, -0.02], vignette: 0.38, grain: 0.4 }),
  P({ id: 'blanco-y-negro', label: 'Blanco y negro', mono: 1, contrast: 0.2 }),
  P({ id: 'sepia', label: 'Sepia', mono: 1, contrast: 0.06, fade: 0.04, gain: [1.1, 0.96, 0.78], shadowTint: [0.02, 0.005, -0.015], vignette: 0.15 }),
  P({ id: 'vivido', label: 'Vívido', saturation: 0.38, contrast: 0.18, gain: [1.01, 1.0, 1.0] }),
  P({ id: 'matte', label: 'Mate', saturation: -0.1, contrast: -0.1, fade: 0.1, shadowTint: [0.005, 0.01, 0.015] }),
  P({ id: 'cine', label: 'Cine', saturation: 0.06, contrast: 0.14, gain: [1.02, 1.0, 0.98], shadowTint: [-0.025, 0.0, 0.035], highlightTint: [0.035, 0.012, -0.03], vignette: 0.2 }),
  P({ id: 'dorado', label: 'Hora dorada', saturation: 0.12, contrast: 0.05, gain: [1.1, 1.02, 0.84], highlightTint: [0.03, 0.015, -0.02], glow: 0.28 }),
  P({ id: 'retro', label: 'Retro 70', saturation: -0.08, contrast: -0.04, fade: 0.07, gain: [1.06, 0.99, 0.9], shadowTint: [0.03, -0.005, 0.025], highlightTint: [0.02, 0.015, -0.01], grain: 0.25, vignette: 0.2 }),
  P({ id: 'dramatico', label: 'Dramático', saturation: -0.16, contrast: 0.36, vignette: 0.42 }),
  P({ id: 'suave', label: 'Suave', saturation: 0.04, contrast: -0.1, fade: 0.03, glow: 0.55 }),
  P({ id: 'nostalgia', label: 'Nostalgia', saturation: -0.1, contrast: -0.02, fade: 0.06, gain: [1.05, 1.01, 0.93], highlightTint: [0.02, 0.01, 0.0], vignette: 0.28, grain: 0.15 }),
];

export const PRESET_BY_ID: ReadonlyMap<string, PresetDef> = new Map(PRESETS.map((p) => [p.id, p]));

export const LEAKS: { id: LeakStyle; label: string }[] = [
  { id: 'warm', label: 'Destello cálido' },
  { id: 'sunset', label: 'Atardecer' },
  { id: 'cool', label: 'Resplandor frío' },
  { id: 'golden', label: 'Dorado' },
  { id: 'bokeh', label: 'Luces suaves' },
  { id: 'bokeh-gold', label: 'Luces doradas' },
];
const LEAK_INDEX: Record<LeakStyle, number> = { none: 0, warm: 1, sunset: 2, cool: 3, golden: 4, bokeh: 5, 'bokeh-gold': 6 };

export const FRAMES: { id: LookFrameStyle; label: string }[] = [
  { id: 'none', label: 'Sin marco' },
  { id: 'thin', label: 'Borde fino' },
  { id: 'white', label: 'Marco blanco' },
  { id: 'polaroid', label: 'Polaroid' },
  { id: 'rounded', label: 'Esquinas redondeadas' },
  { id: 'shadow', label: 'Con sombra' },
];
const FRAME_INDEX: Record<LookFrameStyle, number> = { none: 0, thin: 1, white: 2, polaroid: 3, rounded: 4, shadow: 5 };

// ---- resolving ----

export interface ResolvedFrame {
  index: number;
  /** Inner rectangle of the picture in the frame, 0..1 of the output (x0, y0, x1, y1). */
  rect: [number, number, number, number];
  color: [number, number, number];
  /** Corner radius, as a fraction of the output height. */
  radius: number;
  /** Backdrop is the blurred photo (rounded, shadow) instead of the matte colour. */
  blurBackdrop: boolean;
}

export interface ResolvedLook {
  rotateSteps: number;
  straighten: number;
  /** Keystone and lens distortion coefficients (all zero = none). */
  geometry: Geometry;
  backdrop: ResolvedBackdrop;
  crop: Rect;
  redEye: RedEyeSpot[];
  exposure: number;
  brightness: number;
  contrast: number;
  saturation: number;
  vibrance: number;
  warmth: number;
  tint: number;
  highlights: number;
  shadows: number;
  sharpen: number;
  dehaze: number;
  denoise: number;
  dev: ResolvedDevelop;
  preset: PresetDef | null;
  presetIntensity: number;
  lut: string | null;
  lutIntensity: number;
  vignette: number;
  grain: number;
  glow: number;
  blur: number;
  leak: number;
  leakAmount: number;
  /** Shader index of the effect: 0 none, 1..46 built in, 1000 imported (then `fxCustom` is its id). */
  fx: number;
  fxAmount: number;
  fxCustom: string | null;
  frame: ResolvedFrame;
}

const num = (v: number | null | undefined, fallback = 0): number => (typeof v === 'number' && Number.isFinite(v) ? v : fallback);
const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

export const FULL_CROP: Rect = { x: 0, y: 0, w: 1, h: 1 };

export function parseHexColor(hex: string | null | undefined, fallback: [number, number, number]): [number, number, number] {
  const m = /^#?([0-9a-f]{6})$/i.exec((hex ?? '').trim());
  if (!m) {
    return fallback;
  }
  const v = parseInt(m[1] as string, 16);
  return [((v >> 16) & 255) / 255, ((v >> 8) & 255) / 255, (v & 255) / 255];
}

/** Frame geometry for an output size: the picture window inside the matte. */
export function resolveFrame(frame: LookFrame | null | undefined, width: number, height: number): ResolvedFrame {
  const style = frame?.style ?? 'none';
  const index = FRAME_INDEX[style] ?? 0;
  const size = clamp(num(frame?.size, NaN), 0, 1);
  const hasSize = Number.isFinite(num(frame?.size, NaN));
  const none: ResolvedFrame = { index: 0, rect: [0, 0, 1, 1], color: [1, 1, 1], radius: 0, blurBackdrop: false };
  if (index === 0) {
    return none;
  }
  // Margins are a fraction of the output HEIGHT (so the border looks the same on every side).
  const unit = (fraction: number): [number, number] => [fraction * (height / width), fraction];
  let top: number;
  let side: number;
  let bottom: number;
  let radius = 0;
  let color: [number, number, number] = parseHexColor(frame?.color, [1, 1, 1]);
  let blurBackdrop = false;
  switch (style) {
    case 'thin': {
      const m = hasSize ? 0.004 + size * 0.03 : 0.012;
      [side, top] = unit(m);
      bottom = top;
      break;
    }
    case 'white': {
      const m = hasSize ? 0.02 + size * 0.1 : 0.055;
      [side, top] = unit(m);
      bottom = top;
      break;
    }
    case 'polaroid': {
      const m = hasSize ? 0.03 + size * 0.07 : 0.055;
      [side, top] = unit(m);
      bottom = top * 3.2;
      color = parseHexColor(frame?.color, [0.97, 0.965, 0.95]);
      break;
    }
    case 'rounded': {
      const m = hasSize ? 0.02 + size * 0.08 : 0.045;
      [side, top] = unit(m);
      bottom = top;
      radius = m * 0.9;
      blurBackdrop = true;
      break;
    }
    default: {
      // shadow
      const m = hasSize ? 0.03 + size * 0.1 : 0.07;
      [side, top] = unit(m);
      bottom = top;
      blurBackdrop = true;
      break;
    }
  }
  if (style === 'thin') {
    // Thin border: a line drawn over the picture itself (no shrink); see the shader.
    return { index, rect: [0, 0, 1, 1], color, radius: Math.max(top, 0.004), blurBackdrop: false };
  }
  return { index, rect: [side, top, 1 - side, 1 - bottom], color, radius, blurBackdrop };
}

/** Merges the film-wide look with a clip's own. Adjustments add up; choices (preset, LUT, leak, frame) of the clip win. */
export function resolveLook(clip: Look | null | undefined, film: Look | null | undefined, width = 1920, height = 1080): ResolvedLook {
  const c = clip ?? {};
  const f = film ?? {};
  const sum = (a: number | null | undefined, b: number | null | undefined, lo: number, hi: number): number => clamp(num(a) + num(b), lo, hi);
  const presetId = c.preset ?? f.preset ?? null;
  const preset = presetId && presetId !== 'none' ? (PRESET_BY_ID.get(presetId) ?? null) : null;
  const presetIntensity = preset ? clamp(num(c.preset != null ? c.intensity : f.intensity, 1), 0, 1) : 0;
  const lutId = c.lut ?? f.lut ?? null;
  const lutIntensity = lutId ? clamp(num(c.lut != null ? c.lutIntensity : f.lutIntensity, 1), 0, 1) : 0;
  const leakId = c.leak ?? f.leak ?? 'none';
  const fxId = c.fx ?? f.fx ?? null;
  const fxDef = fxId && fxId !== 'none' ? FX_BY_ID.get(fxId) : undefined;
  const fxIsCustom = !!fxId && fxId.startsWith(USER_FX_PREFIX);
  const fxAmountRaw = c.fx != null ? c.fxAmount : f.fxAmount;
  const crop = c.crop && c.crop.w > 0.02 && c.crop.h > 0.02 ? c.crop : FULL_CROP;
  const k = presetIntensity;
  return {
    rotateSteps: ((Math.round(num(c.rotate) / 90) % 4) + 4) % 4,
    straighten: clamp(num(c.straighten), -45, 45),
    geometry: resolveGeometry(c.perspective),
    backdrop: resolveBackdrop(c.backgroundBlur),
    crop: { x: clamp(crop.x, 0, 1), y: clamp(crop.y, 0, 1), w: clamp(crop.w, 0.02, 1), h: clamp(crop.h, 0.02, 1) },
    redEye: (c.redEye ?? []).slice(0, 16),
    exposure: sum(c.exposure, f.exposure, -3, 3),
    brightness: sum(c.brightness, f.brightness, -1, 1),
    contrast: sum(c.contrast, f.contrast, -1, 1),
    saturation: sum(c.saturation, f.saturation, -1, 1),
    vibrance: sum(c.vibrance, f.vibrance, -1, 1),
    warmth: sum(c.warmth, f.warmth, -1, 1),
    tint: sum(c.tint, f.tint, -1, 1),
    highlights: sum(c.highlights, f.highlights, -1, 1),
    shadows: sum(c.shadows, f.shadows, -1, 1),
    sharpen: sum(c.sharpen, f.sharpen, 0, 1),
    dehaze: sum(c.dehaze, f.dehaze, 0, 1),
    denoise: sum(c.denoise, f.denoise, 0, 1),
    dev: resolveDevelop(c, f),
    preset,
    presetIntensity,
    lut: lutId ? lutId : null,
    lutIntensity,
    vignette: clamp(num(c.vignette) + num(f.vignette) + (preset?.vignette ?? 0) * k, 0, 1),
    grain: clamp(num(c.grain) + num(f.grain) + (preset?.grain ?? 0) * k, 0, 1),
    glow: clamp(num(c.glow) + num(f.glow) + (preset?.glow ?? 0) * k, 0, 1),
    blur: clamp(num(c.blur) + num(f.blur), 0, 1),
    leak: LEAK_INDEX[leakId] ?? 0,
    leakAmount: leakId !== 'none' ? clamp(num(c.leak != null ? c.leakAmount : f.leakAmount, 0.6), 0, 1) : 0,
    fx: fxIsCustom ? FX_CUSTOM_INDEX : (fxDef?.index ?? 0),
    fxAmount: fxDef || fxIsCustom ? clamp(num(fxAmountRaw, fxDef?.amount ?? 1), 0, 1) : 0,
    fxCustom: fxIsCustom ? fxId : null,
    frame: resolveFrame(c.frame ?? f.frame, width, height),
  };
}

/** True when the look changes nothing (the shader takes the fast path and the pixels are exactly the source). */
export function isNeutral(r: ResolvedLook): boolean {
  return (
    r.rotateSteps === 0 &&
    r.straighten === 0 &&
    geometryIsNeutral(r.geometry) &&
    !r.backdrop.on &&
    r.crop.x === 0 &&
    r.crop.y === 0 &&
    r.crop.w === 1 &&
    r.crop.h === 1 &&
    r.redEye.length === 0 &&
    r.exposure === 0 &&
    r.brightness === 0 &&
    r.contrast === 0 &&
    r.saturation === 0 &&
    r.vibrance === 0 &&
    r.warmth === 0 &&
    r.tint === 0 &&
    r.highlights === 0 &&
    r.shadows === 0 &&
    r.sharpen === 0 &&
    r.dehaze === 0 &&
    r.denoise === 0 &&
    developIsNeutral(r.dev) &&
    !(r.preset && r.presetIntensity > 0) &&
    !(r.lut && r.lutIntensity > 0) &&
    r.vignette === 0 &&
    r.grain === 0 &&
    r.glow === 0 &&
    r.blur === 0 &&
    r.leak === 0 &&
    r.fx === 0 &&
    r.frame.index === 0
  );
}

/** Zoom the straightened picture needs so no empty corner shows (w, h = picture size after the quarter turns). */
export function straightenZoom(angleDeg: number, w: number, h: number): number {
  const a = Math.abs((angleDeg * Math.PI) / 180);
  const long = Math.max(w / h, h / w);
  return Math.cos(a) + Math.sin(a) * long;
}

/** Aspect of what the layer sees after rotating and cropping a texture of `w` x `h`. */
export function effectiveAspect(w: number, h: number, r: Pick<ResolvedLook, 'rotateSteps' | 'crop'>): number {
  const odd = r.rotateSteps % 2 === 1;
  const rw = odd ? h : w;
  const rh = odd ? w : h;
  return (r.crop.w * rw) / (r.crop.h * rh);
}

// ---- CPU twin of the point-wise colour maths (what the shader does between "source colour" and "vignette") ----

type RGB = [number, number, number];
const luma = (c: RGB): number => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
const sat01 = (v: number): number => Math.min(1, Math.max(0, v));

/**
 * Adjustments, preset and LUT-free tone of one pixel. Input and output are gamma-encoded 0..1. Local operations (sharpen, dehaze, denoise,
 * glow) need neighbours and are not part of it. Mirrors `lookGrade` in LOOK_GLSL line by line.
 */
export function gradeColor(input: RGB, r: ResolvedLook): RGB {
  let c: RGB = [input[0], input[1], input[2]];
  // exposure and white balance in linear light
  const lin: RGB = [Math.pow(c[0], 2.2), Math.pow(c[1], 2.2), Math.pow(c[2], 2.2)];
  const ev = Math.pow(2, r.exposure);
  const wb: RGB = [1 + 0.22 * r.warmth - 0.05 * r.tint, 1 - 0.18 * r.tint, 1 - 0.22 * r.warmth - 0.05 * r.tint];
  c = [Math.pow(Math.max(0, lin[0] * ev * wb[0]), 1 / 2.2), Math.pow(Math.max(0, lin[1] * ev * wb[1]), 1 / 2.2), Math.pow(Math.max(0, lin[2] * ev * wb[2]), 1 / 2.2)];
  c = [c[0] + 0.25 * r.brightness, c[1] + 0.25 * r.brightness, c[2] + 0.25 * r.brightness];
  // shadows / highlights recovery, multiplicative so hue is kept
  const l = sat01(luma(c));
  const shMask = (1 - l) * (1 - l);
  const hiMask = l * l;
  const gain = 1 + r.shadows * 0.6 * shMask + r.highlights * 0.45 * hiMask;
  c = [c[0] * gain, c[1] * gain, c[2] * gain];
  const k = 1 + r.contrast * 0.8;
  c = [(c[0] - 0.5) * k + 0.5, (c[1] - 0.5) * k + 0.5, (c[2] - 0.5) * k + 0.5];
  c = [sat01(c[0]), sat01(c[1]), sat01(c[2])];
  if (r.dev.curve) {
    c = applyCurveTexture(r.dev.curve, c);
  }
  // vibrance: lifts muted colours more than saturated ones
  const mx = Math.max(c[0], c[1], c[2]);
  const mn = Math.min(c[0], c[1], c[2]);
  const lv = luma(c);
  const vib = 1 + r.vibrance * (1 - (mx - mn)) * 1.2;
  c = [lv + (c[0] - lv) * vib, lv + (c[1] - lv) * vib, lv + (c[2] - lv) * vib];
  const ls = luma(c);
  const sat = 1 + r.saturation;
  c = [sat01(ls + (c[0] - ls) * sat), sat01(ls + (c[1] - ls) * sat), sat01(ls + (c[2] - ls) * sat)];
  if (r.dev.hsl.on) {
    c = hslMix(c, r.dev.hsl.bands);
  }
  if (r.dev.grading.on) {
    c = gradeWheels(c, r.dev.grading);
  }

  if (r.preset && r.presetIntensity > 0) {
    const p = r.preset;
    let q: RGB = [c[0], c[1], c[2]];
    const lq = luma(q);
    q = [q[0] + (lq - q[0]) * p.mono, q[1] + (lq - q[1]) * p.mono, q[2] + (lq - q[2]) * p.mono];
    q = [q[0] * p.gain[0], q[1] * p.gain[1], q[2] * p.gain[2]];
    const kc = 1 + p.contrast;
    q = [(q[0] - 0.5) * kc + 0.5, (q[1] - 0.5) * kc + 0.5, (q[2] - 0.5) * kc + 0.5];
    const lq2 = luma(q);
    const ks = 1 + p.saturation;
    q = [lq2 + (q[0] - lq2) * ks, lq2 + (q[1] - lq2) * ks, lq2 + (q[2] - lq2) * ks];
    q = [q[0] * (1 - p.fade) + p.fade, q[1] * (1 - p.fade) + p.fade, q[2] * (1 - p.fade) + p.fade];
    const lq3 = sat01(luma(q));
    const sm = (1 - lq3) * (1 - lq3);
    const hm = lq3 * lq3;
    q = [q[0] + p.shadowTint[0] * sm + p.highlightTint[0] * hm, q[1] + p.shadowTint[1] * sm + p.highlightTint[1] * hm, q[2] + p.shadowTint[2] * sm + p.highlightTint[2] * hm];
    const a = r.presetIntensity;
    c = [c[0] + (sat01(q[0]) - c[0]) * a, c[1] + (sat01(q[1]) - c[1]) * a, c[2] + (sat01(q[2]) - c[2]) * a];
  }
  return [sat01(c[0]), sat01(c[1]), sat01(c[2])];
}

// ---- GLSL ----

/** Declarations and functions the layer shader includes (WebGL2 / GLSL ES 3.00). Needs `uSrc`, `uTexSize` and `photoSourceGlsl` before it, and `uOutHeight`. */
export const LOOK_GLSL = `
uniform highp sampler3D uLut;
uniform float uLutMix;
uniform float uLutSize;

uniform vec4 uCrop;
uniform int uRot;
uniform float uAngle;
uniform float uZoom;
uniform vec2 uRotDims;
${GEOMETRY_GLSL}
uniform vec3 uRedEye[16];
uniform int uRedEyeCount;

uniform float uExposure;
uniform float uBrightness;
uniform float uContrast;
uniform float uSaturation;
uniform float uVibrance;
uniform float uWarmth;
uniform float uTint;
uniform float uHighlights;
uniform float uShadows;
uniform float uSharpen;
uniform float uDehaze;
uniform float uDenoise;

uniform float uPresetMix;
uniform vec4 uPA;
uniform vec3 uPGain;
uniform vec3 uPShadow;
uniform vec3 uPHigh;

uniform float uVignette;
uniform float uGrain;
uniform float uGlow;
uniform float uBlurFx;
uniform int uLeak;
uniform float uLeakAmount;
uniform float uTime;
uniform float uFrameNo;
uniform float uOutAspectReal;

float lkLuma(vec3 c) {
  return dot(c, vec3(0.2126, 0.7152, 0.0722));
}
${DEVELOP_GLSL}

// Integer hash (PCG-style): no visible lattice, same result on every GPU.
float lkHash(vec2 p) {
  uvec2 q = uvec2(ivec2(floor(p)));
  uint h = q.x * 1664525u + q.y * 1013904223u + 374761393u;
  h ^= h >> 16;
  h *= 2246822519u;
  h ^= h >> 13;
  h *= 3266489917u;
  h ^= h >> 16;
  return float(h) * (1.0 / 4294967295.0);
}

// Layout coordinate (0..1 of the cropped picture, top-left origin) -> uv in the upright source texture (top-left origin).
vec2 lookGeo(vec2 e) {
  vec2 p = uCrop.xy + e * uCrop.zw;
  vec2 P = (p - 0.5) * uRotDims;
  float c = cos(uAngle);
  float s = sin(uAngle);
  P = vec2(c * P.x + s * P.y, -s * P.x + c * P.y) / uZoom;
  vec2 r = P / uRotDims + 0.5;
  if (uPersp.x != 0.0 || uPersp.y != 0.0 || uPersp.z != 0.0) {
    r = lookWarp(r);
  }
  if (uRot == 1) {
    r = vec2(r.y, 1.0 - r.x);
  } else if (uRot == 2) {
    r = 1.0 - r;
  } else if (uRot == 3) {
    r = vec2(1.0 - r.y, r.x);
  }
  return r;
}

// Point-wise grade of a gamma-encoded colour: exposure, white balance, tone, vibrance, saturation, then the preset.
// (CPU twin: gradeColor in look.ts.)
vec3 lookGrade(vec3 c) {
  vec3 lin = pow(c, vec3(2.2));
  float ev = exp2(uExposure);
  vec3 wb = vec3(1.0 + 0.22 * uWarmth - 0.05 * uTint, 1.0 - 0.18 * uTint, 1.0 - 0.22 * uWarmth - 0.05 * uTint);
  c = pow(max(lin * ev * wb, vec3(0.0)), vec3(1.0 / 2.2));
  c += 0.25 * uBrightness;
  float l = clamp(lkLuma(c), 0.0, 1.0);
  float shMask = (1.0 - l) * (1.0 - l);
  float hiMask = l * l;
  c *= 1.0 + uShadows * 0.6 * shMask + uHighlights * 0.45 * hiMask;
  c = (c - 0.5) * (1.0 + uContrast * 0.8) + 0.5;
  c = clamp(c, 0.0, 1.0);
  if (uCurveOn != 0) {
    c = devCurve(c);
  }
  float mx = max(c.r, max(c.g, c.b));
  float mn = min(c.r, min(c.g, c.b));
  float lv = lkLuma(c);
  c = lv + (c - lv) * (1.0 + uVibrance * (1.0 - (mx - mn)) * 1.2);
  float ls = lkLuma(c);
  c = clamp(ls + (c - ls) * (1.0 + uSaturation), 0.0, 1.0);
  if (uHslOn != 0) {
    c = devHsl(c);
  }
  if (uGradeOn != 0) {
    c = devGrade(c);
  }
  if (uPresetMix > 0.0) {
    vec3 q = c;
    q = mix(q, vec3(lkLuma(q)), uPA.w);
    q *= uPGain;
    q = (q - 0.5) * (1.0 + uPA.x) + 0.5;
    float lq = lkLuma(q);
    q = lq + (q - lq) * (1.0 + uPA.y);
    q = q * (1.0 - uPA.z) + uPA.z;
    float l3 = clamp(lkLuma(q), 0.0, 1.0);
    q += uPShadow * (1.0 - l3) * (1.0 - l3) + uPHigh * l3 * l3;
    c = mix(c, clamp(q, 0.0, 1.0), uPresetMix);
  }
  return clamp(c, 0.0, 1.0);
}

vec3 lookLut(vec3 c) {
  vec3 coord = (clamp(c, 0.0, 1.0) * (uLutSize - 1.0) + 0.5) / uLutSize;
  return mix(c, texture(uLut, coord).rgb, uLutMix);
}

vec3 lookLeak(vec3 c, vec2 pt, float aspect) {
  float t = uTime;
  vec3 add = vec3(0.0);
  if (uLeak == 1) {
    add += vec3(1.0, 0.42, 0.08) * exp(-pow(length((pt - vec2(0.02 + 0.08 * sin(t * 0.5), 0.38 + 0.18 * sin(t * 0.37))) * vec2(aspect, 1.0)) / 0.5, 2.0));
    add += vec3(1.0, 0.18, 0.28) * 0.7 * exp(-pow(length((pt - vec2(0.98, 0.85 + 0.08 * cos(t * 0.4))) * vec2(aspect, 1.0)) / 0.38, 2.0));
  } else if (uLeak == 2) {
    add += vec3(1.0, 0.5, 0.2) * exp(-pow(length((pt - vec2(0.5 + 0.12 * sin(t * 0.3), 1.05)) * vec2(aspect, 1.0)) / 0.7, 2.0));
    add += vec3(0.95, 0.2, 0.45) * 0.6 * exp(-pow(length((pt - vec2(0.05, 0.1 + 0.06 * sin(t * 0.45))) * vec2(aspect, 1.0)) / 0.4, 2.0));
  } else if (uLeak == 3) {
    add += vec3(0.25, 0.55, 1.0) * exp(-pow(length((pt - vec2(0.97, 0.3 + 0.15 * sin(t * 0.35))) * vec2(aspect, 1.0)) / 0.5, 2.0));
    add += vec3(0.4, 0.9, 0.95) * 0.55 * exp(-pow(length((pt - vec2(0.08 + 0.05 * cos(t * 0.5), 0.95)) * vec2(aspect, 1.0)) / 0.36, 2.0));
  } else if (uLeak == 4) {
    add += vec3(1.0, 0.78, 0.3) * exp(-pow(length((pt - vec2(0.95 + 0.04 * sin(t * 0.4), 0.05 + 0.1 * sin(t * 0.3))) * vec2(aspect, 1.0)) / 0.6, 2.0));
    add += vec3(1.0, 0.6, 0.15) * 0.5 * exp(-pow(length((pt - vec2(0.1, 0.55 + 0.12 * cos(t * 0.33))) * vec2(aspect, 1.0)) / 0.3, 2.0));
  } else {
    vec3 tint = uLeak == 6 ? vec3(1.0, 0.82, 0.45) : vec3(0.85, 0.92, 1.0);
    for (int i = 0; i < 3; i++) {
      float fi = float(i);
      float sc = 3.2 + 2.6 * fi;
      vec2 g = pt * vec2(sc * aspect, sc);
      g.y += t * (0.12 + 0.07 * fi);
      g.x += 0.35 * fi;
      vec2 id = floor(g);
      vec2 f = fract(g) - 0.5;
      float h = lkHash(id + 17.0 * fi);
      vec2 off = (vec2(lkHash(id + 3.0), lkHash(id + 7.0)) - 0.5) * 0.45;
      float rad = 0.14 + 0.16 * h;
      float d = length(f - off);
      float on = step(0.52, lkHash(id + 11.0));
      float disc = smoothstep(rad, rad * 0.72, d) * (0.3 + 0.5 * h) + smoothstep(rad * 0.12, 0.0, abs(d - rad * 0.86)) * 0.25;
      add += tint * disc * on * (0.65 + 0.35 * sin(t * 0.8 + h * 6.2831));
    }
    add *= 0.9;
  }
  return 1.0 - (1.0 - c) * (1.0 - clamp(add * uLeakAmount, 0.0, 1.0));
}

// Everything that follows the pixel's own grade: glow is already in; this adds the vignette, light leaks and film grain.
vec3 lookFinish(vec3 c, vec2 pt, float aspect) {
  if (uVignette > 0.0) {
    vec2 hv = vec2(aspect, 1.0) * 0.5;
    float v = smoothstep(0.3, 1.0, length((pt - 0.5) * vec2(aspect, 1.0)) / length(hv));
    c *= 1.0 - uVignette * 0.85 * v;
  }
  if (uLeak > 0) {
    c = lookLeak(c, pt, aspect);
  }
  if (uGrain > 0.0) {
    // The cell grid is 1080 rows tall whatever the output size, so the grain looks alike in the preview and in the export.
    vec2 cell = floor(pt * vec2(1080.0 * aspect, 1080.0));
    float n = lkHash(cell + vec2(uFrameNo * 37.0, uFrameNo * 11.0)) + lkHash(cell.yx + vec2(91.0 + uFrameNo * 13.0, 5.0)) - 1.0;
    float l = lkLuma(c);
    c += n * uGrain * 0.1 * (0.35 + 0.65 * (1.0 - abs(l - 0.45) * 1.6));
  }
  if (uDither != 0) {
    // Triangular dither of about one 8-bit step: smooth curves and gradients do not band. Fixed per pixel, so it does not flicker.
    float n1 = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
    float n2 = fract(52.9829189 * fract(dot(gl_FragCoord.xy + vec2(47.0, 13.0), vec2(0.00583715, 0.06711056))));
    c += (n1 + n2 - 1.0) / 255.0;
  }
  return clamp(c, 0.0, 1.0);
}
`;
